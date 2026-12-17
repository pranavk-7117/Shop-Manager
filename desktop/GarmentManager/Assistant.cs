using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using System.IO;
using System.Diagnostics;
using System.Runtime.InteropServices;
using GarmentManager.Inventory;

namespace GarmentManager
{
    public partial class MainWindow
    {
        internal sealed class StockCommand
        {
            internal string Name, Cost, Sell;
            internal List<string> Colours = new List<string>();
            internal Dictionary<string,int> Counts = new Dictionary<string,int>();
        }

        internal static string Words(string input)
        {
            string s = input.ToLowerInvariant();
            for(int i=0;i<10;i++) s=s.Replace((char)('०'+i),(char)('0'+i));
            s=" "+Regex.Replace(s.Trim(),@"[\s,।.?!-]+"," ")+" ";
            foreach(var pair in new[]{
                "thirty six:36","thirty four:34","thirty two:32","thirty eight:38","छत्तीस:36","चौंतीस:34","बत्तीस:32",
                "one:1","two:2","three:3","four:4","five:5","एक:1","दो:2","तीन:3","चार:4","पांच:5",
                "फॉर्मल:formal","फार्मल:formal","पैंट:pant","पेंट:pant","अरमानी:armani","शर्ट:shirt",
                "काला:black","काली:black","ब्लैक:black","नीला:blue","नीली:blue","ब्लू:blue","सफेद:white","लाल:red",
                "क्वांटिटी:qty","पीस:qty","quantity:qty","qunatity:qty","pieces:qty","साइज़:size","साइज:size",
                "कैश:cash","नकद:cash","यूपीआई:upi","u p i:upi","पिछले:last","पिछला:last","बिल:bill","से:to"})
            {
                var p=pair.Split(':'); s=s.Replace(" "+p[0]+" "," "+p[1]+" ");
            }
            return s.Trim();
        }

        internal static string PaymentTarget(string words)
        {
            if (!Regex.IsMatch(words,@"\blast bill\b") || Regex.IsMatch(words,@"\b(no|not|don't|never|नहीं|मत)\b")) return null;
            var match=Regex.Match(words,@"^(?:make changes in the |change |change the |the )?last bill (?:change mode of payment |change payment |payment |का |में )?(?:from )?(cash|upi) to (cash|upi)(?: कर दो| कर 2| करो| में बदलो)?$");
            if(!match.Success || match.Groups[1].Value==match.Groups[2].Value) return null;
            return match.Groups[2].Value=="upi" ? "UPI" : "Cash";
        }

