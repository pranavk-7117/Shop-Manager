using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using GarmentManager.Inventory;

namespace GarmentManager
{
    public partial class MainWindow
    {
        private InventoryItem _receiving;
        private readonly Dictionary<string, TextBox> _sizeCounts = new Dictionary<string, TextBox>();

        private void StockMode(StackPanel panel, string title)
        {
            foreach (var view in new[] { StockList, NewPane, ReceivePane, InvoicePane, StockTools, CorrectionPane })
                view.Visibility = view == panel ? Visibility.Visible : Visibility.Collapsed;
            _imageRequest++;
            StockHeading.Text = title;
            StockActions.Visibility = StockList.Visibility;
            StockBack.Visibility = panel == StockList ? Visibility.Collapsed : Visibility.Visible;
            InventoryPanel.ScrollToTop();
            InventoryStatus.Text = "";
            ReceiveCode.Clear();
        }

        private void StockList_Click(object sender, RoutedEventArgs e)
        {
            StockMode(StockList, _stockHistory?L("Stock history","स्टॉक इतिहास"):L("Inventory","स्टॉक"));
            InventorySearchText.Focus();
        }

        private bool _stockHistory;
        private string _stockSearch="";
        private int _stockPageBeforeHistory;
        private bool _stockLowBeforeHistory;
        private readonly HashSet<long> _stockChecks=new HashSet<long>();

        private void ToggleStockRow(InventoryItem row)
        {
            if(row==null) return;
            if(InventoryGrid.SelectedItems.Contains(row)) InventoryGrid.SelectedItems.Remove(row);
            else InventoryGrid.SelectedItems.Add(row);
        }

        private void StockPointerDown(object sender, MouseButtonEventArgs e)
        {
            var node=e.OriginalSource as DependencyObject;
            while(node!=null && !(node is DataGridCell) && node!=InventoryGrid)
                node=node is FrameworkContentElement?((FrameworkContentElement)node).Parent:System.Windows.Media.VisualTreeHelper.GetParent(node);
            var cell=node as DataGridCell;
            if(cell==null || cell.Column!=TickColumn) return;
            e.Handled=true;
            ToggleStockRow(cell.DataContext as InventoryItem);
        }

        private void StockKeyDown(object sender, KeyEventArgs e)
        {
            if(e.Key!=Key.Space || Keyboard.Modifiers!=ModifierKeys.None || InventoryGrid.CurrentColumn!=TickColumn)return;
            e.Handled=true;
            if(!e.IsRepeat) ToggleStockRow(InventoryGrid.CurrentItem as InventoryItem);
        }

        private void StockColumns(bool history)
        {
            _stockHistory=history; StockFilter.Visibility=history?Visibility.Collapsed:Visibility.Visible;
            var detail=history?Visibility.Visible:Visibility.Collapsed;
            var list=history?Visibility.Collapsed:Visibility.Visible;
            AddedColumn.Visibility=HistoryCostColumn.Visibility=HistorySourceColumn.Visibility=detail;
            StockBarcodeColumn.Visibility=StockCostColumn.Visibility=StockPriceColumn.Visibility=StockQtyColumn.Visibility=list;
            LabelsColumn.Header=history?L("Added","मात्रा"):L("Labels","लेबल");
            LabelsColumn.MinWidth=62;
            LabelsColumn.Width=new DataGridLength(LabelsColumn.MinWidth);
            StockHistoryButton.Content=history?L("Back to stock","स्टॉक पर लौटें"):L("History","इतिहास");
            if(StockList.Visibility==Visibility.Visible) StockHeading.Text=history?L("Stock history","स्टॉक इतिहास"):L("Inventory","स्टॉक");
        }

