using System;
using System.IO;
using System.Text;
using System.Runtime.InteropServices;
using System.Windows.Media.Imaging;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Shapes;
using GarmentManager.Inventory;

namespace GarmentManager.Printing
{
    internal static class LabelPrintService
    {
        internal const double LabelWidth = 38.0 * 96.0 / 25.4;
        internal const double LabelHeight = 25.0 * 96.0 / 25.4;
        internal const double ColumnGap = 3.0 * 96.0 / 25.4;
        internal const double PageWidth = LabelWidth * 2.0 + ColumnGap;
        internal const string StockDescription = "38 × 25 mm labels, 2-up with 3 mm center gap; 4,000 labels per roll; 1-inch core";

        private static readonly IDictionary<char, string> Code39 = new Dictionary<char, string>
        {
            {'0', "nnnwwnwnn"}, {'1', "wnnwnnnnw"}, {'2', "nnwwnnnnw"}, {'3', "wnwwnnnnn"},
            {'4', "nnnwwnnnw"}, {'5', "wnnwwnnnn"}, {'6', "nnwwwnnnn"}, {'7', "nnnwnnwnw"},
            {'8', "wnnwnnwnn"}, {'9', "nnwwnnwnn"}, {'A', "wnnnnwnnw"}, {'B', "nnwnnwnnw"},
            {'C', "wnwnnwnnn"}, {'D', "nnnnwwnnw"}, {'E', "wnnnwwnnn"}, {'F', "nnwnwwnnn"},
            {'G', "nnnnnwwnw"}, {'H', "wnnnnwwnn"}, {'I', "nnwnnwwnn"}, {'J', "nnnnwwwnn"},
            {'K', "wnnnnnnww"}, {'L', "nnwnnnnww"}, {'M', "wnwnnnnwn"}, {'N', "nnnnwnnww"},
            {'O', "wnnnwnnwn"}, {'P', "nnwnwnnwn"}, {'Q', "nnnnnnwww"}, {'R', "wnnnnnwwn"},
            {'S', "nnwnnnwwn"}, {'T', "nnnnwnwwn"}, {'U', "wwnnnnnnw"}, {'V', "nwwnnnnnw"},
            {'W', "wwwnnnnnn"}, {'X', "nwnnwnnnw"}, {'Y', "wwnnwnnnn"}, {'Z', "nwwnwnnnn"},
            {'-', "nwnnnnwnw"}, {'.', "wwnnnnwnn"}, {' ', "nwwnnnwnn"}, {'$', "nwnwnwnnn"},
            {'/', "nwnwnnnwn"}, {'+', "nwnnnwnwn"}, {'%', "nnnwnwnwn"}, {'*', "nwnnwnwnn"}
        };

        internal static FixedDocument CreateDocument(InventoryItem item, int labelCount, bool includeCostCode)
        {
            if (item == null)
                throw new ArgumentNullException("item");
            return CreateDocument(new List<InventoryItem> { item }, labelCount, includeCostCode);
        }

        internal static FixedDocument CreateDocument(IList<InventoryItem> items, int copiesEach, bool includeCostCode)
        {
            if (items == null || items.Count == 0)
                throw new ArgumentException("Select at least one product variant.", "items");
            if (copiesEach < 1 || copiesEach > 500)
                throw new ArgumentOutOfRangeException("copiesEach", "Choose between 1 and 500 copies per selected variant.");
            if ((long)items.Count * copiesEach > 2000)
                throw new ArgumentOutOfRangeException("copiesEach", "A print request cannot exceed 2,000 labels.");
            foreach (var item in items)
            {
                if (item == null || String.IsNullOrWhiteSpace(item.Barcode))
                    throw new ArgumentException("Every selected variant must have a barcode.", "items");
                if (!IsValidCode39(item.Barcode))
                    throw new ArgumentException("A selected barcode contains characters unsupported by Code 39.", "items");
            }

            var document = new FixedDocument();
            document.DocumentPaginator.PageSize = new Size(PageWidth, LabelHeight);
            var totalLabels = items.Count * copiesEach;
            for (var index = 0; index < totalLabels; index += 2)
            {
                var page = new FixedPage { Width = PageWidth, Height = LabelHeight, Background = Brushes.White };
                page.Children.Add(CreateLabel(items[index / copiesEach], 0, includeCostCode));
                if (index + 1 < totalLabels)
                    page.Children.Add(CreateLabel(items[(index + 1) / copiesEach], LabelWidth + ColumnGap, includeCostCode));
                var content = new PageContent();
                ((IAddChild)content).AddChild(page);
                document.Pages.Add(content);
            }
            return document;
        }