        internal static StockCommand ParseStock(string input)
        {
            var result=new StockCommand();
            string raw=input.ToLowerInvariant();
            for(int i=0;i<10;i++) raw=raw.Replace((char)('०'+i),(char)('0'+i));
            raw=Regex.Replace(raw,@"(?<!\d)(\d{1,3}),(\d{3})(?!\d)","$1$2");
            raw=Regex.Replace(raw,@"(?<![\p{L}\p{M}])(?<key>cost(?:\s+price)?|purchase(?:\s+price)?|खरीद(?: मूल्य)?|लागत|selling(?:\s+price)?|sale price|बिक्री(?: मूल्य)?|बेचने का दाम|price)\s*(?:is\s+|of\s+)?[:=]?\s*(?:₹|rs\.?|rupees)?\s*(?<amount>\d+(?:\.\d{1,2})?)(?!\d|\.\d)\s*(?:rupees|रुपये)?",delegate(Match m){
                string amount=m.Groups["amount"].Value;
                bool cost=Regex.IsMatch(m.Groups["key"].Value,@"^(cost|purchase|खरीद|लागत)");
                if((cost?result.Cost:result.Sell)!=null) throw new ArgumentException("Give one cost and one selling price.");
                if(cost) result.Cost=amount; else result.Sell=amount;
                return " ";
            });
            if(Regex.IsMatch(raw,@"\b(cost|selling|price|purchase)\b|₹|\d\.\d")) throw new ArgumentException("Try cost 200 selling price 500.");
            string words=Words(raw).Replace("t shirt","tshirt");
            if(words.Length>240 || Regex.IsMatch(words,@"\b(bill|cash|upi|delete|remove|cancel|sell|no|not|नहीं|मत)\b"))
                throw new ArgumentException("Try: last bill cash to UPI");
            words=Regex.Replace(words,@"\b(extra large|small|medium|large)\b",m=>m.Value=="small"?"s":m.Value=="medium"?"m":m.Value=="large"?"l":"xl");
            int quantity=1;
            var leading=Regex.Match(words,@"^(\d+)\s+(?!size\b|qty\b)");
            if(leading.Success){
                quantity=CountPieces(leading.Groups[1].Value);
                words=words.Substring(leading.Length);
            }
            var single=Regex.Match(words,@"(?:^|\s)(?:qty\s+(\d+)|(\d+)\s+qty)(?:$|\s)");
            if(single.Success && Regex.Matches(words,@"\bqty\b").Count==1){
                if(leading.Success) throw new ArgumentException("Check quantity.");
                quantity=CountPieces(single.Groups[1].Value+single.Groups[2].Value);
                words=words.Remove(single.Index,single.Length).Insert(single.Index," ").Trim();
            }
            if(quantity<1) throw new ArgumentException("Check quantity.");
            var names=new List<string>();
            var numbers=new List<string>();
            bool started=false;
            foreach(string part in words.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries))
            {
                if(new[]{"add","stock","entry","and","और","size","colour","color","जोड़ें","डालो"}.Contains(part)) continue;
                if(" black blue red white green grey gray pink yellow brown orange purple navy beige maroon ".Contains(" "+part+" "))
                {
                    string colour=Char.ToUpperInvariant(part[0])+part.Substring(1);
                    if(!result.Colours.Contains(colour)) result.Colours.Add(colour);
                }
                else if(Regex.IsMatch(part,@"^(?:[0-9]{1,4}|xs|s|m|l|xl|xxl|3xl|qty)$"))
                {
                    if(names.Count>0) started=true;
                    numbers.Add(part.ToUpperInvariant());
                }
                else if(started || !Regex.IsMatch(part,@"^[\p{L}\p{M}]+$")) throw new ArgumentException("Check size, quantity and colour.");
                else names.Add(part);
            }
            result.Name=System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(String.Join(" ",names)).Replace("Tshirt","T-shirt");
            if(result.Colours.Count==0) result.Colours.Add("NA");
            if(numbers.Count==0) numbers.Add("NA");
            if(numbers.Count>1 && leading.Success) throw new ArgumentException("Use a quantity for each size.");
            for(int i=0;i<numbers.Count;)
            {
                string size=numbers[i++];
                int count=quantity;
                if(size=="QTY" || size=="0" || result.Counts.ContainsKey(size)) throw new ArgumentException("Check sizes.");
                if(i<numbers.Count)
                {
                    if(i+1>=numbers.Count || (numbers[i]!="QTY" && numbers[i+1]!="QTY") ||
                       !Int32.TryParse(numbers[i]=="QTY"?numbers[i+1]:numbers[i],out count) || count<1)
                        throw new ArgumentException("Try: 36 size 2 quantity 34 size 2 quantity");
                    i+=2;
                }
                result.Counts.Add(size,count);
            }
            return result;
        }

