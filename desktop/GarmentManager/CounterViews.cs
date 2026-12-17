using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GarmentManager.Analytics;
using GarmentManager.Billing;
using GarmentManager.Security;

namespace GarmentManager
{
    public partial class MainWindow
    {
        private void FilterChanged(object sender,SelectionChangedEventArgs e){
            if(IsLoaded && _currentSession!=null && !_stockHistory) SearchInventory_Click(sender,e);
        }
        private void MultiTick(object sender,System.Windows.Input.MouseButtonEventArgs e){
            var grid=(DataGrid)sender;
            var node=e.OriginalSource as DependencyObject;
            while(node!=null && !(node is DataGridCell) && node!=grid)
                node=node is FrameworkContentElement?((FrameworkContentElement)node).Parent:VisualTreeHelper.GetParent(node);
            var cell=node as DataGridCell;
            if(cell==null || cell.Column!=grid.Columns[0])return;
            e.Handled=true;
            if(!grid.CommitEdit(DataGridEditingUnit.Row,true))return;
            var item=cell.DataContext;
            bool adding=!grid.SelectedItems.Contains(item);
            if(adding)grid.SelectedItems.Add(item);else grid.SelectedItems.Remove(item);
            var line=item as ReturnableLine;
            if(line!=null){
                if(!adding)line.QuantityToReturn="0";
                else if(line.QuantityToReturn=="0" && line.RemainingQuantity>0)line.QuantityToReturn="1";
                grid.Items.Refresh();
            }
        }