        // One full-width, two-up page in the TE244's native 203 dpi format.
        internal static byte[] EncodeTe244Row(FixedPage page)
        {
            var size = new Size(PageWidth, LabelHeight);
            page.Measure(size);
            page.Arrange(new Rect(size));
            page.UpdateLayout();
            var image = new RenderTargetBitmap(632, 200, 203, 203, PixelFormats.Pbgra32);
            image.Render(page);
            var pixels = new byte[632 * 200 * 4];
            image.CopyPixels(pixels, 632 * 4, 0);
            image.Clear();
            var header = Encoding.ASCII.GetBytes("SIZE 79 mm,25 mm\r\nGAP 3 mm,0 mm\r\nDIRECTION 1\r\nREFERENCE 0,0\r\nCLS\r\nBITMAP 0,0,79,200,0,");
            var tail = Encoding.ASCII.GetBytes("\r\nPRINT 1,1\r\n");
            var result = new byte[header.Length + 79 * 200 + tail.Length];
            header.CopyTo(result, 0);
            for (int i = 0; i < 632 * 200; i++)
                if (pixels[i * 4 + 3] - pixels[i * 4 + 2] < 128)
                    result[header.Length + i / 8] |= (byte)(128 >> (i % 8));
            tail.CopyTo(result, result.Length - tail.Length);
            return result;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct JobInfo { public string Name, FileName, DataType; }
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool OpenPrinter(string name, out IntPtr handle, IntPtr defaults);
        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int StartDocPrinter(IntPtr handle, int level, ref JobInfo job);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool StartPagePrinter(IntPtr handle);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool WritePrinter(IntPtr handle, byte[] bytes, int length, out int written);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndPagePrinter(IntPtr handle);
        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndDocPrinter(IntPtr handle);
        [DllImport("winspool.drv")]
        private static extern bool AbortPrinter(IntPtr handle);
        [DllImport("winspool.drv")]
        private static extern bool ClosePrinter(IntPtr handle);

        private static void RequirePrinter(bool success)
        {
            if (!success) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        internal static int SubmitTe244(IList<byte[]> rows)
        {
            IntPtr handle;
            RequirePrinter(OpenPrinter("TSC TE244", out handle, IntPtr.Zero));
            try
            {
                var info = new JobInfo { Name = "Garment Manager labels", DataType = "RAW" };
                int number = StartDocPrinter(handle, 1, ref info);
                RequirePrinter(number != 0);
                try
                {
                    foreach (var row in rows)
                    {
                        int written;
                        RequirePrinter(StartPagePrinter(handle));
                        RequirePrinter(WritePrinter(handle, row, row.Length, out written));
                        if (written != row.Length) throw new IOException("Incomplete label row.");
                        RequirePrinter(EndPagePrinter(handle));
                    }
                    RequirePrinter(EndDocPrinter(handle));
                    return number;
                }
                catch { AbortPrinter(handle); throw; }
            }
            finally { ClosePrinter(handle); }
        }

        internal static string MediaWarning(double? width, double? height, bool landscape, int? scale, int? pagesPerSheet)
        {
            var w = (landscape ? height : width).GetValueOrDefault() * 25.4 / 96.0;
            var h = (landscape ? width : height).GetValueOrDefault() * 25.4 / 96.0;
            if (Math.Abs(w - 79) <= 0.5 && Math.Abs(h - 25) <= 0.5 &&
                scale.GetValueOrDefault(100) == 100 && pagesPerSheet.GetValueOrDefault(1) == 1)
                return null;
            var media = w > 0 && h > 0 ? String.Format("{0:0.##} x {1:0.##} mm", w, h) : "unknown";
            return "The label page is 79 x 25 mm (two 38 x 25 mm labels with a 3 mm center gap).\nDriver paper: " + media +
                ". Scale: " + (scale.HasValue ? scale.Value.ToString() + "%" : "driver default") +
                ". Pages per sheet: " + (pagesPerSheet.HasValue ? pagesPerSheet.Value.ToString() : "driver default") +
                ".\n\nCheck the roll spacing, orientation, 100% scale and one page per sheet. Incorrect settings may clip labels or waste stock.\n\nPrint with these settings anyway?";
        }

        internal static bool IsValidCode39(string value)
        {
            if (String.IsNullOrWhiteSpace(value)) return false;
            foreach (var character in value.ToUpperInvariant())
                if (!Code39.ContainsKey(character) || character == '*') return false;
            return true;
        }

        internal static string CreateCostCode(decimal? costPrice)
        {
            if (!costPrice.HasValue) return null;
            return "01" + costPrice.Value.ToString("0.##", CultureInfo.InvariantCulture) + "10";
        }

        private static TextBlock Line(Canvas canvas, string value, double x, double y, double width, double fontSize)
        {
            var text = new TextBlock {
                Text = (value ?? "").Replace("\r", " ").Replace("\n", " ").Trim().ToUpperInvariant(),
                FontFamily = new FontFamily("Segoe UI"), FontSize = fontSize,
                FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.NoWrap,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            text.Measure(new Size(Double.PositiveInfinity, Double.PositiveInfinity));
            if (text.DesiredSize.Width > width)
                text.FontSize = Math.Max(6, fontSize * (width - 1) / text.DesiredSize.Width);
            text.Width = width;
            Canvas.SetLeft(text, x);
            Canvas.SetTop(text, y);
            canvas.Children.Add(text);
            return text;
        }

        private static UIElement CreateLabel(InventoryItem item, double left, bool includeCostCode)
        {
            var canvas = new Canvas { Width = LabelWidth, Height = LabelHeight, Background = Brushes.White, ClipToBounds = true };
            Line(canvas, "SANJAY D. S.", 12, 0, 116, 10);
            DrawCode39(canvas, left, item.Barcode.ToUpperInvariant(), 4, 15, LabelWidth - 8, 21);
            Line(canvas, item.Barcode, 9, 36, 114, 10);
            Line(canvas, item.Category, 9, 49, 76, 9);
            Line(canvas, String.IsNullOrWhiteSpace(item.Description) ? item.Colour : item.Description, 9, 61, 76, 9);
            Line(canvas, item.Name, 9, 73, 76, 9);
            Line(canvas, item.Size, 86, 44, 44, 17).TextAlignment = TextAlignment.Center;
            var price = Line(canvas, "\u20B9" + item.SellingPrice.ToString("0.##", CultureInfo.InvariantCulture), 86, 67, 51, 14);
            price.FontWeight = FontWeights.Bold;
            price.TextAlignment = TextAlignment.Center;
            // Leave the barcode quiet zone empty even when the cost code is enabled.
            var code = includeCostCode ? CreateCostCode(item.CostPrice) : null;
            if (code != null)
            {
                var cost = Line(canvas, code, 141, 37, 54, 7);
                cost.RenderTransform = new RotateTransform(90);
            }
            FixedPage.SetLeft(canvas, left);
            FixedPage.SetTop(canvas, 0);
            return canvas;
        }

        private static void DrawCode39(Canvas canvas, double columnLeft, string value, double left, double top, double width, double height)
        {
            if (!IsValidCode39(value))
                throw new ArgumentException("Barcode contains characters unsupported by Code 39.", "value");

            var encoded = "*" + value.ToUpperInvariant() + "*";
            // A 2:1 wide-to-narrow ratio is within Code 39's permitted range and fits this label width.
            var modules = 12 * encoded.Length + encoded.Length - 1;
            // Generated eight-character codes use exactly two TE244 dots per narrow
            // element. Center the bars so each label keeps its own blank margins.
            var narrow = Math.Min(2.0 * 96.0 / 203.0, width / (modules + 12));
            var x = left + (width - modules * narrow) / 2.0;
            // Align in page coordinates so the second column never starts on a half dot.
            const double dot = 96.0 / 203.0;
            x = Math.Round((columnLeft + x) / dot) * dot - columnLeft;
            foreach (var character in encoded)
            {
                var pattern = Code39[character];
                for (var element = 0; element < pattern.Length; element++)
                {
                    var elementWidth = pattern[element] == 'w' ? narrow * 2.0 : narrow;
                    if (element % 2 == 0)
                    {
                        var bar = new Rectangle { Width = elementWidth, Height = height, Fill = Brushes.Black, StrokeThickness = 0 };
                        Canvas.SetLeft(bar, x);
                        Canvas.SetTop(bar, top);
                        canvas.Children.Add(bar);
                    }
                    x += elementWidth;
                }
                x += narrow;
            }
        }
    }
}
