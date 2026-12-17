using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace GarmentManager
{
    public partial class MainWindow
    {
        private bool _hindi;
        private readonly List<Action> _captions = new List<Action>();
        private string L(string english, string hindi) { return _hindi ? hindi : english; }

        private const string Translations = @"WORKSPACE|कार्यस्थल
Home|होम
Billing|बिलिंग
Returns|वापसी
Inventory|स्टॉक
Reports|रिपोर्ट
Team|कर्मचारी
Sign out|लॉग आउट
Shop access|दुकान में प्रवेश
Set up your shop|दुकान सेट करें
Username|यूज़र नाम
Display name|नाम
Password (10 characters minimum)|पासवर्ड (कम से कम 10 अक्षर)
Confirm password|पासवर्ड दोबारा भरें
Create administrator|एडमिन बनाएं
Sign in|लॉग इन
Enter your password or cashier PIN to continue.|पासवर्ड या कैशियर पिन दर्ज करें।
Password|पासवर्ड
Sign in with password|पासवर्ड से लॉग इन
Cashier PIN|कैशियर पिन
Sign in with PIN|पिन से लॉग इन
Refresh|रीफ़्रेश
Today|आज
Net sales|शुद्ध बिक्री
Bills|बिल
Expenses|खर्च
Quick actions|मुख्य काम
Open billing   F2|बिल बनाएं   F2
Returns & exchanges|वापसी और बदलाव
Products & stock|सामान और स्टॉक
Shop settings|दुकान की सेटिंग
Add a cashier|कैशियर जोड़ें
Create cashier|कैशियर बनाएं
Backups and recovery|बैकअप और रिकवरी
Back up database|बैकअप लें
Restore database|बैकअप से वापस लाएं
Cloud connection|क्लाउड कनेक्शन
Sign in and enable sync|लॉग इन करके सिंक करें
Sync now|अभी सिंक करें
Recent bills|पिछले बिल
Back to bill|बिल पर लौटें
New bill|नया बिल
Previous|पिछला
Next|अगला
Bill number|बिल नंबर
Date/time (UTC)|दिनांक (UTC)
Cashier|कैशियर
Payment|भुगतान
Total|कुल
Scan barcode • Enter to pay|बारकोड स्कैन करें • भुगतान के लिए Enter
Add item|जोड़ें
Item|सामान
Qty|मात्रा
Price (₹)|दाम (₹)
Amount (₹)|राशि (₹)
Scan the first item to start a bill|बिल शुरू करने के लिए सामान स्कैन करें
Clear bill|बिल खाली करें
Remove item|सामान हटाएं
0 items|0 पीस
Cash|नकद
Total payable|कुल भुगतान
Complete sale|बिल पूरा करें
Find original bill|मूल बिल खोजें
Product|सामान
Variant|प्रकार
Colour|रंग
Sold|बिके
Left|शेष
Refund/unit|वापसी दर
Return qty|वापसी मात्रा
Condition|स्थिति
Action|कार्य
Return|वापसी
Exchange|बदलाव
Settle by|भुगतान
Replacement items (exchange only)|बदले में दिया सामान
Add replacement barcode|नया बारकोड जोड़ें
Remove selected|चुनाव हटाएं
Size|साइज़
Final price|अंतिम दाम
Process return / exchange|वापसी या बदलाव करें
Reverse record|रिकॉर्ड वापस लें
Recent return records|हाल की वापसी
Original bill|असली बिल
Type|प्रकार
Refund|वापसी
Collected|प्राप्त
Business reports|दुकान की रिपोर्ट
From|से
To|तक
+ Add expense|+ खर्च जोड़ें
Refunds|वापसी राशि
Close|बंद करें
7 days|7 दिन
This month|इस महीने
Apply|देखें
Est. operating profit|अनुमानित लाभ
Current stock value|वर्तमान स्टॉक मूल्य
Top sellers|सबसे अधिक बिके
Categories|श्रेणियाँ
Daily sales|दैनिक बिक्री
Amount (₹)|राशि (₹)
Sales on|बिक्री की तारीख
Time|समय
Mode|भुगतान
Items|सामान
Return selected item|चुना सामान वापस लें
Select a bill above or enter a bill number|बिल चुनें या बिल नंबर डालें
Process all entered quantities|दर्ज मात्रा की वापसी करें
Top products · net sales|सबसे अधिक बिक्री
Sales to profit|बिक्री से लाभ
Daily net sales · last 14 active dates|दैनिक बिक्री · पिछली 14 सक्रिय तारीखें
+ Add employee|+ कर्मचारी जोड़ें
Salary and loans|वेतन और ऋण
Salary due|देय वेतन
Paid|भुगतान हुआ
Pending|बाकी
Attendance|हाज़िरी
Full name|पूरा नाम
Employee code|कर्मचारी कोड
Job title|पद
Refresh report|रिपोर्ट अपडेट करें
Top selling variants|सबसे अधिक बिके
Net qty|कुल मात्रा
Category analysis|श्रेणी रिपोर्ट
Category|श्रेणी
Daily trend|दैनिक बिक्री
Date|तारीख
Gross profit|सकल लाभ
Low stock|कम स्टॉक
Threshold|सीमा
Record business expense|दुकान का खर्च लिखें
Save expense|खर्च सहेजें
Expense category|खर्च की श्रेणी
Entries|एंट्री
Employees, attendance & payroll|कर्मचारी, हाज़िरी और वेतन
Create employee|कर्मचारी जोड़ें
Create|जोड़ें
Code|कोड
Name|नाम
Role|भूमिका
Monthly salary|मासिक वेतन
Active|सक्रिय
Refresh employees|सूची अपडेट करें
Record attendance|हाज़िरी भरें
Save attendance|हाज़िरी सहेजें
Refresh ledger|खाता अपडेट करें
Employee|कर्मचारी
Status|स्थिति
Note|नोट
Salary, advance and loan ledger|वेतन, अग्रिम और ऋण
Salary payment|वेतन भुगतान
Advance|अग्रिम
Advance repayment|अग्रिम वापसी
Loan disbursement|ऋण देना
Loan repayment|ऋण वापसी
Save transaction|लेनदेन सहेजें
Amount|राशि
Back to inventory|स्टॉक पर लौटें
Receive stock|स्टॉक जोड़ें
+  New item|+  नया सामान
Supplier invoice|खरीद बिल
Scan invoice photo|खरीद बिल की फोटो पढ़ें
+ Row|+ पंक्ति
Supplier and invoice number|सप्लायर का नाम और बिल नंबर
Cost (₹)|खरीद (₹)
Save reviewed items|जाँचा हुआ सामान सहेजें
Scan one label from the delivery|आए हुए सामान का एक लेबल स्कैन करें
Find item|खोजें
No barcode? Select the item in Inventory and choose Receive selected.|बारकोड नहीं है? सूची में सामान चुनकर स्टॉक जोड़ें।
How many pieces arrived?|कितने पीस आए?
Add to stock|स्टॉक में जोड़ें
Item name|सामान का नाम
Category (optional)|श्रेणी (वैकल्पिक)
Repeat last item|पिछला सामान दोहराएं
Use photo|फोटो से भरें
Cost price (₹) *|खरीद मूल्य (₹) *
Selling price (₹) *|बिक्री मूल्य (₹) *
+  Add stock|+  स्टॉक जोड़ें
Edit item|बदलें
More…|और…
Stock tools|स्टॉक के विकल्प
Add by barcode|बारकोड से जोड़ें
Stock correction|स्टॉक सुधार
Inventory filters|स्टॉक फ़िल्टर
Show inventory|स्टॉक दिखाएँ
Printer settings|प्रिंटर सेटिंग
No size or colour? Leave blank for NA. Default quantity is 1.|साइज़ या रंग खाली होने पर NA और मात्रा 1 मानी जाएगी।
Selling price (₹)|बिक्री मूल्य (₹)
Description (optional)|विवरण (वैकल्पिक)
Pieces by colour and size|रंग और साइज़ के अनुसार पीस
28 to 42|28 से 42
75 to 110|75 से 110
Free size|फ्री साइज़
Add a row for each colour. Leave missing sizes blank.|हर रंग की अलग पंक्ति बनाएं। जो साइज़ नहीं हैं उन्हें खाली छोड़ें।
+ Colour|+ रंग
Save item|सामान सहेजें
More options: different prices, colours and templates|अन्य विकल्प: अलग दाम, रंग और टेम्पलेट
Product name|सामान का नाम
Description|विवरण
Cost|खरीद
Selling price|बिक्री मूल्य
Add variant|साइज़ जोड़ें
Create product|सामान बनाएं
Save description template|विवरण सहेजें
Find templates|टेम्पलेट खोजें
Template|टेम्पलेट
Search|खोजें
Receive selected|चुने हुए में जोड़ें
Archive selected|चुना सामान छिपाएं
Include archived|छिपा सामान दिखाएं
Labels|लेबल
Barcode|बारकोड
Price|दाम
Print selected|चुने लेबल छापें
Barcode labels|बारकोड लेबल
Set copies per row|प्रति पंक्ति संख्या चुनें
Print admin cost code|खरीद कोड छापें
Preview labels|लेबल देखें
Other print options|प्रिंट के अन्य विकल्प
Detect printers|प्रिंटर खोजें
Scanner check|स्कैनर जाँचें
Check barcode|बारकोड जाँचें
Stock corrections and cost changes|स्टॉक और खरीद मूल्य सुधारें
Reason|कारण
New unit cost (optional)|नया खरीद मूल्य
Apply stock adjustment|सुधार सहेजें";

        private void PrepareLanguage()
        {
            var map = new Dictionary<string,string>();
            foreach (string line in Translations.Split('\n'))
            {
                var parts = line.Trim().Split('|');
                map[parts[0]] = parts[1];
            }
            RegisterCaptions(Workspace, map);
        }

        private void RegisterCaptions(DependencyObject node, Dictionary<string,string> map)
        {
            var table = node as DataGrid;
            if (table != null)
            {
                foreach (var column in table.Columns)
                {
                    string title = column.Header as string, translation;
                    if (title != null && map.TryGetValue(title, out translation))
                        _captions.Add(delegate { column.Header = L(title, translation); });
                }
                return;
            }
            var property = node is TextBlock ? TextBlock.TextProperty :
                node is Expander ? HeaderedContentControl.HeaderProperty :
                node is Button || node is CheckBox || node is ListBoxItem ? ContentControl.ContentProperty : null;
            if (property != null && node != BillHeading && node != HistoryToggle && node != StockHeading && node != PieceCount && node != AccountHeader)
            {
                string en = node.ReadLocalValue(property) as string, hi;
                if (en != null && map.TryGetValue(en, out hi))
                    _captions.Add(delegate { node.SetValue(property, L(en,hi)); });
            }
            if (node is TextBox || node is PasswordBox || node is TextBlock) return;
            foreach (object child in LogicalTreeHelper.GetChildren(node))
                if (child is DependencyObject) RegisterCaptions((DependencyObject)child, map);
        }

        private void Language_Click(object sender, RoutedEventArgs e)
        {
            _hindi = !_hindi;
            foreach (var caption in _captions) caption();
            LanguageButton.Content = L("हिन्दी", "English");
            bool history = HistoryView.Visibility == Visibility.Visible;
            BillHeading.Text = history ? L("Recent bills", "पिछले बिल") : L("New bill", "नया बिल");
            HistoryToggle.Content = history ? L("Back to bill", "बिल पर लौटें") : L("Recent bills", "पिछले बिल");
            StockHeading.Text = StockTools.Visibility==Visibility.Visible ? L("More","और") : CorrectionPane.Visibility==Visibility.Visible ? L("Stock correction","स्टॉक सुधार") : NewPane.Visibility == Visibility.Visible ? L("Add stock","स्टॉक जोड़ें") :
                ReceivePane.Visibility == Visibility.Visible ? L("Receive stock","स्टॉक जोड़ें") :
                InvoicePane.Visibility == Visibility.Visible ? L("Supplier invoice","खरीद बिल") : L("Inventory","स्टॉक");
            StockColumns(_stockHistory);
            if(AnalyticsPanel.Visibility==Visibility.Visible) RefreshAnalytics();
            RecalculateCartTotal();
            UpdateSizeCount(null, null);
            LabelSelectionChanged(null, null);
        }
    }
}