        private string ShortcutFile { get {return _databasePath+".quick-expenses";} }
        private DateTime lastShortcut;
        private readonly List<string[]> presets=new List<string[]>();
        private void LoadQuickExpenses(){
            QuickExpenses.Children.Clear();
            presets.Clear();
            presets.Add(new[]{"Vendor","Maharashtra Vendors","Payment","1000"});
            presets.Add(new[]{"Employee","Raju","Tiffin","160"});
            presets.Add(new[]{"Employee","","Tea",""});
            try{
                if(File.Exists(ShortcutFile))foreach(var row in File.ReadAllLines(ShortcutFile)){
                    var parts=row.Split('\t');
                    if(parts.Length==4)presets.Add(parts);
                }
            }catch(IOException){QuickExpenseStatus.Text="Could not read saved shortcuts.";}
            foreach(var entry in presets){
                var p=entry;
                var button=new Button{Content=(p[3]==""?"": "₹"+p[3]+"  ")+p[1]+" "+p[2],ToolTip=p[0]+" expense",Margin=new Thickness(0,6,6,4)};
                button.Click+=delegate{
                    if(p[3]==""){ExpenseEditor(p);return;}
                    if(_currentSession==null || _currentSession.Role!=UserRole.Admin)return;
                    if(DateTime.UtcNow-lastShortcut<TimeSpan.FromSeconds(1))return;
                    try{
                        var amount=Decimal.Parse(p[3],NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture);
                        _analytics.AddExpense(_currentSession.Token,p[0],amount,p[1]==""?p[2]:p[1]+" — "+p[2],DateTime.Now);
                    }catch(Exception ex){QuickExpenseStatus.Text=ex.Message;return;}
                    lastShortcut=DateTime.UtcNow;
                    QuickExpenseStatus.Text="Saved ₹"+p[3]+"  "+p[1]+" "+p[2]+"  •  "+DateTime.Now.ToShortTimeString();
                    RefreshToday();
                };
                QuickExpenses.Children.Add(button);
            }
        }
        private void NewQuickExpense(object sender,RoutedEventArgs e){ExpenseEditor(new[]{"General","","",""});}
        private void ExpenseEditor(string[] seed){
            if(_currentSession==null || _currentSession.Role!=UserRole.Admin)return;
            var token=_currentSession.Token;
            var dialog=new Window{Owner=this,Title="Record expense",Width=410,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,ResizeMode=ResizeMode.NoResize};
            var panel=new StackPanel{Margin=new Thickness(22)};
            dialog.Content=panel;
            var kind=new ComboBox{ItemsSource=new[]{"General","Employee","Vendor"},SelectedItem=seed[0]};
            var party=new ComboBox{IsEditable=true};
            var amount=new TextBox{Text=seed[3],MaxLength=15};
            var note=new TextBox{Text=seed[2],MaxLength=160};
            var remember=new CheckBox{Content="Add to dashboard shortcuts",Margin=new Thickness(0,12,0,8)};
            var status=new TextBlock{Foreground=Brushes.DarkRed,TextWrapping=TextWrapping.Wrap};
            var record=new Button{Content="Save expense",Background=Brushes.RoyalBlue,Foreground=Brushes.White,Height=40};
            Action<string,Control> field=(label,control)=>{
                panel.Children.Add(new TextBlock{Text=label,Margin=new Thickness(0,10,0,4)});
                control.MinHeight=32;panel.Children.Add(control);
            };
            field("Expense type",kind);field("Employee or vendor",party);field("Amount (₹)",amount);field("Description",note);
            panel.Children.Add(remember);panel.Children.Add(status);panel.Children.Add(record);
            Action names=()=>{
                party.IsEnabled=kind.SelectedIndex!=0;
                var options=presets.Where(x=>x[0]==(string)kind.SelectedItem && x[1]!="").Select(x=>x[1]).ToList();
                if(kind.SelectedIndex==2)options.AddRange(_analytics.VendorNames(token));
                if(kind.SelectedIndex==1)options.AddRange(_employeeService.GetEmployees(token,false).Select(x=>x.FullName));
                party.ItemsSource=options.Distinct().ToList();party.Text="";
            };
            try{names();}catch(Exception ex){QuickExpenseStatus.Text=ex.Message;return;}
            party.Text=seed[1];
            kind.SelectionChanged+=delegate{try{names();}catch(Exception ex){status.Text=ex.Message;}};
            record.Click+=delegate{
                string[] data;
                try{
                    var price=ParseMoney(amount.Text,"Amount");
                    var person=party.Text.Trim().Replace("\t"," ");
                    var desc=note.Text.Trim().Replace("\t"," ");
                    if(desc=="" || price<=0)throw new ArgumentException("Enter a description and positive amount.");
                    if(kind.SelectedIndex==2 && person=="")throw new ArgumentException("Select or type a vendor.");
                    data=new[]{(string)kind.SelectedItem,person,desc,price.ToString("0.##",CultureInfo.InvariantCulture)};
                    _analytics.AddExpense(token,data[0],price,person==""?desc:person+" — "+desc,DateTime.Now);
                }catch(Exception ex){status.Text=ex.Message;return;}
                record.IsEnabled=false;
                QuickExpenseStatus.Text="Saved ₹"+data[3]+"  "+data[1]+" "+data[2];
                if(remember.IsChecked==true && !presets.Any(x=>x.SequenceEqual(data))){
                    try{File.AppendAllText(ShortcutFile,String.Join("\t",data)+Environment.NewLine);}
                    catch(Exception){QuickExpenseStatus.Text+=" • Shortcut could not be saved.";}
                }
                dialog.Close();RefreshToday();
            };
            dialog.Loaded+=delegate{amount.Focus();amount.SelectAll();};
            dialog.ShowDialog();
        }
        private string _loadedBill;
        private void LoadDaySales(){
            if(_exchangeRows!=null && _exchangeRows.Count>0){
                ReturnStatus.Text="Remove replacements before changing the sales list.";
                return;
            }
            _loadedBill=null;
            DayBills.ItemsSource=null;
            ReturnableLinesGrid.ItemsSource=null;
            ReturnBillNumber.Clear();
            DayCount.Text="";
            if(_currentSession==null || !SaleDay.SelectedDate.HasValue)return;
            try{
                var bills=_billing.SalesOn(_currentSession.Token,SaleDay.SelectedDate.Value);
                DayBills.ItemsSource=bills;
                DayCount.Text=bills.Count+L(bills.Count==1?" bill":" bills"," बिल");
                ReturnStatus.Text=bills.Count==0?L("No sales on this date.","इस दिन बिक्री नहीं हुई।"):"";
            }catch(Exception ex){ReturnStatus.Text=ex.Message;}
        }
        private void SaleDayChanged(object sender,SelectionChangedEventArgs e){
            if(_exchangeRows!=null && _exchangeRows.Count>0){
                SaleDay.SelectedDateChanged-=SaleDayChanged;
                try{SaleDay.SelectedDate=e.RemovedItems.Count==0?(DateTime?)null:(DateTime)e.RemovedItems[0];}
                finally{SaleDay.SelectedDateChanged+=SaleDayChanged;}
            }
            LoadDaySales();
        }
        private void SalesToday_Click(object sender,RoutedEventArgs e){
            if(SaleDay.SelectedDate==DateTime.Today)LoadDaySales();else SaleDay.SelectedDate=DateTime.Today;
        }
        private void DayBillChanged(object sender,SelectionChangedEventArgs e){
            var row=DayBills.SelectedItem as DaySale;
            if(row==null)return;
            if(_exchangeRows.Count>0 && row.Bill!=_loadedBill){
                ReturnStatus.Text=L("Remove replacement lines before switching bills.","पहले बदले जाने वाले सामान हटाएँ।");
                DayBills.UnselectAll();return;
            }
            ReturnBillNumber.Text=row.Bill;
            ReturnSettlementMethod.SelectedIndex=row.Mode=="UPI"?1:0;
            ReturnReason.Clear();
            FindReturnBill_Click(sender,e);
        }
        private void QuickReturn_Click(object sender,RoutedEventArgs e){
            ReturnableLinesGrid.CommitEdit(DataGridEditingUnit.Cell,true);
            ReturnableLinesGrid.CommitEdit(DataGridEditingUnit.Row,true);
            if(ReturnableLinesGrid.SelectedItems.Count>1){ReturnStatus.Text="Review quantities and use Process return / exchange for multiple lines.";return;}
            var item=ReturnableLinesGrid.SelectedItem as ReturnableLine;
            if(item==null || _loadedBill!=ReturnBillNumber.Text.Trim()){ReturnStatus.Text=L("Choose the bill and item first.","पहले बिल और सामान चुनें।");return;}
            if(_exchangeRows.Count!=0 || ReturnTypeChoice.SelectedIndex!=0){ReturnStatus.Text="Use Process return / exchange for replacements.";return;}
            int count;
            if(!int.TryParse(item.QuantityToReturn,out count)||count<0){ReturnStatus.Text="Check quantity.";return;}
            if(count==0) count=1;
            if(count>item.RemainingQuantity){ReturnStatus.Text=L("Not enough pieces left to return.","इतने पीस वापस नहीं हो सकते।");return;}
            if(ReturnableLinesGrid.Items.Cast<ReturnableLine>().Any(x=>x!=item && x.QuantityToReturn!="0")){
                ReturnStatus.Text="Use Process return / exchange for multiple lines.";return;
            }
            var mode=ReturnSettlementMethod.SelectedIndex==1?"UPI":"Cash";
            if(MessageBox.Show(this,_loadedBill+"\n"+item.ProductName+"  "+item.Size+"  "+item.Colour+" × "+count+
                "\n"+item.ConditionLabel+"\n"+L("Refund ","वापसी ")+ReportMoney(item.UnitRefund*count)+" • "+mode+"?",
                L("Confirm return","वापसी पक्की करें"),MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            item.QuantityToReturn=count.ToString();
            if(String.IsNullOrWhiteSpace(ReturnReason.Text))ReturnReason.Text="Customer return";
            ProcessReturn_Click(sender,e);
        }
        private void TeamCreate_Click(object sender,RoutedEventArgs e){
            TeamForm.Visibility=TeamForm.Visibility==Visibility.Visible?Visibility.Collapsed:Visibility.Visible;
            if(TeamForm.Visibility==Visibility.Visible)EmployeeName.Focus();
        }
        private void TeamMode_Click(object sender,RoutedEventArgs e){
            bool ledger=sender==TeamLedger;
            TeamLedgerPane.Visibility=ledger?Visibility.Visible:Visibility.Collapsed;
            TeamAttendancePane.Visibility=ledger?Visibility.Collapsed:Visibility.Visible;
            ReportChoice(TeamAttendance,!ledger); ReportChoice(TeamLedger,ledger);
        }
        private void RefreshStockAlert(){
            StockAlert.Visibility=Visibility.Collapsed;
            if(_currentSession==null || _currentSession.Role!=UserRole.Admin)return;
            try{
                var low=_products.GetLowStock(_currentSession.Token,1,5);
                if(low.TotalItems==0)return;
                StockAlert.Content=L("Low stock  ","कम स्टॉक  ")+low.TotalItems;
                StockAlert.ToolTip=String.Join("\n",low.Items.Select(x=>x.Name+" "+x.Size+" • "+x.Quantity));
                StockAlert.Visibility=Visibility.Visible;
            }catch(Exception ex){GarmentManager.Data.AppLogger.Write("Stock reminder unavailable",ex);}
        }
        private void StockAlert_Click(object sender,RoutedEventArgs e){
            ShowProducts_Click(sender,e);
            LowStock_Click(sender,e);
        }
        private void DrawInsights(BusinessReport report){
            DailyBars.Children.Clear();
            var dates=report.Trends.Skip(Math.Max(0,report.Trends.Count-14)).ToList();
            decimal peak=dates.Count==0?1:Math.Max(1,dates.Max(x=>Math.Abs(x.NetSales)));
            foreach(var day in dates){
                var column=new StackPanel{ToolTip=day.Date+"  "+ReportMoney(day.NetSales)};
                var track=new Grid{Height=72,Margin=new Thickness(3,0,3,0)};
                track.Children.Add(new Border{Background=day.NetSales<0?Brushes.IndianRed:Brushes.Teal,MaxWidth=52,CornerRadius=new CornerRadius(3,3,0,0),VerticalAlignment=VerticalAlignment.Bottom,Height=72*(double)(Math.Abs(day.NetSales)/peak)});
                column.Children.Add(track);
                DateTime date;
                column.Children.Add(new TextBlock{Text=DateTime.TryParse(day.Date,out date)?date.ToString("dd/MM"):day.Date,FontSize=11,HorizontalAlignment=HorizontalAlignment.Center});
                DailyBars.Children.Add(column);
            }
            ProductBars.Children.Clear(); ProfitFlow.Children.Clear();
            var ranked=report.TopProducts.Where(p=>p.NetSales>0).OrderByDescending(p=>p.NetSales).Take(3).ToList();
            if(ranked.Count==0)ProductBars.Children.Add(new TextBlock{Text=L("No positive sales yet","अभी बिक्री नहीं हुई।")});
            foreach(var item in ranked){
                var row=new DockPanel();
                var amount=new TextBlock{Text=ReportMoney(item.NetSales),FontWeight=FontWeights.SemiBold,FontSize=12};
                DockPanel.SetDock(amount,Dock.Right);
                row.Children.Add(amount);
                string label=item.ProductName+" · "+item.Size+" "+item.Colour;
                row.Children.Add(new TextBlock{Text=label,ToolTip=label,FontSize=12,TextTrimming=TextTrimming.CharacterEllipsis});
                ProductBars.Children.Add(row);
                var graph=new Grid{Height=5,Background=Brushes.AliceBlue,Margin=new Thickness(0,2,0,4)};
                double part=(double)(item.NetSales/ranked[0].NetSales);
                graph.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(part,GridUnitType.Star)});
                graph.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(1-part,GridUnitType.Star)});
                graph.Children.Add(new Border{Background=Brushes.RoyalBlue,CornerRadius=new CornerRadius(2)});
                ProductBars.Children.Add(graph);
            }
            Action<string,decimal?> step=(name,value)=>{
                var line=new DockPanel{Margin=new Thickness(0,1,0,3)};
                var n=new TextBlock{Text=value.HasValue?ReportMoney(value.Value):"—",FontWeight=FontWeights.SemiBold};
                DockPanel.SetDock(n,Dock.Right);
                line.Children.Add(n);line.Children.Add(new TextBlock{Text=name,TextWrapping=TextWrapping.Wrap});
                ProfitFlow.Children.Add(line);
            };
            step(L("Net sales","शुद्ध बिक्री"),report.NetSales);
            step(L("↓ After item costs","↓ लागत के बाद"),report.GrossProfit);
            step(L("↓ After expenses","↓ खर्च के बाद"),report.OperatingProfitEstimate);
        }
    }
}
