#if GARMENT_MANAGER_TEST
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Diagnostics;
using System.Linq;
using GarmentManager.Billing;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using GarmentManager.Data;
using GarmentManager.Inventory;
using GarmentManager.Sync;
using System.Threading;
using System.Windows.Threading;

namespace GarmentManager
{
    public partial class MainWindow
    {
        private static void VerifyScan(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            var writer = args.Length == 1;
            var run = writer ? Guid.ParseExact(args[0], "N") : Guid.NewGuid();
            var root = Path.Combine(Path.GetTempPath(), "GM-Scanner-" + run.ToString("N"));
            Environment.SetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR", root);
            try
            {
                VerifyScan(Path.GetDirectoryName(DatabaseInitializer.DefaultDatabasePath) == root, "Test isolation failed");
                if (!writer)
                {
                    var start = new ProcessStartInfo(typeof(MainWindow).Assembly.Location, run.ToString("N"))
                    {
                        UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
                    };
                    using (var child = Process.Start(start))
                    {
                        var error = child.StandardError.ReadToEnd();
                        child.WaitForExit();
                        VerifyScan(child.ExitCode == 42, "Writer did not reach the interruption point. " + error);
                    }
                }
                var initialization = Stopwatch.StartNew();
                var app = new App();
                app.InitializeComponent();
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(app.Dispatcher));
                var window = new MainWindow();
                initialization.Stop();
                window._cloudSyncTimer.Stop();
                var measurements = Path.Combine(root, "performance.txt");
                if (writer)
                    File.WriteAllText(measurements, "WPF and new SQLite database initialization (ms): " +
                        initialization.ElapsedMilliseconds + Environment.NewLine);
                else
                {
                    Console.Write(File.ReadAllText(measurements));
                    Console.WriteLine("WPF and existing SQLite database initialization (ms): " + initialization.ElapsedMilliseconds);
                }
                var snapshot = Path.Combine(root, "committed.txt");
                if (writer)
                {
                    using (var source = new HwndSource(new HwndSourceParameters("ScannerInput") { WindowStyle = 0 }))
                        window.TestScannerInput(source);
                    window.CheckCommittedSale(snapshot, true);
                    window.MeasureLookups(measurements);
                    // Simulate process loss during the next stock write, before COMMIT.
                    var connection = DatabaseInitializer.CreateConnection(DatabaseInitializer.DefaultDatabasePath);
                    connection.Open();
                    var command = connection.CreateCommand();
                    command.Transaction = connection.BeginTransaction();
                    command.CommandText = "UPDATE product_variants SET on_hand = 0 WHERE on_hand = 79";
                    VerifyScan(command.ExecuteNonQuery() == 2, "Expected two uncommitted stock changes");
                    Environment.Exit(42);
                }
                VerifyScan(window._currentSession == null, "Restart silently resumed cashier session");
                window.CompleteLogin(window._authentication.LoginWithPassword("admin", "Admin!Password123"));
                window.WaitForToday();
                var today = window._analytics.GetReport(window._currentSession.Token, DateTime.Today, DateTime.Today);
                VerifyScan(window.TodayBills.Text == today.SaleCount.ToString() &&
                    window.TodaySales.Text == "₹" + today.NetSales.ToString("N2", CultureInfo.GetCultureInfo("en-IN")), "Saved sale differs from dashboard");
                window.CaptureLayout("overview", 1024, 660);
                window.ShowReturns_Click(window,new RoutedEventArgs());
                VerifyScan(window.DayBills.Items.Count==today.SaleCount && window.DayBills.Items.Count>0,"Daily sales list "+window.ReturnStatus.Text);
                window.DayBills.SelectedIndex=0;
                VerifyScan(window.ReturnableLinesGrid.Items.Count>0,"Return selection "+window.ReturnStatus.Text);
                window.CaptureLayout("day-returns",1024,720);
                window.SaleDay.SelectedDate=DateTime.Today.AddDays(-2);
                VerifyScan(window.DayBills.Items.Count==0 && window.ReturnableLinesGrid.Items.Count==0,"Stale sale lines");
                window.ShowEmployees_Click(window,new RoutedEventArgs());
                window.CaptureLayout("team",1024,720);
                window.TeamMode_Click(window.TeamLedger,new RoutedEventArgs());
                VerifyScan(window.TeamLedgerPane.Visibility==Visibility.Visible && window.TeamAttendancePane.Visibility==Visibility.Collapsed,"Team tabs");
                VerifyScan(DirectIntent("which garments are nearly sold out?")=="low" && DirectIntent("top sellers")=="top" && DirectIntent("आज बिक्री")=="sales","Command routing");
                VerifyScan(window.ShopAnswer("sales",window._currentSession.Token).Contains(ReportMoney(today.NetSales)),"Assistant reported wrong total");
                Console.WriteLine("PASS: daily sales return selection, date change, employee tabs and assistant totals");
                window.ShowAnalytics_Click(window,new RoutedEventArgs());
                VerifyScan(window.MetricSales.Text==ReportMoney(today.NetSales) && window.MetricBills.Text==today.SaleCount.ToString(),"Reporting totals");
                window.CaptureLayout("reports",1024,660);
                window.ReportRange_Click(window.WeekRange,new RoutedEventArgs());
                VerifyScan(window.ReportFromDate.SelectedDate==DateTime.Today.AddDays(-6),"Week start");
                window.ReportTab_Click(window.ReportTab2,new RoutedEventArgs());
                VerifyScan(window.DailyBars.Children.Count>0 && window.ProductBars.Children.Count>0,"Report charts");
                window.ReportTab_Click(window.ReportTab3,new RoutedEventArgs());
                window.CaptureLayout("report-stock",800,600);
                window.Language_Click(window,new RoutedEventArgs());
                window.CaptureLayout("report-hindi",1024,660);
                window.Language_Click(window,new RoutedEventArgs());
                window.ReportExpense_Click(window,new RoutedEventArgs());
                window.CaptureLayout("report-expenses",1024,660);
                window.CloseExpense_Click(window,new RoutedEventArgs());
                window.ReportFromDate.SelectedDate=null;
                window.RefreshAnalytics();
                VerifyScan(window.ReportBody.Visibility==Visibility.Collapsed,"Stale results");
                window.ReportRange_Click(window.DayRange,new RoutedEventArgs());
                VerifyScan(window.ReportTables.Visibility==Visibility.Visible,"Restore results");
                Console.WriteLine("PASS: reports, presets, expenses, invalid dates and recovery");
                window.Logout_Click(window, new RoutedEventArgs());
                VerifyScan(window.AdminToday.Visibility == Visibility.Collapsed && window.TodaySales.Text == "", "Dashboard visible on logout");
                Console.WriteLine("PASS: admin overview agrees with saved reports and is hidden on logout");
                window._currentSession = window._authentication.LoginWithPassword("cashier1", "Cashier!Password123");
                window.CheckCommittedSale(snapshot, false);
                window.CheckReturnAfterRestart();
                window.CheckBackgroundSync();
                window.CheckQuickStock();
                window.Close();
                Console.WriteLine("PASS: WPF barcode entry, repeated and unknown scans, manual entry, totals and UPI checkout");
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
            finally
            {
                System.Data.SQLite.SQLiteConnection.ClearAllPools();
                if (!writer && Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private sealed class DelayedCloud : ICloudSyncTransport, ICloudCommandTransport
        {
            internal readonly ManualResetEvent Started = new ManualResetEvent(false);
            internal readonly ManualResetEvent Resume = new ManualResetEvent(false);
            internal int Polls;
            internal int Uploads;
            public IList<string> Send(Uri endpoint, string bearerToken, IList<CloudSyncEnvelope> events)
            {
                Interlocked.Increment(ref Uploads);
                Started.Set();
                if (!Resume.WaitOne(15000)) throw new TimeoutException("UI did not release the test upload");
                return events.Select(e => e.EventId).ToList();
            }
            public IList<MobileStockCommand> GetMobileStockCommands(Uri server, string bearerToken, int limit)
            {
                Interlocked.Increment(ref Polls);
                return new List<MobileStockCommand>();
            }
            public void AcknowledgeMobileStockCommand(Uri server, string bearerToken, string eventId, string result, string reason)
            {
                throw new InvalidOperationException("Unexpected command");
            }
        }

        private void DrainSync()
        {
            var deadline = Stopwatch.StartNew();
            while (_cloudSyncInProgress && deadline.ElapsedMilliseconds < 20000)
            {
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
                Thread.Sleep(5);
            }
            VerifyScan(!_cloudSyncInProgress, "Background sync did not finish");
        }

        private void CheckBackgroundSync()
        {
            var transport = new DelayedCloud();
            _cloudSyncClient = new CloudSyncClient(_outbox, transport);
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher));
            var protectedToken = System.Security.Cryptography.ProtectedData.Protect(
                System.Text.Encoding.UTF8.GetBytes("sample"), System.Text.Encoding.UTF8.GetBytes("GarmentManager.CloudToken.v1"),
                System.Security.Cryptography.DataProtectionScope.CurrentUser);
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var cmd = connection.CreateCommand())
                {
                    cmd.CommandText = "INSERT OR REPLACE INTO app_settings(setting_key,setting_value) VALUES " +
                        "('cloud_store_id','4433daed-e687-48d5-909b-53187e498c5e'),('cloud_server','https://cloud.example.test'),('cloud_token_dpapi',@value),('cloud_token_expires_utc',@expiry)";
                    cmd.Parameters.AddWithValue("@value", Convert.ToBase64String(protectedToken));
                    cmd.Parameters.AddWithValue("@expiry", DateTime.UtcNow.AddHours(1).ToString("o", CultureInfo.InvariantCulture));
                    cmd.ExecuteNonQuery();
                }
            }
            VerifyScan(_cloudAccount.GetSession() != null, "Disposable cloud session unavailable");
            _authentication.Logout(_currentSession.Token);
            _currentSession = _authentication.LoginWithPassword("cashier1", "Cashier!Password123");
            var code = _billing.FindByBillNumber(_currentSession.Token, _billing.GetRecentSales(_currentSession.Token, 1, 10).Single().BillNumber).Lines[0].Barcode;
            CloudSyncTimer_Tick(this, EventArgs.Empty);
            try
            {
                var deadline = Stopwatch.StartNew();
                while (_cloudSyncInProgress && !transport.Started.WaitOne(5) && deadline.ElapsedMilliseconds < 10000)
                    Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
                VerifyScan(transport.Started.WaitOne(0) && _cloudSyncInProgress, "Queued cashier events were not uploaded by timer");
                CloudSyncTimer_Tick(this, EventArgs.Empty);
                BillingBarcode.Text = code;
                AddBillingBarcode_Click(this, new RoutedEventArgs());
                CompleteSale_Click(this, new RoutedEventArgs());
                VerifyScan(_billing.GetSalesCount(_currentSession.Token) == 2 && transport.Uploads == 1 && _cloudSyncInProgress,
                    "Checkout stalled or sync overlapped");
            }
            finally { transport.Resume.Set(); }
            DrainSync();
            VerifyScan(transport.Polls == 0 && _outbox.GetPendingEvents(100).Count(e => e.EntityType == "sale") == 1,
                "Cashier polled admin commands or new sale prematurely acknowledged");
            CloudSyncTimer_Tick(this, EventArgs.Empty);
            DrainSync();
            VerifyScan(_outbox.GetPendingCount() == 0 && transport.Polls == 0, "Second upload failed");
            _authentication.Logout(_currentSession.Token);
            _currentSession = _authentication.LoginWithPassword("admin", "Admin!Password123");
            CloudSyncTimer_Tick(this, EventArgs.Empty);
            DrainSync();
            VerifyScan(transport.Polls == 1 && transport.Uploads == 2, "Idle administrator did not poll mobile commands");
            _cloudAccount.ClearSession();
            bool rejected = false;
            try
            {
                _cloudAccount.Login("https://cloud.example.test", Guid.NewGuid().ToString(), "admin", "DisposableOnly!");
            }
            catch (InvalidOperationException ex) { rejected = ex.Message.Contains("different cloud store"); }
            VerifyScan(rejected && _cloudAccount.GetSettings().StoreId == "4433daed-e687-48d5-909b-53187e498c5e"
                && _cloudAccount.GetSession() == null, "Cloud sign-out allowed store reassignment");
            Console.WriteLine("PASS: cloud store isolation after sign-out");
            Console.WriteLine("PASS: checkout during delayed sync, isolated acknowledgements and idle administrator polling");
        }