        private void ApplyStockCommand(StockCommand plan, Window reviewOwner=null)
        {
            RequireAdminForInventory();
            if((HasPieces() || QuickName.Text.Trim()!="") && reviewOwner!=null &&
                MessageBox.Show(reviewOwner,L("Replace your unsaved stock entry?","अधूरी एंट्री बदलें?"),"Stock",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            var matches=_products.AssistantItems(_currentSession.Token,plan.Name);
            var match=matches.FirstOrDefault();
            if(matches.Any(x=>x.Name!=match.Name)) throw new ArgumentException("Several matching names. Receive by barcode.");
            ShowProducts_Click(this,new RoutedEventArgs());
            NewMode_Click(this,new RoutedEventArgs());
            ResetQuickEntry();
            _filling=true;
            try {
                QuickName.Text=match==null?plan.Name:match.Name;
                if(match!=null){
                    QuickType.Text=match.Category;
                    QuickDescription.Text=match.Description;
                }
                var exact=matches.Where(x=>plan.Counts.ContainsKey(x.Size) && plan.Colours.Contains(x.Colour,StringComparer.OrdinalIgnoreCase)).ToList();
                if(exact.Count==plan.Counts.Count*plan.Colours.Count && exact.Count>0){
                    if(exact.All(x=>x.CostPrice==exact[0].CostPrice) && exact[0].CostPrice.HasValue)
                        QuickCost.Text=exact[0].CostPrice.Value.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
                    if(exact.All(x=>x.SellingPrice==exact[0].SellingPrice))
                        QuickSell.Text=exact[0].SellingPrice.ToString("0.##",System.Globalization.CultureInfo.InvariantCulture);
                }
                if(plan.Cost!=null) QuickCost.Text=plan.Cost;
                if(plan.Sell!=null) QuickSell.Text=plan.Sell;
                SetSizeList(plan.Counts.Keys);
                QuickColour.Text=plan.Colours[0];
                foreach(string colour in plan.Colours.Skip(1)) AddColour(colour);
                foreach(var row in ColourRows()) foreach(var pair in plan.Counts) row.Counts[pair.Key].Text=pair.Value.ToString();
                InventoryStatus.Text=L("Review and edit before saving.","सहेजने से पहले जाँचें और बदलें।");
            } finally { _filling=false; }
            if(QuickCost.Text=="") QuickCost.Focus(); else QuickSell.Focus();
        }

        [DllImport("winmm.dll",CharSet=CharSet.Unicode)]
        private static extern int mciSendString(string command,IntPtr buffer,int length,IntPtr window);
        private static void Mic(string command)
        {
            if(mciSendString(command,IntPtr.Zero,0,IntPtr.Zero)!=0) throw new InvalidOperationException("Check microphone access and recording settings.");
        }

        private static string DirectIntent(string raw)
        {
            var text=Words(raw);
            if(Regex.IsMatch(text,@"\b(delete|erase|drop|reverse|refund money|cancel|remove)\b"))return "unknown";
            if(Regex.IsMatch(text,@"low stock|running (low|out)|nearly sold out|almost sold out|reorder|restock list|कम स्टॉक|स्टॉक कम"))return "low";
            if(Regex.IsMatch(text,@"best sell|top (sell|product|item)|most sold|सबसे ज्यादा|सबसे अधिक"))return "top";
            if(Regex.IsMatch(text,@"last bill|recent bill|latest bill"))return "last";
            if(Regex.IsMatch(text,@"\b(return|returns|exchange)\b|वापसी"))return "returns";
            if(Regex.IsMatch(text,@"\b(team|payroll|attendance|employees?)\b|कर्मचारी|हाजिरी"))return "team";
            if(Regex.IsMatch(text,@"add expense|record expense|खर्च जोड़"))return "expense";
            if(Regex.IsMatch(text,@"this month|monthly report|इस महीने"))return "month";
            if(Regex.IsMatch(text,@"last 7 days|past 7 days|last seven days|weekly report|सात दिन"))return "week";
            if(Regex.IsMatch(text,@"^(open |show )?(stock|inventory|stock list|स्टॉक)$"))return "inventory";
            if(Regex.IsMatch(text,@"^(open |start |new )?(billing|bill|बिल)$"))return "bill";
            if(Regex.IsMatch(text,@"^(new item|add stock|new product)$"))return "new";
            if(Regex.IsMatch(text,@"\b(cost|selling|qty|size|add|shirt|pant|socks|jeans|kurta|saree)\b|लागत|खरीद|बिक्री मूल्य|₹|^\d+ "))return "draft";
            if(Regex.IsMatch(text,@"^reports?$|open reports|रिपोर्ट दिखा"))return "report";
            if(Regex.IsMatch(text,@"today|sales|profit|revenue|आज|मुनाफा|बिक्री"))return "sales";
            return "";
        }

        private static string LocalIntent(string query)
        {
            string folder=AppDomain.CurrentDomain.BaseDirectory;
            if(!File.Exists(Path.Combine(folder,"shop-model","model.safetensors")))return "unknown";
            string python=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Python\Python311\python.exe");
            string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
            try{
                File.WriteAllText(path,query);
                using(var proc=Process.Start(new ProcessStartInfo(python,"-I intent.py \""+path+"\" \""+path+".out\""){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true})){
                    if(!proc.WaitForExit(90000)){proc.Kill();return "unknown";}
                    if(proc.ExitCode!=0)return "unknown";
                }
                return File.ReadAllText(path+".out").Trim();
            }finally{File.Delete(path);File.Delete(path+".out");}
        }

        private string ShopAnswer(string action,string token)
        {
            if(action=="low"){
                var page=_products.GetLowStock(token,1,6);
                return page.TotalItems+L(" low-stock variants"," कम स्टॉक")+"\n"+String.Join("\n",page.Items.Select(x=>x.Name+" · "+x.Colour+" "+x.Size+"   × "+x.Quantity));
            }
            if(action=="last"){
                var last=_billing.GetRecentSales(token,1,1).FirstOrDefault();
                return last==null?L("No bills yet.","कोई बिल नहीं।"):last.BillNumber+"  •  "+ReportMoney(last.Total)+"  •  "+last.PaymentLabel;
            }
            if(action=="sales" || action=="top"){
                var report=_analytics.GetReport(token,DateTime.Today,DateTime.Today);
                if(action=="top")return report.TopProducts.Count==0?L("No sales today.","आज बिक्री नहीं हुई।"):
                    L("Today by net sales","आज की बिक्री")+"\n"+String.Join("\n",report.TopProducts.Take(5).Select(x=>x.ProductName+" "+x.Size+" · "+x.Colour+"   "+ReportMoney(x.NetSales)));
                return L("Today","आज")+"  •  "+report.SaleCount+L(" bills"," बिल")+"\n"+L("Net sales ","शुद्ध बिक्री ")+ReportMoney(report.NetSales)+
                    "\n"+L("Expenses ","खर्च ")+ReportMoney(report.Expenses)+"\n"+L("Est. profit ","अनुमानित लाभ ")+(report.OperatingProfitEstimate.HasValue?ReportMoney(report.OperatingProfitEstimate.Value):"—");
            }
            return null;
        }

        private void Assistant_Click(object sender,RoutedEventArgs e)
        {
            if(_currentSession==null || _currentSession.Role!=GarmentManager.Security.UserRole.Admin)
            {
                MessageBox.Show(this,L("Sign in as administrator first.","पहले एडमिन लॉग इन करें।"));return;
            }
            var token=_currentSession.Token;
            var box=new StackPanel{Margin=new Thickness(16)};
            var dialog=new Window{Title=L("Shop assistant","दुकान सहायक"),Owner=this,Width=405,SizeToContent=SizeToContent.Height,
                WindowStartupLocation=WindowStartupLocation.Manual,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,Content=box,Background=Brushes.White};
            var history=new StackPanel();
            var scroll=new ScrollViewer{Height=Math.Min(240,Math.Max(125,ActualHeight-390)),Content=history,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            box.Children.Add(new TextBlock{Text=L("✦  Shop assistant","✦  दुकान सहायक"),FontSize=19,FontWeight=FontWeights.SemiBold,Foreground=Brushes.MidnightBlue});
            box.Children.Add(scroll);
            Action<string,bool> bubble=(message,mine)=>{
                var line=new Border{CornerRadius=new CornerRadius(11),Background=mine?Brushes.RoyalBlue:Brushes.AliceBlue,MaxWidth=305,Padding=new Thickness(11,8,11,8),Margin=new Thickness(0,5,0,3),
                    HorizontalAlignment=mine?HorizontalAlignment.Right:HorizontalAlignment.Left,
                    Child=new TextBlock{Text=message,TextWrapping=TextWrapping.Wrap,Foreground=mine?Brushes.White:Brushes.MidnightBlue,FontSize=14}};
                history.Children.Add(line);
                scroll.ScrollToEnd();
            };
            bubble(L("Ask about sales, check low stock or describe an item to add.","बिक्री पूछें, कम स्टॉक देखें या नया सामान बोलें।"),false);
            var prompts=new WrapPanel{Margin=new Thickness(0,4,0,5)};
            box.Children.Add(prompts);
            var input=new TextBox{MinHeight=50,TextWrapping=TextWrapping.Wrap,MaxLength=240,FontSize=16};
            box.Children.Add(input);
            var info=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,10)};
            box.Children.Add(info);
            var buttons=new StackPanel{Orientation=Orientation.Horizontal};
            box.Children.Add(buttons);
            var lang=new ComboBox{ItemsSource=new[]{"English","हिन्दी"},SelectedIndex=L("en","hi")=="hi"?1:0,Width=101};
            var mic=new Button{Content=L("Speak","बोलें"),Margin=new Thickness(8,0,8,0)};
            var run=new Button{Content=L("Send","भेजें"),Background=Brushes.RoyalBlue,Foreground=Brushes.White,IsDefault=true};
            buttons.Children.Add(lang);buttons.Children.Add(mic);buttons.Children.Add(run);
            bool recording=false,busy=false;
            foreach(string hint in new[]{L("Sales today","आज बिक्री"),L("Low stock","कम स्टॉक"),L("Top sellers","सबसे अधिक")}){
                var chip=new Button{Content=hint,Padding=new Thickness(7,3,7,3),MinHeight=26};
                chip.Click+=delegate{if(!busy && !recording){input.Text=hint;run.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}};
                prompts.Children.Add(chip);
            }
            run.Click+=async delegate {
                try {
                    if(_currentSession==null || token!=_currentSession.Token) throw new InvalidOperationException("Sign in again.");
                    string raw=input.Text.Trim();
                    if(raw=="" || busy || recording)return;
                    bubble(raw,true);
                    info.Text="";
                    string target=PaymentTarget(Words(raw));
                    if(target!=null)
                    {
                        var bill=_billing.GetRecentSales(token,1,1).FirstOrDefault();
                        if(bill==null || bill.PaymentLabel==target) throw new InvalidOperationException("No matching last bill.");
                        if(MessageBox.Show(dialog,bill.BillNumber+"   ₹"+bill.Total+"\n"+bill.PaymentLabel+" → "+target+"\n"+L("Change payment record only?","केवल भुगतान का रिकॉर्ड बदलें?"),
                            dialog.Title,MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                        _billing.CorrectLastPayment(token,bill,target);
                        RefreshSalesHistory();RefreshToday();
                        MessageBox.Show(dialog,bill.BillNumber+"  •  "+target);
                    }
                    else
                    {
                        var lookup=Regex.Match(raw,@"^(?:(?:show |check |what is )?(?:the )?(?:stock|price|availability) (?:of |for )?|find |खोजो |दाम |स्टॉक )(?!entry\b|low\b)(.+?)[?.]*$",RegexOptions.IgnoreCase);
                        if(lookup.Success && lookup.Groups[1].Value.Trim().Length>0){
                            var page=_products.Search(token,lookup.Groups[1].Value.Trim(),1,6,false);
                            bubble(page.TotalItems==0?L("No matching product.","सामान नहीं मिला।"):
                                page.TotalItems+L(" matches"," परिणाम")+"\n"+String.Join("\n",page.Items.Select(x=>x.Name+" · "+x.Colour+" "+x.Size+"   × "+x.Quantity+"   ₹"+x.SellingPrice.ToString("0.##"))),false);
                            input.Clear();return;
                        }
                        string action=DirectIntent(raw);
                        if(action==""){
                            busy=true;mic.IsEnabled=run.IsEnabled=input.IsEnabled=false;
                            info.Text=L("Thinking locally…","सोच रहा हूँ…");
                            try{action=await Task.Run(()=>LocalIntent(raw));}
                            finally{busy=false;mic.IsEnabled=run.IsEnabled=input.IsEnabled=true;info.Text="";}
                        }
                        if(_currentSession==null || _currentSession.Token!=token)throw new InvalidOperationException("Sign in again.");
                        var answer=ShopAnswer(action,token);
                        if(answer!=null){bubble(answer,false);input.Clear();input.Focus();return;}
                        var args=new RoutedEventArgs();
                        switch(action){
                            case "week":case "month":case "report":case "expense":
                                ShowAnalytics_Click(this,args);
                                if(action=="week" || action=="month")ReportRange_Click(action=="week"?WeekRange:MonthRange,args);
                                if(action=="expense")ReportExpense_Click(this,args);
                                break;
                            case "team":ShowEmployees_Click(this,args);break;
                            case "returns":ShowReturns_Click(this,args);break;
                            case "bill":ShowBilling_Click(this,args);break;
                            case "inventory":case "new":ShowProducts_Click(this,args);if(action=="new")NewMode_Click(this,args);break;
                            case "draft":ApplyStockCommand(ParseStock(raw),dialog);break;
                            default:bubble(L("Try ‘sales today’, ‘open returns’ or ‘shirt cost 200 selling price 500’.","आज बिक्री या कम स्टॉक पूछें।"),false);return;
                        }
                    }
                    dialog.Close();
                }catch(Exception ex){info.Text=ex.Message;}
            };
            var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(25)};
            timer.Tick+=delegate{timer.Stop();if(recording)mic.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));};
            dialog.Closing+=delegate(object o,System.ComponentModel.CancelEventArgs args){
                if(busy){args.Cancel=true;return;}
                timer.Stop();if(recording)mciSendString("close gmvoice",IntPtr.Zero,0,IntPtr.Zero);
            };
            mic.Click+=async delegate {
                string file=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".wav");
                string folder=AppDomain.CurrentDomain.BaseDirectory;
                string python=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"Programs\Python\Python311\python.exe");
                try{
                    if(!recording){
                        if(!File.Exists(python)||(!File.Exists(Path.Combine(folder,"base.pt")) && !File.Exists(Path.Combine(folder,"small.pt")))||!File.Exists(Path.Combine(folder,"voice.py")))
                            throw new InvalidOperationException(L("Offline voice pack missing. Type a command.","वॉइस पैक उपलब्ध नहीं है। निर्देश लिखें।"));
                        Mic("open new type waveaudio alias gmvoice");
                        Mic("set gmvoice time format milliseconds format tag pcm channels 1 samplespersec 16000 bitspersample 16 alignment 2 bytespersec 32000");
                        Mic("record gmvoice to 26000");
                        recording=true;timer.Start();mic.Content=L("Stop","रोकें");run.IsEnabled=false;info.Text=L("Listening…","सुन रहा है…");return;
                    }
                    timer.Stop();Mic("stop gmvoice");Mic("save gmvoice \""+file+"\"");Mic("close gmvoice");recording=false;
                    busy=true;mic.IsEnabled=false;input.IsEnabled=false;info.Text=L("Recognising locally…","आवाज़ पहचान रहे हैं…");
                    string language=lang.SelectedIndex==0?"en":"hi";
                    input.Text=await System.Threading.Tasks.Task.Run(delegate{
                        using(var proc=Process.Start(new ProcessStartInfo(python,"-I voice.py \""+file+"\" "+language+" \""+file+".txt\""){WorkingDirectory=folder,UseShellExecute=false,CreateNoWindow=true}))
                        {
                            if(!proc.WaitForExit(90000)){proc.Kill();throw new TimeoutException("Speech timed out.");}
                            if(proc.ExitCode!=0)throw new InvalidOperationException("Speech failed. Check microphone and Whisper installation.");
                        }
                        return File.ReadAllText(file+".txt");
                    });
                    info.Text=L("Check the transcript, then send.","पहले शब्द जाँचें।");
                }catch(Exception ex){timer.Stop();mciSendString("close gmvoice",IntPtr.Zero,0,IntPtr.Zero);recording=false;info.Text=ex.Message;}
                finally{
                    if(!recording){busy=false;mic.Content=L("Speak","बोलें");run.IsEnabled=mic.IsEnabled=input.IsEnabled=true;}
                    try{File.Delete(file);File.Delete(file+".txt");}catch(IOException){info.Text="Check temporary audio cleanup.";}
                }
            };
            dialog.Loaded+=delegate{
                var work=SystemParameters.WorkArea;
                dialog.Left=Math.Max(work.Left,(WindowState==WindowState.Maximized?work.Right:Left+ActualWidth)-dialog.ActualWidth-24);
                dialog.Top=Math.Max(work.Top,(WindowState==WindowState.Maximized?work.Bottom:Top+ActualHeight)-dialog.ActualHeight-32);
                input.Focus();};dialog.ShowDialog();
        }
    }
}