        private void StockHistory_Click(object sender,RoutedEventArgs e)
        {
            if(!_stockHistory){
                _stockChecks.Clear();
                foreach(InventoryItem item in InventoryGrid.SelectedItems)_stockChecks.Add(item.VariantId);
                _stockSearch=InventorySearchText.Text;
                _stockPageBeforeHistory=_inventoryPage;
                _stockLowBeforeHistory=_lowStockView;
                InventorySearchText.Clear(); _inventoryPage=1; _lowStockView=false;
            }else{
                InventorySearchText.Text=_stockSearch;
                _inventoryPage=_stockPageBeforeHistory;
                _lowStockView=_stockLowBeforeHistory;
            }
            StockColumns(!_stockHistory);
            InventoryStatus.Text="";
            LoadInventoryPage();
            if(!_stockHistory)
                foreach(InventoryItem row in InventoryGrid.Items)
                    if(!row.IsArchived && _stockChecks.Contains(row.VariantId))InventoryGrid.SelectedItems.Add(row);
        }

        private void StockAction_Click(object sender,RoutedEventArgs e)
        {
            var row=((Button)sender).DataContext as InventoryItem;
            if(row==null || row.IsArchived)return;
            if(row.InHistory){ EditStockRow(row);return; }
            string prompt=row.Name+"  •  "+row.Size+"  •  "+row.Colour+"\n"+row.Barcode+"  •  "+row.Quantity+L(" in stock"," स्टॉक में")+
                L("\n\nRemove this row from active stock? Bills and history will stay available.","\n\nयह सामान स्टॉक से हटाएँ? पुराने बिल और इतिहास सुरक्षित रहेंगे।");
            if(MessageBox.Show(this,prompt,L("Delete item","सामान हटाएँ"),MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            try{
                _products.DeleteVariant(_currentSession.Token,row);
                if(InventoryGrid.Items.Count==1 && _inventoryPage>1)_inventoryPage--;
                LoadInventoryPage();
                InventoryStatus.Text=L("Removed from active stock. History retained.","स्टॉक से हटाया। इतिहास सुरक्षित है।");
            }catch(Exception ex){InventoryStatus.Text=ex.Message;}
        }

        private void MoreStock_Click(object sender,RoutedEventArgs e) { StockMode(StockTools,L("More","और")); }
        private void FilteredStock_Click(object sender,RoutedEventArgs e) { StockColumns(false); StockList_Click(sender,e); SearchInventory_Click(sender,e); }
        private void Correction_Click(object sender,RoutedEventArgs e)
        {
            StockMode(CorrectionPane,L("Stock correction","स्टॉक सुधार"));
            var item=InventoryGrid.SelectedItems.Count==1 ? InventoryGrid.SelectedItem as InventoryItem : null;
            AdjustmentBarcode.Text=item==null?"":item.Barcode;
            AdjustmentQuantity.Clear(); AdjustmentReason.Clear(); AdjustmentCost.Clear();
        }
        private void EditStock_Click(object sender,RoutedEventArgs e)
        {
            var item=InventoryGrid.SelectedItem as InventoryItem;
            if(item==null || InventoryGrid.SelectedItems.Count!=1 || item.IsArchived){
                InventoryStatus.Text=L("Select one active item to edit.","बदलने के लिए एक सामान चुनें।");return;
            }
            EditStockRow(item);
        }

        private void EditStockRow(InventoryItem item)
        {
            var panel=new StackPanel{Margin=new Thickness(20)};
            var win=new Window{Owner=this,Title=L("Edit item","सामान बदलें")+"  •  "+item.Barcode,Width=390,
                SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=panel};
            Func<string,string,TextBox> field=(label,value)=>{
                panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,5,0,3)});
                var box=new TextBox{Text=value};panel.Children.Add(box);return box;
            };
            TextBox pieces=null;
            if(item.InHistory){
                panel.Children.Add(new TextBlock{Text=item.AddedAt+"  •  "+item.Source+L("\nOriginally added ","\nपहले जोड़े ")+item.OriginalReceived+L("  •  On hand ","  •  अभी ")+item.Quantity,TextWrapping=TextWrapping.Wrap});
                pieces=field(L("Quantity added in this entry","इस एंट्री की मात्रा"),item.Received.ToString());
            }
            var name=field(L("Item","सामान"),item.Name);
            var size=field(L("Size","साइज़"),item.Size);
            var colour=field(L("Colour","रंग"),item.Colour);
            var cost=field(L("Cost price ₹ *","खरीद मूल्य ₹ *"),item.CostPrice.HasValue?item.CostPrice.Value.ToString("0.##",CultureInfo.InvariantCulture):"");
            var sell=field(L("Selling price ₹ *","बिक्री मूल्य ₹ *"),item.SellingPrice.ToString("0.##",CultureInfo.InvariantCulture));
            var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,8),Text=L("Change quantity in More → Stock correction.","मात्रा के लिए और → स्टॉक सुधार चुनें।")};
            if(item.InHistory)status.Text=L("Changing quantity adjusts today’s balance by the difference. Item details and prices apply to the current product. Past bills stay unchanged.","मात्रा का अंतर स्टॉक में जुड़ेगा। नाम और मूल्य वर्तमान सामान के हैं। पुराने बिल नहीं बदलेंगे।");
            panel.Children.Add(status);
            var save=new Button{Content=L("Save changes","बदलाव सहेजें"),IsDefault=true};
            panel.Children.Add(save);
            save.Click+=delegate{
                try{
                    _products.EditItem(_currentSession.Token,item,name.Text.Trim(),size.Text.Trim(),colour.Text.Trim(),QuickPrice(cost.Text,"cost"),QuickPrice(sell.Text,"selling price"),pieces==null?(int?)null:CountPieces(pieces.Text));
                    win.Close();if(item.InHistory) LoadInventoryPage();else {InventorySearchText.Text=item.Barcode;SearchInventory_Click(this,new RoutedEventArgs());}
                    InventoryStatus.Text=L("Item updated.","बदलाव सहेजे गए।");
                }catch(Exception ex){status.Text=ex.Message;}
            };
            win.ShowDialog();
        }

        private void ReceiveMode_Click(object sender, RoutedEventArgs e)
        {
            StockMode(ReceivePane, L("Receive stock","स्टॉक जोड़ें"));
            ReceiveCode.Focus();
        }

        private void ReceiveSelected_Click(object sender, RoutedEventArgs e)
        {
            var item = InventoryGrid.SelectedItem as InventoryItem;
            if (item == null || item.IsArchived || InventoryGrid.SelectedItems.Count != 1)
            {
                InventoryStatus.Text = "Select one active item in the list first.";
                return;
            }
            ReceiveMode_Click(sender, e);
            ReceiveCode.Text = item.Barcode;
            ReceiveFind_Click(sender, e);
        }

        private void ReceiveCode_Changed(object sender, TextChangedEventArgs e)
        {
            _receiving = null;
            if (ReceiveDetails == null) return;
            ReceiveDetails.Visibility = Visibility.Collapsed;
            ReceivedQty.Clear();
        }

        private void ReceiveCode_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (!e.IsRepeat) ReceiveFind_Click(sender, e);
        }

        private void ReceiveFind_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                var item = _products.FindByBarcode(_currentSession.Token, ReceiveCode.Text);
                if (item == null) throw new ArgumentException("Item not found. Scan again or use New item in Inventory.");
                InventoryStatus.Text = "";
                _receiving = item;
                ReceivedItem.Text = item.Name + "   /   " + item.Size + "   /   " + item.Colour;
                ReceivedBalance.Text = "In stock: " + item.Quantity + "     Selling price: ₹" + item.SellingPrice.ToString("0.##");
                ReceiveDetails.Visibility = Visibility.Visible;
                ReceivedQty.Text="1";
                ReceiptPreview(null, null);
                ReceivedQty.Focus();
            }
            catch (Exception ex) { InventoryStatus.Text = ex.Message; ReceiveCode.SelectAll(); }
        }

        private static int CountPieces(string text)
        {
            int number;
            return Int32.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out number)
                && number > 0 && number <= 1000000 ? number : 0;
        }

        private void AddPieces_Click(object sender, RoutedEventArgs e)
        {
            int n = CountPieces(ReceivedQty.Text);
            if (n == 0 && ReceivedQty.Text.Trim() != "") { ReceivedQty.SelectAll(); ReceivedQty.Focus(); return; }
            ReceivedQty.Text = (n + Int32.Parse(((Button)sender).Content.ToString(), CultureInfo.InvariantCulture)).ToString();
        }

        private void ReceiptPreview(object sender, TextChangedEventArgs e)
        {
            if (ReceiveSave == null) return;
            int n = CountPieces(ReceivedQty.Text);
            ReceiveSave.IsEnabled = _receiving != null && n > 0;
            ReceiveSummary.Text = ReceiveSave.IsEnabled
                ? _receiving.Quantity + " + " + n + " = " + ((long)_receiving.Quantity + n) + " pieces in stock"
                : ReceivedQty.Text.Length == 0 ? "" : "Enter a positive whole number up to 1,000,000.";
        }

        private void ReceiveSave_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                int n = CountPieces(ReceivedQty.Text);
                var item = _receiving;
                if (item == null || n == 0 || ReceivePane.Visibility != Visibility.Visible) return;
                if(!item.CostPrice.HasValue || item.CostPrice<=0 || item.SellingPrice<=0) throw new ArgumentException("Edit item and set both prices first.");
                int balance = _products.AdjustStock(_currentSession.Token, item.Barcode, n, "Stock received", null);
                ReceiveCode.Clear();
                ReceiveCode.Focus();
                LoadInventoryPage();
                InventoryStatus.Text = "Added " + n + " to " + item.Name + " / " + item.Size + " / " + item.Colour + ". Now in stock: " + balance + ".";
            }
            catch (Exception ex) { InventoryStatus.Text = ex.Message; }
        }

        private void NewMode_Click(object sender, RoutedEventArgs e)
        {
            StockMode(NewPane, L("Add stock","स्टॉक जोड़ें"));
            if (_sizeCounts.Count == 0) SetSizes("NA XS S M L XL XXL 3XL");
            QuickName.Focus();
        }

        private sealed class ColourRow
        {
            internal ComboBox Colour;
            internal Dictionary<string, TextBox> Counts;
        }

        private readonly List<ColourRow> _otherRows = new List<ColourRow>();
        private bool _filling;

        private IEnumerable<ColourRow> ColourRows()
        {
            yield return new ColourRow { Colour = QuickColour, Counts = _sizeCounts };
            foreach (var row in _otherRows) yield return row;
        }

        private void AddColour_Click(object sender, RoutedEventArgs e)
        {
            string colour = (string)((Button)sender).Content;
            if (colour.StartsWith("+")) colour = "";
            foreach (var row in ColourRows())
            {
                if (String.Equals(row.Colour.Text.Trim(), colour, StringComparison.OrdinalIgnoreCase))
                { row.Colour.Focus(); return; }
            }
            if (QuickColour.Text.Trim() == "" && colour.Length > 0) QuickColour.Text = colour;
            else AddColour(colour);
        }

        private void AddColour(string colour)
        {
            var fields = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,2,0,2) };
            var picker = new ComboBox { Width = 123, IsEditable = true, IsTextSearchEnabled = false, Margin = new Thickness(0,0,6,0) };
            foreach (ComboBoxItem opt in QuickColour.Items) picker.Items.Add(opt.Content);
            picker.Text = colour;
            fields.Children.Add(picker);
            if(_singleSize!=null) fields.Children.Add(new Border{Width=100});
            var row = new ColourRow { Colour = picker, Counts = new Dictionary<string, TextBox>() };
            foreach (var size in _sizeCounts.Keys)
            {
                var input = new TextBox { Width = 57, Margin = new Thickness(0,0,8,0), FontSize = 15, TextAlignment = TextAlignment.Center };
                input.TextChanged += UpdateSizeCount;
                System.Windows.Automation.AutomationProperties.SetName(input, "Quantity " + size);
                row.Counts.Add(size,input);
                fields.Children.Add(input);
            }
            var remove = new Button { Content = "×", ToolTip = "Remove colour", Padding = new Thickness(7,0,7,0) };
            remove.Click += delegate {
                foreach (var field in row.Counts.Values)
                    if (field.Text.Trim() != "")
                    {
                        if (MessageBox.Show(this, "Remove this colour and its quantities?", "Remove colour", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                        break;
                    }
                _otherRows.Remove(row);
                ExtraColours.Children.Remove(fields);
                UpdateSizeCount(null,null);
            };
            fields.Children.Add(remove);
            _otherRows.Add(row);
            ExtraColours.Children.Add(fields);
        }

        private void SuggestNames(object sender, TextChangedEventArgs e)
        {
            if (_filling || PreviousChoices == null) return;
            PreviousChoices.Children.Clear();
            if (_currentSession == null || QuickName.Text.Trim().Length < 2) return;
            try
            {
                foreach (var item in _products.PreviousItems(_currentSession.Token, QuickName.Text, 0))
                {
                    var button = new Button { Content = item.Name, Tag = item.ProductId, MaxWidth = 280, ToolTip = item.Name };
                    button.Click += delegate { FillPrevious((long)button.Tag); };
                    PreviousChoices.Children.Add(button);
                }
            }
            catch (Exception ex) { QuickError.Text = ex.Message; }
        }

        private void RepeatLast_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var items = _products.PreviousItems(_currentSession.Token, "", 0);
                if (items.Count == 0) { QuickError.Text = "No previous items yet."; return; }
                FillPrevious(items[0].ProductId);
            }
            catch (Exception ex) { QuickError.Text = ex.Message; }
        }

        private bool HasPieces()
        {
            foreach (var row in ColourRows())
                foreach (var box in row.Counts.Values) if (box.Text.Trim() != "") return true;
            return false;
        }

        private void FillPrevious(long id)
        {
            try
            {
                RequireAdminForInventory();
                var items = _products.PreviousItems(_currentSession.Token, "", id);
                if (items.Count == 0) throw new InvalidOperationException("Item unavailable.");
                if (HasPieces() && MessageBox.Show(this, "Replace this draft and clear quantities?", "Use previous item", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                var first = items[0];
                var sizes = new List<string>();
                var colours = new List<string>();
                bool samePrice = true, sameCost = true;
                foreach (var item in items)
                {
                    if (!sizes.Contains(item.Size)) sizes.Add(item.Size);
                    if (!colours.Contains(item.Colour)) colours.Add(item.Colour);
                    if (item.SellingPrice != first.SellingPrice) samePrice = false;
                    if (item.CostPrice != first.CostPrice) sameCost = false;
                }
                if (sizes.Count * colours.Count > 500) throw new InvalidOperationException("Use detailed entry for this many sizes and colours.");
                _filling = true;
                ResetQuickEntry();
                PreviousChoices.Children.Clear();
                QuickName.Text = first.Name;
                QuickType.Text = first.Category;
                QuickDescription.Text = first.Description;
                QuickCost.Text = sameCost && first.CostPrice.HasValue ? first.CostPrice.Value.ToString("0.##", CultureInfo.InvariantCulture) : "";
                QuickSell.Text = samePrice ? first.SellingPrice.ToString("0.##", CultureInfo.InvariantCulture) : "";
                QuickColour.Text = colours[0];
                SetSizeList(sizes);
                for (int i=1;i<colours.Count;i++) AddColour(colours[i]);
                if (!samePrice || !sameCost) QuickError.Text = "Prices varied. Check the blank prices before saving.";
                QuickName.Focus();
                QuickName.CaretIndex = QuickName.Text.Length;
            }
            catch (Exception ex) { QuickError.Text = ex.Message; }
            finally { _filling = false; }
        }

        private void SizeGroup_Click(object sender, RoutedEventArgs e)
        {
            string group = (string)((Button)sender).Tag;
            if (String.Join(" ", _sizeCounts.Keys) == group) return;
            if (HasPieces() && MessageBox.Show(this, "Clear quantities and change sizes?", "Change sizes", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var colours = new List<string>();
            foreach (var row in _otherRows) colours.Add(row.Colour.Text);
            SetSizes(group);
            foreach (var colour in colours) AddColour(colour);
        }

        private void SetSizes(string sizes) { SetSizeList(sizes.Split(' ')); }

        private TextBox _singleSize;
        private void SetSizeList(IEnumerable<string> sizes)
        {
            var options=new List<string>(sizes);
            _singleSize=null;
            _otherRows.Clear();
            ExtraColours.Children.Clear();
            _sizeCounts.Clear();
            SizeInputs.Children.Clear();
            foreach (string size in options)
            {
                var column = new StackPanel { Width = 57, Margin = new Thickness(0, 0, 8, 6) };
                if(options.Count==1){
                    _singleSize=new TextBox{Text=size,MaxLength=40,ToolTip=L("Edit size","साइज़ बदलें"),TextAlignment=TextAlignment.Center,Margin=new Thickness(0,0,0,4)};
                    var edit=new StackPanel{Width=92,Margin=new Thickness(0,0,8,0)};
                    edit.Children.Add(new TextBlock{Text=L("Size","साइज़"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,4)});
                    edit.Children.Add(_singleSize);
                    SizeInputs.Children.Add(edit);
                    column.Children.Add(new TextBlock{Text=L("Qty","मात्रा"),FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,4)});
                } else column.Children.Add(new TextBlock { Text = size, HorizontalAlignment = HorizontalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
                var input = new TextBox { TextAlignment = TextAlignment.Center, FontSize = 15 };
                System.Windows.Automation.AutomationProperties.SetName(input, "Pieces for size " + size);
                input.TextChanged += UpdateSizeCount;
                column.Children.Add(input);
                SizeInputs.Children.Add(column);
                _sizeCounts.Add(size, input);
            }
            UpdateSizeCount(null, null);
        }

        private void UpdateSizeCount(object sender, TextChangedEventArgs e)
        {
            int pieces = 0, sizes = 0;
            foreach (var row in ColourRows())
            foreach (var input in row.Counts.Values)
            {
                int count = CountPieces(input.Text);
                if (count > 0) { pieces += count; sizes++; }
            }
            if(!HasPieces()) pieces=sizes=1+_otherRows.Count;
            QuickTotal.Text = pieces + L(pieces == 1 ? " piece" : " pieces", " पीस") + "   /   " + sizes + L(sizes == 1 ? " combination" : " combinations", " प्रकार");
        }

        private void ResetQuickEntry()
        {
            _singleSize=null;
            QuickName.Clear(); QuickDescription.Clear(); QuickCost.Clear();
            _otherRows.Clear(); ExtraColours.Children.Clear(); PreviousChoices.Children.Clear(); QuickSell.Clear();
            QuickType.SelectedIndex = QuickColour.SelectedIndex = -1;
            QuickType.Text = QuickColour.Text = "";
            QuickError.Text = "";
            ReceiveCode.Clear();
            ProductEditor.IsExpanded = false;
            _sizeCounts.Clear();
            SizeInputs.Children.Clear();
        }

        private static decimal QuickPrice(string input, string label)
        {
            decimal value;
            if (!Decimal.TryParse(input.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value)
                || value != Decimal.Round(value, 2) || value < 0)
                throw new ArgumentException("Enter " + label + " in rupees, for example 205 or 205.50.");
            return value;
        }

        private void QuickSave_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                if (NewPane.Visibility != Visibility.Visible) return;
                var name = QuickName.Text.Trim();
                if (name.Length == 0) name="NA";
                string category = QuickType.Text.Trim();

                if (category.Length == 0) category = "Other";

                decimal cost = QuickPrice(QuickCost.Text, "cost");
                if(cost<=0) throw new ArgumentException(L("Enter cost price above zero.","खरीद मूल्य भरें।"));
                decimal price = QuickPrice(QuickSell.Text, "selling price");
                if (price <= 0) throw new ArgumentException("Enter a selling price above zero.");
                string single=_singleSize==null || String.IsNullOrWhiteSpace(_singleSize.Text)?"NA":_singleSize.Text.Trim();
                var variants = new List<VariantDraft>();
                foreach (var row in ColourRows())
                foreach (var pair in row.Counts)
                {
                    var text = pair.Value.Text.Trim();
                    if (text == "" || text == "0") continue;
                    int count = CountPieces(text);
                    if (count == 0) throw new ArgumentException("Check the quantity for size " + pair.Key + ".");
                    var colour = row.Colour.Text.Trim();
                    if (colour.Length == 0) colour = "NA";
                    variants.Add(new VariantDraft { Size = _singleSize==null?pair.Key:single, Colour = colour, CostPrice = cost,
                        SellingPrice = price, InitialQuantity = count });
                }
                if(variants.Count==0){
                    if(HasPieces()) throw new ArgumentException("Enter a positive quantity.");
                    foreach(var row in ColourRows())
                        variants.Add(new VariantDraft{Size=single,
                            Colour=String.IsNullOrWhiteSpace(row.Colour.Text)?"NA":row.Colour.Text.Trim(),CostPrice=cost,SellingPrice=price,InitialQuantity=1});
                }
                var draft = new ProductDraft { Name = name, Category = category, LowStockThreshold = 2, Description = QuickDescription.Text.Trim() };
                var known=_products.AssistantItems(_currentSession.Token,name.Replace("-"," "));
                var receipts=new List<InvoiceLine>();
                bool restock=false;
                foreach(var variant in variants){
                    foreach(var old in known)
                        if(String.Equals(old.Name,name,StringComparison.OrdinalIgnoreCase) && String.Equals(old.Size,variant.Size,StringComparison.OrdinalIgnoreCase) && String.Equals(old.Colour,variant.Colour,StringComparison.OrdinalIgnoreCase)) restock=true;
                    receipts.Add(new InvoiceLine{name=name,size=variant.Size,colour=variant.Colour,quantity=variant.InitialQuantity.ToString(),unit_cost=QuickCost.Text.Trim(),selling_price=QuickSell.Text.Trim()});
                }
                UpdateSizeCount(null,null);
                if(restock && MessageBox.Show(this,name+" • "+QuickTotal.Text+"\n"+L("Add these pieces to existing stock and use the entered prices?","मौजूदा स्टॉक में जोड़ें और भरे मूल्य लगाएँ?"),L("Add stock","स्टॉक जोड़ें"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                var created = restock ? _products.ImportInvoice(_currentSession.Token,"Stock "+Guid.NewGuid().ToString("N"),receipts,draft) : _products.CreateProduct(_currentSession.Token, draft, variants, true);
                var summary = QuickTotal.Text;
                ResetQuickEntry();
                StockColumns(false);
                StockList_Click(sender, e);
                CreatedBarcodes.Text = "";
                StockFilter.SelectedIndex=0; InventorySearchText.Text = name;
                SearchInventory_Click(sender, e);
                foreach (InventoryItem row in InventoryGrid.Items)
                    foreach(var saved in created) if (row.VariantId==saved.VariantId) InventoryGrid.SelectedItems.Add(row);
                InventoryStatus.Text = name + L(" saved. "," सहेजा गया। ") + summary;
            }
            catch (Exception ex) { QuickError.Text = ex.Message; }
        }
    }
}