        private void MeasureLookups(string measurements)
        {
            var token = _currentSession.Token;
            var bill = _billing.GetRecentSales(token, 1, 10).Single();
            var lines = _billing.FindByBillNumber(token, bill.BillNumber).Lines;
            var samples = new double[40];
            for (int i = 0; i < samples.Length; i++)
            {
                var code = lines[i % lines.Count].Barcode;
                var timer = Stopwatch.StartNew();
                var item = _products.FindByBarcode(token, code);
                timer.Stop();
                VerifyScan(item != null && item.Barcode == code, "Lookup measurement failed");
                samples[i] = timer.Elapsed.TotalMilliseconds;
            }
            Array.Sort(samples);
            using (var process = Process.GetCurrentProcess())
            using (var writer = File.AppendText(measurements))
            {
                writer.WriteLine("Isolated " + (IntPtr.Size * 8) + "-bit test process. No window display or physical scanner timing.");
                writer.WriteLine("Peak working set through checkout and lookup tests (MiB): " +
                    (process.PeakWorkingSet64 / 1048576.0).ToString("F1", CultureInfo.InvariantCulture));
                writer.WriteLine(String.Format(CultureInfo.InvariantCulture,
                    "40 warm authenticated SQLite barcode lookups, two variants (ms): median {0:F2}, p95 {1:F2}, max {2:F2}",
                    (samples[19] + samples[20]) / 2, samples[37], samples[39]));
            }
        }

