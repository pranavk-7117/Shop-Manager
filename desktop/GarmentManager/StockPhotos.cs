using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Net;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using GarmentManager.Inventory;
using GarmentManager.Sync;

namespace GarmentManager
{
    public partial class MainWindow
    {
        private readonly ObservableCollection<InvoiceLine> _invoice = new ObservableCollection<InvoiceLine>();
        private int _imageRequest;

        private void Invoice_Click(object sender, RoutedEventArgs e)
        {
            StockMode(InvoicePane, L("Supplier invoice", "खरीद बिल"));
            InvoiceGrid.ItemsSource = _invoice;
            InvoiceRef.Focus();
        }

        private void InvoiceAdd_Click(object sender, RoutedEventArgs e)
        {
            _invoice.Add(new InvoiceLine());
            InvoiceGrid.ScrollIntoView(_invoice[_invoice.Count - 1]);
        }

        private void InvoiceSave_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                InvoiceGrid.CommitEdit(DataGridEditingUnit.Row, true);
                if (_invoice.Count == 0) throw new ArgumentException(L("Add items first.", "पहले सामान जोड़ें।"));
                if (MessageBox.Show(this, L("Save reviewed rows and update stock and purchase costs? Rows: ", "स्टॉक और खरीद मूल्य अपडेट करें? पंक्तियाँ: ") + _invoice.Count,
                    InvoiceRef.Text, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                var rows = _products.ImportInvoice(_currentSession.Token, InvoiceRef.Text, _invoice);
                _invoice.Clear();
                InvoiceRef.Clear();
                StockList_Click(sender, e);
                StockColumns(false);
                InventoryGrid.ItemsSource = rows;
                InventoryPageStatus.Text = L("Invoice items only. Search to see all stock.", "केवल बिल के आइटम। सब देखने के लिए खोजें।");
                InventoryGrid.SelectAll();
                InventoryStatus.Text = L("Invoice saved. Select rows to print.", "बिल सहेजा गया। प्रिंट के लिए चुनें।");
            }
            catch (Exception ex) { InventoryStatus.Text = ex.Message; InventoryPanel.ScrollToTop(); }
        }

        private sealed class ImageReply
        {
            public List<InvoiceLine> rows { get; set; }
            public Dictionary<string,object> suggestion { get; set; }
            public bool requires_admin_confirmation { get; set; }
        }

        private static ImageReply ReadPhoto(CloudAccountSession session, string path, bool invoice)
        {
            var address = CloudSyncClient.ValidateServerAddress(session.ServerAddress);
            if (new FileInfo(path).Length > 5000000) throw new ArgumentException("Select a photo under 5 MB.");
            var json = new JavaScriptSerializer { MaxJsonLength = 8000000 };
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(new {
                purpose = invoice ? "invoice" : "garment",
                image_mime_type = Path.GetExtension(path).ToLowerInvariant() == ".png" ? "image/png" : "image/jpeg",
                image_base64 = Convert.ToBase64String(File.ReadAllBytes(path))
            }));
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var request = (HttpWebRequest)WebRequest.Create(new Uri(address, "mobile/product-image-suggestions"));
            request.Method = "POST";
            request.AllowAutoRedirect = false;
            request.ContentType = "application/json";
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + session.Token;
            request.Timeout = request.ReadWriteTimeout = 45000;
            using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            using (var response = request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
                return json.Deserialize<ImageReply>(reader.ReadToEnd());
        }

        private async void Photo_Click(object sender, RoutedEventArgs e)
        {
            var user = _currentSession;
            bool invoice = sender == ScanInvoice;
            try
            {
                RequireAdminForInventory();
                var cloud = _cloudAccount.GetSession();
                if (cloud == null) throw new InvalidOperationException(L("Sign in to the cloud under Home to read photos. Manual entry still works.", "फोटो पढ़ने के लिए होम में क्लाउड लॉगिन करें। हाथ से भी भर सकते हैं।"));
                var picker = new OpenFileDialog { Filter = "JPEG or PNG|*.jpg;*.jpeg;*.png" };
                if (picker.ShowDialog(this) != true) return;
                if (MessageBox.Show(this, L("Send this photo to the cloud AI service? This replaces the current draft. Review all results before saving.", "यह फोटो क्लाउड AI को भेजें? मौजूदा ड्राफ्ट बदलेगा। सहेजने से पहले जाँचें।"),
                    Path.GetFileName(picker.FileName), MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                var path = picker.FileName;
                var request = ++_imageRequest;
                var pane = invoice ? InvoicePane : NewPane;
                pane.IsEnabled = false;
                InventoryStatus.Text = L("Reading photo…", "फोटो पढ़ रहे हैं…");
                try
                {
                    var reply = await Task.Run(() => ReadPhoto(cloud, path, invoice));
                    if (user != _currentSession || request != _imageRequest) return;
                    if (reply == null || !reply.requires_admin_confirmation) throw new InvalidDataException("Invalid image response.");
                    if (invoice)
                    {
                        if (reply.rows == null || reply.rows.Count == 0) throw new InvalidDataException("No readable invoice items.");
                        _invoice.Clear();
                        foreach (var row in reply.rows) _invoice.Add(row);
                    }
                    else
                    {
                        if (reply.suggestion == null) throw new InvalidDataException("No garment details found.");
                        var fields = reply.suggestion;
                        var name = Convert.ToString(fields["product_name"]);
                        var category = Convert.ToString(fields["category"]);
                        var colour = Convert.ToString(fields["colour"]);
                        var description = Convert.ToString(fields["description"]);
                        ResetQuickEntry();
                        SetSizes("XS S M L XL XXL 3XL");
                        QuickName.Text = name;
                        QuickType.Text = category;
                        QuickColour.Text = colour;
                        QuickDescription.Text = description;
                    }
                    InventoryStatus.Text = L("Check every suggested value. Nothing saved yet.", "सभी जानकारी जाँचें। अभी सहेजा नहीं गया है।");
                }
                finally { pane.IsEnabled = true; }
            }
            catch (Exception ex) { if (user == _currentSession) InventoryStatus.Text = ex.Message; }
        }
    }
}