        private void CheckCommittedSale(string snapshot, bool beforeExit)
        {
            var token = _currentSession.Token;
            VerifyScan(_billing.GetSalesCount(token) == 1, "Unexpected sale count");
            var bill = _billing.FindByBillNumber(token, _billing.GetRecentSales(token, 1, 10).Single().BillNumber);
            VerifyScan(bill.Total == 6205.50m && bill.PaymentMethod == PaymentMethod.Upi && bill.Lines.Count == 2,
                "Saved bill or payment changed");
            foreach (var line in bill.Lines)
                VerifyScan(line.Quantity == 21 && _products.FindByBarcode(token, line.Barcode).Quantity == 79,
                    "Stock or sale quantities changed");
            var queue = _outbox.GetPendingEvents(100);
            VerifyScan(queue.Count == _outbox.GetPendingCount() && queue.Count(e => e.EntityType == "sale") == 1,
                "Expected a single queued sale");
            var records = new List<string> { bill.BillNumber, bill.RequestId };
            records.AddRange(queue.OrderBy(e => e.EventId).Select(e => e.EventId + "|" + e.EntityType + "|" + e.Attempts + "|" + e.PayloadJson));
            var current = String.Join("\n", records);
            if (beforeExit) File.WriteAllText(snapshot, current);
            else
            {
                VerifyScan(File.ReadAllText(snapshot) == current, "Bill identity or queued data changed across restart");
                Console.WriteLine("PASS: committed bill, stock and exact offline events survived process exit with an open transaction");
            }
        }

        private void CheckReturnAfterRestart()
        {
            var token = _currentSession.Token;
            var bill = _billing.GetRecentSales(token, 1, 10).Single();
            ReturnBillNumber.Text = bill.BillNumber;
            FindReturnBill_Click(this, new RoutedEventArgs());
            var rows = ReturnableLinesGrid.Items.Cast<ReturnableLine>().ToList();
            var small = rows.Single(row => row.Size == "S");
            var large = rows.Single(row => row.Size == "L");
            small.QuantityToReturn = "2";
            large.QuantityToReturn = "1";
            large.ConditionLabel = "Damaged";
            ReturnSettlementMethod.SelectedIndex = 1;
            ReturnReason.Text = "Fit and damage";
            ProcessReturn_Click(this, new RoutedEventArgs());
            VerifyScan(ReturnStatus.Text.Contains(bill.BillNumber) && ReturnStatus.Text.Contains("Refund " + 391m.ToString("0.00", CultureInfo.CurrentCulture)),
                "Missing return confirmation: " + ReturnStatus.Text);
            VerifyScan(_products.FindByBarcode(token, small.Barcode).Quantity == 81 &&
                _products.FindByBarcode(token, large.Barcode).Quantity == 79, "Only resalable units should return to stock");
            var refreshed = ReturnableLinesGrid.Items.Cast<ReturnableLine>().ToList();
            VerifyScan(refreshed.Single(row => row.Size == "S").RemainingQuantity == 19 &&
                refreshed.Single(row => row.Size == "L").RemainingQuantity == 20, "Remaining quantities");
            ProcessReturn_Click(this, new RoutedEventArgs());
            VerifyScan(_outbox.GetPendingEvents(100).Count(e => e.EntityType == "return") == 1, "Duplicate return");
            var number = _returns.GetRecent(token, 20).Single().ReturnNumber;
            ReturnReversalNumber.Text = number;
            ReturnReversalReason.Text = "Incorrect return";
            ReverseReturn_Click(this, new RoutedEventArgs());
            VerifyScan(ReturnStatus.Text.Contains("Could not reverse") &&
                _products.FindByBarcode(token, small.Barcode).Quantity == 81, "Cashier reversed a return");
            _authentication.Logout(token);
            _currentSession = _authentication.LoginWithPassword("admin", "Admin!Password123");
            var report = _analytics.GetReport(_currentSession.Token, DateTime.Today.AddDays(-1), DateTime.Today);
            VerifyScan(report.ReturnCount == 1 && report.Refunds == 391m && report.UpiNet == 5814.50m &&
                report.NetSales == 5814.50m && report.GrossProfit == 2814.50m, "Return reconciliation");
            Console.WriteLine("PASS: post-restart mixed return, refund confirmation, stock and profit");
            ReverseReturn_Click(this, new RoutedEventArgs());
            VerifyScan(ReturnStatus.Text.Contains(number + " was reversed and recorded"), "Lost reversal confirmation: " + ReturnStatus.Text);
            VerifyScan(_products.FindByBarcode(_currentSession.Token, small.Barcode).Quantity == 79 &&
                _products.FindByBarcode(_currentSession.Token, large.Barcode).Quantity == 79, "Incorrect reversal stock");
            var restored = _analytics.GetReport(_currentSession.Token, DateTime.Today.AddDays(-1), DateTime.Today);
            VerifyScan(restored.NetSales == 6205.50m && restored.GrossProfit == 3055.50m &&
                _outbox.GetPendingEvents(100).Count(e => e.EntityType == "return_reversal") == 1, "Incorrect reversal totals or event");
            Console.WriteLine("PASS: cashier reversal refused, administrator confirmation retained, stock and profit restored");
            _authentication.Logout(_currentSession.Token);
            _currentSession = _authentication.LoginWithPassword("cashier1", "Cashier!Password123");
            CheckExchange(small.Barcode, large.Barcode, 2, 0m, 209m);
            CheckExchange(large.Barcode, small.Barcode, 1, 100m, 0m);
            VerifyScan(_products.FindByBarcode(_currentSession.Token, small.Barcode).Quantity == 80 &&
                _products.FindByBarcode(_currentSession.Token, large.Barcode).Quantity == 78, "Incorrect exchange stock");
            Console.WriteLine("PASS: exchange repeated barcode, live quantity, collection, refund and stock");
            _authentication.Logout(_currentSession.Token);
            _currentSession = _authentication.LoginWithPassword("admin", "Admin!Password123");
            var finalReport = _analytics.GetReport(_currentSession.Token, DateTime.Today.AddDays(-1), DateTime.Today);
            VerifyScan(finalReport.GrossSales == 6205.50m && finalReport.NetSales == 6314.50m &&
                finalReport.UpiNet == 6314.50m && finalReport.Refunds == 100m && finalReport.ExchangeCount == 2 &&
                finalReport.GrossProfit == 3164.50m && finalReport.StockValue == 11850m, "Exchange report mismatch");
            var fixture = Environment.GetEnvironmentVariable("GM_EXCHANGE_FIXTURE");
            if (!String.IsNullOrWhiteSpace(fixture))
            {
                var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
                var events = _outbox.GetPendingEvents(100).Select(item => new {
                    event_id = Guid.Parse(item.EventId).ToString("D"), entity_type = item.EntityType,
                    payload = serializer.DeserializeObject(item.PayloadJson)
                }).ToArray();
                VerifyScan(events.Length == _outbox.GetPendingCount(), "Incomplete exchange fixture");
                using (var writer = new StreamWriter(new FileStream(fixture, FileMode.CreateNew, FileAccess.Write)))
                    writer.Write(serializer.Serialize(new { events }));
            }
        }

        private void CheckExchange(string original, string replacement, int units, decimal refund, decimal collected)
        {
            ReturnTypeChoice.SelectedIndex = 1;
            ReturnReason.Text = "Size change";
            ReturnableLinesGrid.Items.Cast<ReturnableLine>().Single(row => row.Barcode == original).QuantityToReturn =
                units.ToString(CultureInfo.CurrentCulture);
            Action scan = () => { ExchangeBarcode.Text = replacement; AddExchangeBarcode_Click(this, new RoutedEventArgs()); };
            scan();
            var rowModel = _exchangeRows.Single();
            var display = new System.Windows.Controls.TextBlock();
            display.SetBinding(System.Windows.Controls.TextBlock.TextProperty,
                new System.Windows.Data.Binding("Quantity") { Source = rowModel });
            VerifyScan(display.Text == "1", "Initial replacement quantity");
            if (units == 2)
            {
                scan();
                VerifyScan(display.Text == "2" && rowModel.Quantity == "2", "Repeated scan left visible quantity at " + display.Text);
                foreach (var invalid in new[] { "bad", "0", "-1", "1000000", "2147483647" })
                {
                    rowModel.Quantity = invalid;
                    scan();
                    VerifyScan(rowModel.Quantity == invalid, "Scanner silently changed invalid exchange quantity " + invalid);
                }
                rowModel.Quantity = "2";
            }
            ProcessReturn_Click(this, new RoutedEventArgs());
            VerifyScan(_exchangeRows.Count == 0 && ReturnStatus.Text.Contains("Refund " + refund.ToString("0.00", CultureInfo.CurrentCulture)) &&
                ReturnStatus.Text.Contains("collected " + collected.ToString("0.00", CultureInfo.CurrentCulture)), "Exchange totals: " + ReturnStatus.Text);
        }

        private void CheckQuickStock()
        {
            CompleteLogin(_currentSession);
            ShowProducts_Click(this, new RoutedEventArgs());
            NewMode_Click(this, new RoutedEventArgs());
            var tee=ParseStock("One black T-shirt, small size, cost price 200, selling price 500.");
            VerifyScan(tee.Name=="T-shirt" && tee.Counts["S"]==1 && tee.Colours[0]=="Black" && tee.Cost=="200" && tee.Sell=="500","T-shirt parsing");
            ApplyStockCommand(tee);
            VerifyScan(_singleSize.Text=="S" && QuickColour.Text=="Black" && QuickCost.Text=="200" && QuickSell.Text=="500","Assistant review");
            CaptureLayout("tee-review",1024,660);
            ResetQuickEntry();
            var blank=ParseStock("socks cost 40.50 selling price 99");
            VerifyScan(blank.Counts["NA"]==1 && blank.Colours[0]=="NA" && blank.Cost=="40.50","Optional fields");
            var spoken=ParseStock("formal pant armani black 36 size 2 quantity 34 size 2 qunatity black blue");
            VerifyScan(spoken.Colours.Count==2 && spoken.Counts["36"]==2 && spoken.Counts["34"]==2 && spoken.Name=="Formal Pant Armani","Multi-colour command");
            VerifyScan(ParseStock("एक फॉर्मल पैंट ३६ काला").Counts["36"]==1 && ParseStock("2 formal pant size 36 black.").Counts["36"]==2,"Speech numbers");
            VerifyScan(PaymentTarget(Words("make changes in the last bill, change mode of payment from cash to upi"))=="UPI" &&
                PaymentTarget(Words("पिछला बिल कैश से यूपीआई"))=="UPI" && PaymentTarget(Words("do not change last bill cash to upi"))==null,"Payment parsing");
            ApplyStockCommand(spoken);
            VerifyScan(ColourRows().Count()==2 && ColourRows().Sum(r=>r.Counts.Values.Sum(t=>int.Parse(t.Text)))==8,"Voice matrix");
            ResetQuickEntry();NewMode_Click(this,new RoutedEventArgs());
            QuickName.Text = "Classic cotton polo";
            QuickType.Text = "T-shirt";
            QuickColour.Text = "Navy";
            QuickCost.Text = "155";
            QuickSell.Text = "349";
            _sizeCounts["M"].Text = "5";
            _sizeCounts["L"].Text = "-2";
            QuickSave_Click(this, new RoutedEventArgs());
            VerifyScan(QuickError.Text.Contains("size L") && InventoryGrid.Items.Count == 2, "Invalid size partly saved");
            _sizeCounts["L"].Text = "8";
            _sizeCounts["XL"].Text = "3";
            QuickError.Text = "";
            CaptureLayout("new-item", 1024, 660);
            QuickSave_Click(this, new RoutedEventArgs());
            var rows = InventoryGrid.SelectedItems.Cast<InventoryItem>().ToList();
            VerifyScan(rows.Count == 3 && rows.Select(r => r.Barcode).Distinct().Count() == 3 &&
                rows.Sum(r => r.Quantity) == 16 && rows.All(r => r.SellingPrice == 349m && r.CostPrice == 155m), "Size creation: " + QuickError.Text);
            var item = rows.Single(r => r.Size == "L");
            NewMode_Click(this, new RoutedEventArgs());
            QuickName.Text = item.Name;
            QuickColour.Text = item.Colour;
            QuickSell.Text = "349";
            _sizeCounts["L"].Text = "8";
            QuickSave_Click(this, new RoutedEventArgs());
            VerifyScan(QuickError.Text.Contains("cost"), "Missing cost allowed");
            ReceiveMode_Click(this, new RoutedEventArgs());
            ReceiveCode.Text = item.Barcode;
            ReceiveFind_Click(this, new RoutedEventArgs());
            ReceivedQty.Text = "4";
            ReceiveCode.Text = "UNKNOWN";
            ReceiveSave_Click(this, new RoutedEventArgs());
            VerifyScan(_receiving == null && ReceivedQty.Text == "", "Stale receipt");
            ReceiveCode.Text = item.Barcode;
            ReceiveFind_Click(this, new RoutedEventArgs());
            ReceivedQty.Text = "-3";
            VerifyScan(!ReceiveSave.IsEnabled, "Negative receipt enabled");
            ReceivedQty.Text = "12";
            VerifyScan(ReceiveSummary.Text.Contains("8 + 12 = 20"), "Receipt preview");
            CaptureLayout("receive", 1024, 660);
            ReceiveSave_Click(this, new RoutedEventArgs());
            ReceiveSave_Click(this, new RoutedEventArgs());
            var saved = _products.FindByBarcode(_currentSession.Token, item.Barcode);
            VerifyScan(saved.Quantity == 20 && saved.CostPrice == 155m && saved.SellingPrice == 349m, "Repeated receipt or changed prices");
            VerifyScan(_products.FindByBarcode(_currentSession.Token, rows.Single(r => r.Size == "M").Barcode).Quantity == 5, "Other size changed");
            VerifyScan(saved.Received == 12, "Labels counted old stock");
            NewMode_Click(this, new RoutedEventArgs());
            ResetQuickEntry();
            SetSizes("28 30 32 34 36 38 40 42");
            QuickName.Text = "Formal Pant-Armani"; QuickType.Text = "Trousers";
            QuickCost.Text = "445"; QuickSell.Text = "999"; QuickColour.Text = "Black";
            _sizeCounts["32"].Text = "2"; _sizeCounts["34"].Text = "3";
            AddColour("Grey"); _otherRows[0].Counts["32"].Text = "1";
            CaptureLayout("colours", 1024, 660);
            Language_Click(this,new RoutedEventArgs());
            VerifyScan(QuickSave.Content.ToString() == "सामान सहेजें" && _sizeCounts["32"].Text == "2", "Hindi toggle");
            CaptureLayout("hindi", 1024, 660);
            Language_Click(this,new RoutedEventArgs());
            QuickSave_Click(this,new RoutedEventArgs());
            var batch = RequireSelectedLabelItems();
            VerifyScan(batch.Count == 6 && batch.Count(x=>x.Colour=="Grey")==1 && batch.Count(x=>x.Size=="34")==3, "Incorrect labels per size");
            InventoryGrid.UnselectAll();
            InventoryGrid.SelectedItems.Add(batch.First(x=>x.Colour=="Black" && x.Size=="32"));
            VerifyScan(RequireSelectedLabelItems().Count == 2, "Incorrect selected copies");
            VerifyScan(_products.AssistantItems(_currentSession.Token,"Formal Pant Armani").Count==3,"Assistant matching failed");
            Workspace.Measure(new Size(1024,660));
            Workspace.Arrange(new Rect(0,0,1024,660));
            Workspace.UpdateLayout();
            Action<int> clickTick=index=>{
                var cell=TickColumn.GetCellContent(InventoryGrid.Items[index]);
                VerifyScan(cell!=null,"Tick cell missing");
                var click=new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left){RoutedEvent=Mouse.PreviewMouseDownEvent};
                cell.RaiseEvent(click);
                VerifyScan(click.Handled,"Tick click not handled");
            };
            InventoryGrid.UnselectAll();
            clickTick(0);clickTick(1);
            VerifyScan(InventoryGrid.SelectedItems.Count==2,"Second click cleared first selection");
            clickTick(1);
            VerifyScan(InventoryGrid.SelectedItems.Count==1 && InventoryGrid.SelectedItem==InventoryGrid.Items[0],"Checkbox deselect");
            CaptureLayout("labels", 1024, 660);
            NewMode_Click(this,new RoutedEventArgs());
            RepeatLast_Click(this,new RoutedEventArgs());
            VerifyScan(QuickName.Text == "Formal Pant-Armani" && !HasPieces() && QuickSell.Text=="999" && _otherRows.Count==1,"Repeat last");
            QuickName.Text = "Formal Pant";
            VerifyScan(PreviousChoices.Children.Count==1, "Missing previous choices");
            FillPrevious(batch[0].ProductId);
            QuickName.Text = "Formal Pant-Regular";
            _sizeCounts["32"].Text = "2";
            QuickSave_Click(this,new RoutedEventArgs());
            VerifyScan(InventoryGrid.Items.Count == 1 && _products.FindByBarcode(_currentSession.Token,batch[0].Barcode).Name=="Formal Pant-Armani", "Edited suggestion changed original");
            var invoice = new List<InvoiceLine> {
                new InvoiceLine { name="Formal Pant-Armani", size="32", colour="Black", quantity="2", unit_cost="400" },
                new InvoiceLine { name="Formal Pant-Cotton", size="34", colour="Grey", quantity="3" }
            };
            var token = _currentSession.Token;
            var black = batch.First(x=>x.Colour=="Black" && x.Size=="32");
            try { _products.ImportInvoice(token,"Test 123",invoice); throw new Exception("Invalid invoice accepted"); }
            catch (ArgumentException) { }
            VerifyScan(_products.FindByBarcode(token,black.Barcode).Quantity==2,"Partial invoice saved");
            invoice[1].selling_price="799";invoice[1].unit_cost="300";
            var imported = _products.ImportInvoice(token,"Test 123",invoice);
            VerifyScan(imported.Count==2 && imported[0].Quantity==4 && imported[0].Received==2 && imported[0].CostPrice==400m, "Invoice merge failed");
            try { _products.ImportInvoice(token,"test 123",invoice); throw new Exception("Repeated invoice saved"); }
            catch (InvalidOperationException) { }
            NewMode_Click(this,new RoutedEventArgs());
            QuickName.Text="Formal Pant";
            VerifyScan(PreviousChoices.Children.Count==3,"Expected three suggestions");
            CaptureLayout("suggestions",1024,660);
            ShowBilling_Click(this,new RoutedEventArgs());
            for(int i=0;i<3;i++){BillingBarcode.Text = black.Barcode; AddBillingBarcode();}
            SaveSale(2500m);
            var last = _billing.GetRecentSales(token,1,10).First();
            VerifyScan(_cartRows.Count==0 && last.Total==2500m && _products.FindByBarcode(token,black.Barcode).Quantity==1,"Negotiated price failed: " + BillingStatus.Text);
            var sold = _billing.FindByBillNumber(token,last.BillNumber);
            VerifyScan(sold.Lines.Count==2 && sold.Lines.Sum(r=>r.Quantity)==3, "Split paise lost");
            string target=last.PaymentLabel=="Cash"?"UPI":"Cash";
            _billing.CorrectLastPayment(token,last,target);
            try { _billing.CorrectLastPayment(token,last,target); throw new Exception("Stale correction accepted"); }
            catch(InvalidOperationException) {}
            var corrected=_billing.GetRecentSales(token,1,1).First();
            VerifyScan(corrected.PaymentLabel==target && corrected.Total==last.Total && _products.FindByBarcode(token,black.Barcode).Quantity==1,"Correction failed");
            _billing.CorrectLastPayment(token,corrected,last.PaymentLabel);
            ResetQuickEntry();
            ApplyStockCommand(blank);
            VerifyScan(QuickCost.Text=="40.50" && QuickSell.Text=="99","Prices not prefilled");
            QuickSell.Clear();QuickSave_Click(this,new RoutedEventArgs());
            VerifyScan(QuickError.Text.Contains("selling"),"Missing selling accepted");
            QuickSell.Text="99";_sizeCounts["NA"].Clear();QuickSave_Click(this,new RoutedEventArgs());
            var socks=_products.AssistantItems(token,"Socks").Single();
            VerifyScan(socks.Quantity==1 && socks.Size=="NA" && socks.Colour=="NA" && socks.Received==1,"Default stock");
            _products.EditItem(token,socks,"Socks","M","Blue",50m,105m);
            var updated=_products.FindByBarcode(token,socks.Barcode);
            VerifyScan(updated.Quantity==1 && updated.Size=="M" && updated.Colour=="Blue" && updated.SellingPrice==105m,"Edit");
            var delivery=_products.ImportInvoice(token,"stock test",new List<InvoiceLine>{new InvoiceLine{name="Socks",size="M",colour="Blue",quantity="2",unit_cost="51",selling_price="110"}},new ProductDraft{Name="Socks",Category="Other"});
            VerifyScan(delivery[0].Received==2 && delivery[0].Quantity==3 && delivery[0].SellingPrice==110m,"Restock count");
            InventoryGrid.SelectAll();
            StockHistory_Click(this,new RoutedEventArgs());
            VerifyScan(_stockHistory && AddedColumn.Visibility==Visibility.Visible,"History not in inventory");
            var receipt=InventoryGrid.Items.Cast<InventoryItem>().First(x=>x.Barcode==socks.Barcode);
            VerifyScan(receipt.Received==2 && receipt.OriginalCost==51m,"Wrong history row");
            _products.EditItem(token,receipt,receipt.Name,receipt.Size,receipt.Colour,51,110,3);
            try { _products.EditItem(token,receipt,receipt.Name,receipt.Size,receipt.Colour,51,110,4);throw new Exception("Stale receipt accepted"); }
            catch(InvalidOperationException){}
            var additions=_products.Additions(token,"Socks",1,50).Items;
            VerifyScan(additions.Count==2 && additions[0].OriginalReceived==2 && additions[0].Received==3 && additions[0].Quantity==4,"History correction");
            var currentSocks=_products.FindByBarcode(token,socks.Barcode);
            VerifyScan(currentSocks.Received==3,"Wrong latest label count");
            var grey=batch.First(x=>x.Colour=="Grey");
            _products.DeleteVariant(token,grey);
            VerifyScan(_products.AssistantItems(token,"Formal Pant Armani").Count==2 && _products.FindByBarcode(token,black.Barcode).Quantity==1,"Sibling affected by delete");
            LoadInventoryPage();
            VerifyScan(InventoryGrid.Items.Cast<InventoryItem>().Any(x=>x.Barcode==grey.Barcode && x.IsArchived),"Deleted history missing");
            CaptureLayout("stock-history",1024,660);
            StockHistory_Click(this,new RoutedEventArgs());
            VerifyScan(!_stockHistory && InventoryGrid.SelectedItems.Count==1 && InventorySearchText.Text=="Socks","History toggle lost search");
            Console.WriteLine("PASS: routed checkbox clicks, history, stale receipt, exact label counts and variant deletion");
            Console.WriteLine("PASS: screenshot phrase, editable defaults, required prices, edit and receipt labels");
            Console.WriteLine("PASS: bilingual commands, stock preview, payment corrections and stale request rejection");
            var split=BillingService.PricedLines(new SaleDraft{FinalTotal=500m,Lines=new List<SaleLineDraft>{
                new SaleLineDraft{Barcode="N",FinalUnitPrice=200m,Quantity=1},
                new SaleLineDraft{Barcode="S",FinalUnitPrice=600m,Quantity=1}}});
            VerifyScan(split.Count==2 && split[0].FinalUnitPrice==125m && split[1].FinalUnitPrice==375m,"Exact split");
            VerifyScan(_analytics.VendorNames(token)!=null,"Vendor query");
            VerifyScan(_products.Search(token,"",1,20,false,3).Items.All(x=>x.Quantity==0),"Sold out filter");
            Console.WriteLine("PASS: exact 125/375 split, vendors and stock filters");
            Console.WriteLine("PASS: colour matrix, selected labels, language, editable suggestions, invoice rollback and negotiated total");
            Console.WriteLine("PASS: quick multi-size entry, duplicate protection, isolated restock, retained cost and price");
        }

        private void CheckCounterLayout(int width, int height)
        {
            Workspace.Measure(new Size(width, height));
            Workspace.Arrange(new Rect(0, 0, width, height));
            Workspace.UpdateLayout();
            var edge = CheckoutButton.TranslatePoint(new Point(CheckoutButton.ActualWidth, CheckoutButton.ActualHeight), BillingPanel);
            VerifyScan(CheckoutButton.ActualWidth > 0 && edge.X <= BillingPanel.ActualWidth + 1 && edge.Y <= BillingPanel.ActualHeight + 1 && PieceCount.Text == "42 items",
                "Complete sale clipped at " + width);
            CaptureLayout("counter", width, height);
        }

        private void CaptureLayout(string name, int width, int height)
        {
            var directory = Environment.GetEnvironmentVariable("GM_UI_PREVIEW");
            if (String.IsNullOrEmpty(directory)) return;
            Workspace.Measure(new Size(width, height));
            Workspace.Arrange(new Rect(0, 0, width, height));
            Workspace.UpdateLayout();
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96,
                System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(Workspace);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(directory, name + "-" + width + ".png"))) png.Save(file);
        }

        private void WaitForToday()
        {
            var wait = Stopwatch.StartNew();
            while (TodayBills.Text == "…" && wait.Elapsed.TotalSeconds < 12)
            {
                Dispatcher.Invoke(DispatcherPriority.Background, new Action(() => { }));
                Thread.Sleep(10);
            }
        }

        private void TestScannerInput(PresentationSource source)
        {
            _users.CreateInitialAdmin("admin", "Test Administrator", "Admin!Password123");
            _currentSession = _authentication.LoginWithPassword("admin", "Admin!Password123");
            var variants = _products.CreateProduct(_currentSession.Token,
                new ProductDraft { Name = "Scanner tee", Category = "Tops", Description = "" },
                new List<VariantDraft> {
                    new VariantDraft { Size = "S", Colour = "Blue", InitialQuantity = 100, SellingPrice = 100m, CostPrice = 75m },
                    new VariantDraft { Size = "L", Colour = "Blue", InitialQuantity = 100, SellingPrice = 200m, CostPrice = 75m }
                });
            CompleteLogin(_currentSession);
            WaitForToday();
            VerifyScan(TodayBills.Text == "0" && TodaySales.Text == "₹0.00", "Admin summary failed");
            CaptureLayout("home", 1024, 660);
            ShowProducts_Click(this, new RoutedEventArgs());
            CaptureLayout("inventory", 1024, 660);
            VerifyScan(InventoryGrid.Items.Count == 2 && !ProductEditor.IsExpanded, "Stock catalogue hidden");
            var small = variants[0].Barcode;
            var large = variants[1].Barcode;
            ScannerTestBarcode.Text = small;
            CheckScannerBarcode_Click(this, new RoutedEventArgs());
            ScannerTestBarcode.Text = small;
            CheckScannerBarcode();
            VerifyScan(ScannerTestStatus.Text.Contains("Scan count: 2") && ScannerTestBarcode.Text == "", "Repeated lookup");
            _users.CreateCashier(_currentSession.Token,"Cashier","Cashier","C","");
            _users.CreateCashier(_currentSession.Token, "cashier1", "Test Cashier", "Cashier!Password123", "7391");
            _authentication.Logout(_currentSession.Token);
            _currentSession = null;
            RefreshAccounts();
            LoginUsername.SelectedItem="Cashier";
            LoginPassword.Password="C";
            LoginPassword_Click(this,new RoutedEventArgs());
            VerifyScan(_currentSession!=null && _currentSession.Role==GarmentManager.Security.UserRole.Cashier,"Short cashier password");
            Logout_Click(this,new RoutedEventArgs());
            LoginPassword.Password="C";
            LoginUsername.SelectedItem="cashier1";
            VerifyScan(LoginPassword.Password.Length==0,"Clear password on account switch");
            Console.WriteLine("PASS: cashier C and dropdown account switch");
            LoginPin.Password = "7391";
            var loginKey = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter)
                { RoutedEvent = Keyboard.KeyDownEvent };
            LoginPin.RaiseEvent(loginKey);
            VerifyScan(AdminToday.Visibility == Visibility.Collapsed && loginKey.Handled && _currentSession != null && LoginPin.Password.Length == 0, "PIN sign-in failed");
            var shortcut = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.F2)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            WindowShortcut(this, shortcut);
            VerifyScan(shortcut.Handled && BillingPanel.Visibility == Visibility.Visible &&
                ProductsNav.Visibility == Visibility.Collapsed, "Cashier shortcut or permissions failed");
            Action<string> enter = code => {
                BillingBarcode.Text = code;
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, Environment.TickCount, Key.Enter)
                    { RoutedEvent = Keyboard.KeyDownEvent };
                BillingBarcode.RaiseEvent(key);
                VerifyScan(key.Handled, "Enter event not consumed");
            };
            enter("UNKNOWN1");
            VerifyScan(_cartRows.Count == 0 && BillingStatus.Text.Contains("No active product"), "Unknown scan");
            enter(small);
            VerifyScan(_cartRows.Count == 1 && BillingBarcode.Text == "", "First valid scan");
            _cartRows[0].Quantity = "-1";
            enter(small);
            VerifyScan(_cartRows[0].Quantity == "-1" && BillingStatus.Text.Contains("invalid"), "Invalid cart quantity overwritten");
            _cartRows[0].Quantity = "1";
            _cartRows[0].FinalUnitPrice = 95.50m.ToString(CultureInfo.CurrentCulture);
            for (var i = 0; i < 40; ++i) enter(i % 2 == 0 ? large : small);
            BillingBarcode.Text = "  " + large.ToLowerInvariant() + " ";
            AddBillingBarcode_Click(this, new RoutedEventArgs());
            ToggleHistory_Click(this, new RoutedEventArgs());
            VerifyScan(HistoryView.Visibility == Visibility.Visible && ActiveBill.Visibility == Visibility.Collapsed, "History switch failed");
            ToggleHistory_Click(this, new RoutedEventArgs());
            VerifyScan(ActiveBill.Visibility == Visibility.Visible && BillingPaymentMethod.SelectedIndex == 0, "Bill state lost");
            CheckCounterLayout(780, 450);
            CheckCounterLayout(1024, 660);
            VerifyScan(_cartRows.Count == 2 && _cartRows[0].Quantity == "21" && _cartRows[1].Quantity == "21", "Continuous or manual scan");
            VerifyScan(BillingTotal.Text == (21 * 295.50m).ToString("0.00", CultureInfo.CurrentCulture), "Price override or total changed");
            VerifyScan(_products.FindByBarcode(_currentSession.Token, small).Quantity == 100, "Scanning changed stock before checkout");
            BillingPaymentMethod.SelectedIndex = 1;
            _cartRows[1].Quantity = "101";
            CompleteSale_Click(this, new RoutedEventArgs());
            VerifyScan(_cartRows.Count == 2 && BillingStatus.Text.Contains("not confirmed") &&
                _products.FindByBarcode(_currentSession.Token, small).Quantity == 100 &&
                _products.FindByBarcode(_currentSession.Token, large).Quantity == 100, "Overstock sale was not atomic");
            _cartRows[1].Quantity = "21";
            CompleteSale_Click(this, new RoutedEventArgs());
            VerifyScan(_cartRows.Count == 0 && CompletedBillStatus.Text.Contains("UPI") &&
                CompletedBillStatus.Text.Contains(6205.50m.ToString("0.00", CultureInfo.CurrentCulture)),
                "Incorrect UPI checkout: " + BillingStatus.Text + " " + CompletedBillStatus.Text);
            var pending = _outbox.GetPendingCount();
            CompleteSale_Click(this, new RoutedEventArgs());
            VerifyScan(_outbox.GetPendingCount() == pending && _products.FindByBarcode(_currentSession.Token, small).Quantity == 79 &&
                _products.FindByBarcode(_currentSession.Token, large).Quantity == 79, "Repeated checkout changed stock or sync queue");
        }
    }
}
#endif
