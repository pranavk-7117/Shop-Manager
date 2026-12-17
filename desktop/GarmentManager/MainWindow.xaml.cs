using System;
using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Threading.Tasks;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using GarmentManager.Data;
using GarmentManager.Billing;
using GarmentManager.Inventory;
using GarmentManager.Printing;
using GarmentManager.Security;
using GarmentManager.Analytics;
using GarmentManager.Employees;
using GarmentManager.Sync;

namespace GarmentManager
{
    public partial class MainWindow : Window
    {
        private string _databasePath;
        private UserService _users;
        private AuthenticationService _authentication;
        private AuthSession _currentSession;
        private ProductService _products;
        private BillingService _billing;
        private OutboxService _outbox;
        private CloudAccountService _cloudAccount;
        private CloudSyncClient _cloudSyncClient;
        private DispatcherTimer _cloudSyncTimer;
        private bool _cloudSyncInProgress;
        private ReturnService _returns;
        private AnalyticsService _analytics;
        private EmployeeService _employeeService;
        private DatabaseBackupService _databaseBackupService;
        private string _employeePendingRequestId;
        private ObservableCollection<SaleCartRow> _cartRows;
        private ObservableCollection<ExchangeCartRow> _exchangeRows;
        private string _saleRequestId;
        private int _salesHistoryPage = 1;
        private long _salesHistoryTotal;
        private const int SalesHistoryPageSize = 20;
        private ObservableCollection<VariantRow> _variantRows;
        private int _inventoryPage = 1;
        private long _inventoryTotal;
        private bool _lowStockView;
        private string _lastScannerTestBarcode;
        private int _sameBarcodeScanCount;
        private const int InventoryPageSize = 50;

        public MainWindow()
        {
            InitializeComponent();
            PrepareLanguage();
            try
            {
                DatabaseInitializer.Initialize();
                _databasePath = DatabaseInitializer.DefaultDatabasePath;
                _users = new UserService(_databasePath);
                _authentication = new AuthenticationService(_databasePath);
                _products = new ProductService(_databasePath);
                _billing = new BillingService(_databasePath);
                _outbox = new OutboxService(_databasePath);
                _cloudAccount = new CloudAccountService(_databasePath);
                _cloudSyncClient = new CloudSyncClient(_outbox, new HttpCloudSyncTransport());
                _cloudSyncTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
                _cloudSyncTimer.Tick += CloudSyncTimer_Tick;
                _cloudSyncTimer.Start();
                _returns = new ReturnService(_databasePath);
                _analytics = new AnalyticsService(_databasePath);
                _employeeService = new EmployeeService(_databasePath);
                _databaseBackupService = new DatabaseBackupService();
                _variantRows = new ObservableCollection<VariantRow>();
                _variantRows.Add(new VariantRow());
                ProductVariantsGrid.ItemsSource = _variantRows;
                _cartRows = new ObservableCollection<SaleCartRow>();
                _cartRows.CollectionChanged += BillingCart_CollectionChanged;
                BillingCartGrid.ItemsSource = _cartRows;
                _exchangeRows = new ObservableCollection<ExchangeCartRow>();
                ExchangeLinesGrid.ItemsSource = _exchangeRows;
                ReportFromDate.SelectedDate = DateTime.Today;
                ReportToDate.SelectedDate = DateTime.Today;
                ExpenseDate.SelectedDate = DateTime.Today;
                AttendanceDate.SelectedDate = DateTime.Today;
                EmployeeTransactionDate.SelectedDate = DateTime.Today;
                DatabaseStatus.Text = "Local database ready";
                AppLogger.Write("Database initialization and service setup completed.", null);
                var firstRun = !_users.HasAnyUsers();
                if(!firstRun) RefreshAccounts();
                SetupPanel.Visibility = firstRun ? Visibility.Visible : Visibility.Collapsed;
                LoginPanel.Visibility = firstRun ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (Exception ex)
            {
                AppLogger.Write("Database initialization failed.", ex);
                DatabaseStatus.Text = "Database initialization failed. No business data was changed. Details: " + ex.Message;
                DatabaseStatus.Foreground = System.Windows.Media.Brushes.DarkRed;
            }
        }

        private void CreateAdmin_Click(object sender, RoutedEventArgs e)
        {
            if (!String.Equals(SetupPassword.Password, SetupPasswordConfirm.Password, StringComparison.Ordinal))
            {
                AuthStatus.Text = "The passwords do not match.";
                return;
            }

            try
            {
                _users.CreateInitialAdmin(SetupUsername.Text, SetupDisplayName.Text, SetupPassword.Password);
                RefreshAccounts();
                SetupPassword.Clear();
                SetupPasswordConfirm.Clear();
                SetupPanel.Visibility = Visibility.Collapsed;
                AccountHeader.Text = "Shop access";
                LoginPanel.Visibility = Visibility.Visible;
                LoginStatus.Text = "Administrator created. Sign in with the password you chose.";
            }
            catch (Exception ex)
            {
                AuthStatus.Text = ex.Message;
            }
        }

        private void SignInKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || e.IsRepeat || _currentSession != null) return;
            e.Handled = true;
            if (sender == LoginPin) LoginPin_Click(sender, e);
            else if (sender == LoginPassword) LoginPassword_Click(sender, e);
        }

        private void RefreshAccounts()
        {
            LoginUsername.ItemsSource=_users.LoginAccounts();
            LoginUsername.SelectedIndex=0;
        }
        private void AccountChanged(object sender,SelectionChangedEventArgs e)
        {
            if(LoginPassword==null || LoginPin==null)return;
            LoginPassword.Clear();
            LoginPin.Clear();
            Dispatcher.BeginInvoke(new Action(delegate{if(LoginPanel.IsVisible)LoginPassword.Focus();}));
        }

        private void LoginPassword_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CompleteLogin(_authentication.LoginWithPassword((string)LoginUsername.SelectedItem, LoginPassword.Password));
            }
            catch (Exception ex)
            {
                LoginStatus.Text = "Sign-in failed. " + ex.Message;
            }
        }

        private void LoginPin_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                CompleteLogin(_authentication.LoginWithPin((string)LoginUsername.SelectedItem, LoginPin.Password));
            }
            catch (Exception ex)
            {
                LoginStatus.Text = "Sign-in failed. " + ex.Message;
            }
        }

        private void CompleteLogin(AuthSession session)
        {
            if (session == null)
            {
                LoginStatus.Text = "Username or credential is incorrect, or the account is inactive.";
                return;
            }

            _currentSession = session;
            RefreshStockAlert();
            var roleName = session.Role == UserRole.Admin ? "Administrator" : "Cashier";
            SignedInAs.Text = session.DisplayName + " (" + session.Username + ") — " + roleName;
            AdminToolsPanel.Visibility = session.Role == UserRole.Admin ? Visibility.Visible : Visibility.Collapsed;
            if (session.Role == UserRole.Admin) { LoadCloudSettings(); StartUpdateChecks(); }
            HomeNav.Visibility = Visibility.Visible;
            ProductsNav.Visibility = session.Role == UserRole.Admin ? Visibility.Visible : Visibility.Collapsed;
            AnalyticsNav.Visibility = session.Role == UserRole.Admin ? Visibility.Visible : Visibility.Collapsed;
            EmployeesNav.Visibility = session.Role == UserRole.Admin ? Visibility.Visible : Visibility.Collapsed;
            BillingNav.Visibility = Visibility.Visible;
            ReturnsNav.Visibility = Visibility.Visible;
            ReturnReversalPanel.Visibility = session.Role == UserRole.Admin ? Visibility.Visible : Visibility.Collapsed;
            SignOutNav.Visibility = Visibility.Visible;
            AccountHeader.Text = session.DisplayName + "   /   " + roleName;
            LoginPanel.Visibility = Visibility.Collapsed;
            SetupPanel.Visibility = Visibility.Collapsed;
            InventoryPanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Collapsed;
            EmployeesPanel.Visibility = Visibility.Collapsed;
            HomePanel.Visibility = Visibility.Visible;
            HomePanel.ScrollToTop();
            RefreshToday();
            LoginPassword.Clear();
            LoginPin.Clear();
            LoginStatus.Text = String.Empty;
        }

        private void CreateCashier_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_currentSession == null || _currentSession.Role != UserRole.Admin)
                    throw new UnauthorizedAccessException("A signed-in administrator is required.");
                if (!String.Equals(CashierPassword.Password, CashierPasswordConfirm.Password, StringComparison.Ordinal))
                    throw new ArgumentException("The passwords do not match.");

                _users.CreateCashier(_currentSession.Token, CashierUsername.Text, CashierDisplayName.Text, CashierPassword.Password, CashierPin.Password);
                CashierStatus.Text = "Cashier account created.";
                CashierUsername.Clear();
                CashierDisplayName.Clear();
                CashierPassword.Clear();
                CashierPasswordConfirm.Clear();
                CashierPin.Clear();
            }
            catch (Exception ex)
            {
                CashierStatus.Text = ex.Message;
            }
        }

        private int _todayRequest;

        private async void RefreshToday()
        {
            var session = _currentSession;
            int request = ++_todayRequest;
            TodaySales.Text = TodayBills.Text = TodayExpenses.Text = "…";
            AdminToday.Visibility = Visibility.Collapsed;
            if (session == null || session.Role != UserRole.Admin) return;
            AdminToday.Visibility = Visibility.Visible;
            LoadQuickExpenses();
            var date = DateTime.Today;
            TodayDate.Text = date.ToString("ddd, d MMM yyyy", CultureInfo.CurrentCulture);
            try
            {
                var report = await Task.Run(() => _analytics.GetReport(session.Token, date, date));
                if (session != _currentSession || request != _todayRequest) return;
                var india = CultureInfo.GetCultureInfo("en-IN");
                TodaySales.Text = "₹" + report.NetSales.ToString("N2", india);
                TodayBills.Text = report.SaleCount.ToString("N0", india);
                TodayExpenses.Text = "₹" + report.Expenses.ToString("N2", india);
            }
            catch (Exception)
            {
                if (session != _currentSession || request != _todayRequest) return;
                TodayDate.Text = "Totals unavailable. Refresh to retry.";
                TodaySales.Text = TodayBills.Text = TodayExpenses.Text = "—";
            }
        }

        private void ShowHome_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null)
                return;
            InventoryPanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Collapsed;
            EmployeesPanel.Visibility = Visibility.Collapsed;
            HomePanel.Visibility = Visibility.Visible;
            HomePanel.ScrollToTop();
            RefreshToday();
        }

        private void ShowProducts_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null || _currentSession.Role != UserRole.Admin)
            {
                InventoryStatus.Text = "A signed-in administrator is required.";
                return;
            }
            HomePanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Collapsed;
            EmployeesPanel.Visibility = Visibility.Collapsed;
            InventoryPanel.Visibility = Visibility.Visible;
            StockColumns(false);
            StockList_Click(this, e);
            InventoryPanel.ScrollToTop();
            InventorySearchText.Focus();
            _inventoryPage = 1;
            _lowStockView = false;
            LoadInventoryPage();
        }

        private void SearchStockKey(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter || e.IsRepeat) return;
            e.Handled = true;
            SearchInventory_Click(sender, e);
        }

        private void FitCart(object sender, SizeChangedEventArgs e)
        {
            var grid = (DataGrid)sender;
            if (grid.Columns.Count != 5 || e.NewSize.Width <= 0) return;
            grid.RowHeight = Workspace.ActualHeight < 530 ? 42 : 53;
            var available = e.NewSize.Width - SystemParameters.VerticalScrollBarWidth - 2;
            available -= grid.Columns[0].Width.Value;
            for (int i = 2; i < grid.Columns.Count; ++i) available -= grid.Columns[i].Width.Value;
            grid.Columns[1].Width = new DataGridLength(Math.Max(140, Math.Floor(available)));
        }

        private void DisplayBill(bool history)
        {
            HistoryView.Visibility = history ? Visibility.Visible : Visibility.Collapsed;
            ActiveBill.Visibility = history ? Visibility.Collapsed : Visibility.Visible;
            BillHeading.Text = history ? L("Recent bills", "पिछले बिल") : L("New bill", "नया बिल");
            HistoryToggle.Content = history ? L("Back to bill", "बिल पर लौटें") : L("Recent bills", "पिछले बिल");
            if (history) RefreshSalesHistory();
            else BillingBarcode.Focus();
        }

        private void ToggleHistory_Click(object sender, RoutedEventArgs e)
        {
            DisplayBill(HistoryView.Visibility != Visibility.Visible);
        }

        private void WindowShortcut(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.F2 || Keyboard.Modifiers != ModifierKeys.None || _currentSession == null ||
                BillingNav.Visibility != Visibility.Visible || e.IsRepeat || Keyboard.FocusedElement is DataGridCell) return;
            if (BillingPanel.Visibility != Visibility.Visible) ShowBilling_Click(sender, e);
            if (BillingPanel.Visibility != Visibility.Visible) return;
            DisplayBill(false);
            BillingBarcode.Focus();
            BillingBarcode.SelectAll();
            e.Handled = true;
        }

        private void ShowBilling_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null || _billing == null)
                return;
            HomePanel.Visibility = Visibility.Collapsed;
            InventoryPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Collapsed;
            EmployeesPanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Visible;
            DisplayBill(false);
            RefreshSalesHistory();
            RefreshSyncStatus();
            BillingBarcode.Focus();
        }

        private void LoadCloudSettings()
        {
            try
            {
                var settings = _cloudAccount.GetSettings();
                CloudServerAddress.Text = settings.ServerAddress ?? String.Empty;
                CloudStoreId.Text = settings.StoreId ?? String.Empty;
                CloudUsername.Text = settings.Username ?? String.Empty;
                var session = _cloudAccount.GetSession();
                CloudConnectionStatus.Text = session == null
                    ? "Cloud sync is not signed in. Local billing and pending events remain on this PC."
                    : "Cloud session is ready until " + session.ExpiresUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + ".";
            }
            catch (Exception error)
            {
                CloudConnectionStatus.Text = "Could not read cloud settings. Local billing remains available. " + error.Message;
            }
        }

        private async void CloudLogin_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null || _currentSession.Role != UserRole.Admin)
            {
                CloudConnectionStatus.Text = "Sign in to the local administrator account to configure cloud sync.";
                return;
            }
            CloudConnectionStatus.Text = "Signing in to the cloud over HTTPS…";
            var server = CloudServerAddress.Text;
            var store = CloudStoreId.Text;
            var username = CloudUsername.Text;
            var password = CloudPassword.Password;
            CloudPassword.Clear();
            try
            {
                var session = await Task.Run(() => _cloudAccount.Login(server, store, username, password));
                CloudConnectionStatus.Text = "Cloud session ready until " + session.ExpiresUtc.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) + ". Starting background sync.";
                await RunCloudSyncAsync();
            }
            catch (Exception error)
            {
                CloudConnectionStatus.Text = "Cloud sign-in failed. No local shop records were changed. " + error.Message;
            }
        }

        private async void CloudSyncNow_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null || _currentSession.Role != UserRole.Admin)
            {
                CloudConnectionStatus.Text = "A local administrator must sign in to manage synchronization.";
                return;
            }
            await RunCloudSyncAsync();
        }

        private async void CloudSyncTimer_Tick(object sender, EventArgs e)
        {
            try
            {
                if (_currentSession != null && _outbox != null && !_cloudSyncInProgress)
                    await RunCloudSyncAsync();
            }
            catch (Exception error)
            {
                if (CloudConnectionStatus != null) CloudConnectionStatus.Text = "Background sync check failed. Local events remain saved. " + error.Message;
            }
        }

        private bool RequireAdminForDatabaseProtection()
        {
            if (_currentSession == null || _currentSession.Role != UserRole.Admin || _authentication.ValidateSession(_currentSession.Token) == null)
            {
                MessageBox.Show("An active local administrator session is required for database backup and restore.", "Database protection", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private void BackupDatabase_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireAdminForDatabaseProtection()) return;
            try
            {
                var directory = DatabaseBackupService.DefaultBackupDirectory;
                var dialog = new SaveFileDialog
                {
                    Title = "Back up Garment Manager database",
                    Filter = "SQLite database backup (*.sqlite)|*.sqlite",
                    InitialDirectory = directory,
                    FileName = "garment-manager-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".sqlite",
                    AddExtension = true,
                    DefaultExt = ".sqlite",
                    OverwritePrompt = false
                };
                if (dialog.ShowDialog(this) != true) return;
                var path = _databaseBackupService.CreateBackup(_databasePath, dialog.FileName);
                DatabaseBackupStatus.Text = "Verified backup created: " + path;
                AppLogger.Write("Database backup created and integrity-checked.", null);
            }
            catch (Exception error)
            {
                AppLogger.Write("Database backup failed.", error);
                DatabaseBackupStatus.Text = "Backup failed. The live database was not intentionally changed. " + error.Message;
            }
        }

        private void RestoreDatabase_Click(object sender, RoutedEventArgs e)
        {
            if (!RequireAdminForDatabaseProtection()) return;
            var dialog = new OpenFileDialog
            {
                Title = "Choose a Garment Manager database backup",
                Filter = "SQLite database backup (*.sqlite;*.db)|*.sqlite;*.db|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };
            if (dialog.ShowDialog(this) != true) return;
            var confirmation = MessageBox.Show(
                "This replaces the current shop database with the selected backup. A verified safety backup of the current database will be created first. Use a backup from the same Garment Manager version. Continue?",
                "Confirm database restore", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (confirmation != MessageBoxResult.Yes) return;

            try
            {
                var result = _databaseBackupService.RestoreBackup(dialog.FileName, _databasePath, DatabaseBackupService.DefaultBackupDirectory);
                using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
                {
                    connection.Open();
                    using (var transaction = connection.BeginTransaction())
                    {
                        AuditWriter.Write(connection, transaction, null, "database_restored", "database", null,
                            "{\"backupFile\":\"" + System.IO.Path.GetFileName(dialog.FileName).Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"}");
                        transaction.Commit();
                    }
                }
                AppLogger.Write("Database restored. Safety backup: " + result.SafetyBackupPath, null);
                MessageBox.Show("The database was restored and passed SQLite integrity verification. The current database was saved to:\n" + result.SafetyBackupPath + "\n\nSign in again to continue.", "Database restored", MessageBoxButton.OK, MessageBoxImage.Information);
                Logout_Click(sender, e);
            }
            catch (Exception error)
            {
                AppLogger.Write("Database restore failed.", error);
                MessageBox.Show("The restore did not complete. The current database was recovered from its safety backup when possible. Preserve all backup files and contact support if recovery failed.\n\n" + error.Message, "Database restore failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task RunCloudSyncAsync()
        {
            var local = _currentSession;
            if (_cloudSyncInProgress || local == null || String.IsNullOrWhiteSpace(local.Token)) return;
            var admin = local.Role == UserRole.Admin;
            _cloudSyncInProgress = true;
            try
            {
                if (!admin && await Task.Run(() => _outbox.GetPendingCount() == 0)) return;
                if (_currentSession != local) return;
                var session = await Task.Run(() => _cloudAccount.GetSession());
                if (_currentSession != local) return;
                if (session == null)
                {
                    CloudConnectionStatus.Text = "Cloud sign-in required. Local sales and queued events remain available offline.";
                    RefreshSyncStatus();
                    return;
                }
                if (admin) CloudConnectionStatus.Text = "Synchronizing securely in the background…";
                var result = await Task.Run(() =>
                {
                    if (_authentication.ValidateSession(local.Token) == null)
                        throw new UnauthorizedAccessException("Sign in again to synchronize.");
                    return _cloudSyncClient.SendPending(session.ServerAddress, session.Token, 100);
                });
                if (_currentSession != local) return;
                if (admin)
                {
                    var incoming = await Task.Run(() => _cloudSyncClient.ApplyIncomingStockCommands(session.ServerAddress, session.Token, _products, local.Token, 100));
                    if (_currentSession != local) return;
                    CloudConnectionStatus.Text = result.Status + " Mobile requests acknowledged: " + incoming.ToString(CultureInfo.InvariantCulture) + ". Pending locally: " + _outbox.GetPendingCount().ToString(CultureInfo.InvariantCulture) + ".";
                }
                RefreshSyncStatus();
                if (result.Sent > result.Acknowledged)
                    SyncStatus.Text = "Cloud upload failed. Pending events are saved locally for retry.";
            }
            catch (Exception error)
            {
                if (_currentSession != local) return;
                if (admin) CloudConnectionStatus.Text = "Cloud sync did not complete. " + error.Message;
                SyncStatus.Text = "Cloud sync did not complete. Pending events remain saved locally.";
            }
            finally { _cloudSyncInProgress = false; }
        }

        private void ShowReturns_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null || _returns == null) return;
            HomePanel.Visibility = Visibility.Collapsed;
            InventoryPanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Collapsed;
            EmployeesPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Visible;
            ReturnStatus.Text = String.Empty;
            RefreshReturnHistory();
            if(SaleDay.SelectedDate==DateTime.Today)LoadDaySales();else SaleDay.SelectedDate=DateTime.Today;
            ReturnsPanel.ScrollToTop();
        }

        private void ShowAnalytics_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null || _currentSession.Role != UserRole.Admin || _analytics == null)
            {
                AnalyticsStatus.Text = "A signed-in administrator is required.";
                return;
            }
            HomePanel.Visibility = Visibility.Collapsed;
            InventoryPanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Visible;
            AnalyticsPanel.ScrollToTop();
            EmployeesPanel.Visibility = Visibility.Collapsed;
            RefreshAnalytics();
        }

        private void ShowEmployees_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession == null || _currentSession.Role != UserRole.Admin || _employeeService == null)
            {
                EmployeeStatus.Text = "A signed-in administrator is required.";
                return;
            }
            HomePanel.Visibility = Visibility.Collapsed;
            InventoryPanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Collapsed;
            EmployeesPanel.Visibility = Visibility.Visible;
            RefreshEmployees();
        }

        private void CreateEmployee_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_currentSession == null || _employeeService == null) throw new UnauthorizedAccessException("Administrator sign-in is required.");
                var employee = _employeeService.Create(_currentSession.Token, EmployeeCode.Text, EmployeeName.Text, EmployeePhone.Text, EmployeeJobTitle.Text, ParseMoney(EmployeeSalary.Text, "Monthly salary"));
                EmployeeCode.Clear(); EmployeeName.Clear(); EmployeePhone.Clear(); EmployeeJobTitle.Clear(); EmployeeSalary.Clear();
                EmployeeStatus.Text = "Employee " + employee.EmployeeCode + " created.";
                RefreshEmployees();
                TeamForm.Visibility=Visibility.Collapsed;
                foreach (var row in EmployeesGrid.ItemsSource as IEnumerable<EmployeeProfile>) if (row.Id == employee.Id) EmployeesGrid.SelectedItem = row;
            }
            catch (Exception ex) { EmployeeStatus.Text = "Employee was not created. " + ex.Message; }
        }

        private void RefreshEmployees_Click(object sender, RoutedEventArgs e) { RefreshEmployees(); }

        private void RefreshEmployees()
        {
            try
            {
                if (_currentSession == null || _employeeService == null) return;
                EmployeesGrid.ItemsSource = _employeeService.GetEmployees(_currentSession.Token, true);
                EmployeeStatus.Text = EmployeesGrid.Items.Count+" "+L("team members","कर्मचारी");
                if(EmployeesGrid.Items.Count>0)EmployeesGrid.SelectedIndex=0;
                else TeamForm.Visibility=Visibility.Visible;
            }
            catch (Exception ex) { EmployeeStatus.Text = "Could not load employees. " + ex.Message; }
        }

        private void EmployeeSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _employeePendingRequestId = null;
            RefreshEmployeeDetails();
        }

        private EmployeeProfile SelectedEmployee() { return EmployeesGrid.SelectedItem as EmployeeProfile; }

        private void RefreshEmployeeDetails()
        {
            var employee = SelectedEmployee();
            if (employee == null || _currentSession == null || _employeeService == null){
                if(TeamDue!=null){
                    TeamDue.Text=TeamPaid.Text=TeamPending.Text=TeamAdvance.Text=TeamLoan.Text="—";
                    EmployeeBalanceStatus.Text=L("Select a team member","कर्मचारी चुनें");
                    EmployeeLedgerGrid.ItemsSource=AttendanceGrid.ItemsSource=null;
                }return;
            }
            try
            {
                var balance = _employeeService.GetBalances(_currentSession.Token, employee.Id, DateTime.Today);
                EmployeeBalanceStatus.Text=employee.FullName+"   •   "+employee.EmployeeCode;
                TeamDue.Text=ReportMoney(balance.SalaryDue);
                TeamPaid.Text=ReportMoney(balance.SalaryPaid);
                TeamPending.Text=ReportMoney(balance.SalaryPending);
                TeamAdvance.Text=ReportMoney(balance.AdvanceOutstanding);
                TeamLoan.Text=ReportMoney(balance.LoanOutstanding);
                EmployeeLedgerGrid.ItemsSource = _employeeService.GetLedger(_currentSession.Token, employee.Id, 100);
                AttendanceGrid.ItemsSource = _employeeService.GetAttendance(_currentSession.Token, DateTime.Today.AddDays(-30), DateTime.Today);
            }
            catch (Exception ex) { EmployeeStatus.Text = "Could not load employee ledger. " + ex.Message; }
        }

        private void ToggleEmployeeActive_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var employee = SelectedEmployee();
                if (employee == null) throw new InvalidOperationException("Select an employee first.");
                _employeeService.SetActive(_currentSession.Token, employee.Id, !employee.IsActive);
                EmployeeStatus.Text = employee.EmployeeCode + (employee.IsActive ? " deactivated." : " activated.");
                RefreshEmployees();
            }
            catch (Exception ex) { EmployeeStatus.Text = "Could not change employee status. " + ex.Message; }
        }

        private void RecordAttendance_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var employee = SelectedEmployee();
                if (employee == null) throw new InvalidOperationException("Select an employee first.");
                if (!AttendanceDate.SelectedDate.HasValue) throw new ArgumentException("Choose the attendance date.");
                var choice = AttendanceStatusChoice.SelectedItem as ComboBoxItem;
                _employeeService.RecordAttendance(_currentSession.Token, employee.Id, AttendanceDate.SelectedDate.Value, choice == null ? String.Empty : Convert.ToString(choice.Content, CultureInfo.InvariantCulture), AttendanceNote.Text);
                EmployeeStatus.Text = "Attendance saved. One record is kept per employee and date.";
                RefreshEmployeeDetails();
            }
            catch (Exception ex) { EmployeeStatus.Text = "Attendance was not saved. " + ex.Message; }
        }

        private void RefreshEmployeeLedger_Click(object sender, RoutedEventArgs e) { RefreshEmployeeDetails(); }

        private void RecordEmployeeTransaction_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var employee = SelectedEmployee();
                if (employee == null) throw new InvalidOperationException("Select an employee first.");
                if (!EmployeeTransactionDate.SelectedDate.HasValue) throw new ArgumentException("Choose a transaction date.");
                if (String.IsNullOrEmpty(_employeePendingRequestId)) _employeePendingRequestId = Guid.NewGuid().ToString("N");
                var amount = ParseMoney(EmployeeTransactionAmount.Text, "Amount");
                var note = EmployeeTransactionNote.Text;
                var type = EmployeeTransactionTypeChoice.SelectedIndex;
                if (type == 0) _employeeService.RecordSalaryPayment(_currentSession.Token, employee.Id, _employeePendingRequestId, amount, note, EmployeeTransactionDate.SelectedDate.Value);
                else if (type == 1) _employeeService.RecordAdvance(_currentSession.Token, employee.Id, _employeePendingRequestId, amount, note, EmployeeTransactionDate.SelectedDate.Value);
                else if (type == 2) _employeeService.RepayAdvance(_currentSession.Token, employee.Id, _employeePendingRequestId, amount, note, EmployeeTransactionDate.SelectedDate.Value);
                else if (type == 3) _employeeService.DisburseLoan(_currentSession.Token, employee.Id, _employeePendingRequestId, amount, note, EmployeeTransactionDate.SelectedDate.Value);
                else _employeeService.RepayLoan(_currentSession.Token, employee.Id, _employeePendingRequestId, amount, note, EmployeeTransactionDate.SelectedDate.Value);
                _employeePendingRequestId = null;
                EmployeeTransactionAmount.Clear(); EmployeeTransactionNote.Clear();
                EmployeeStatus.Text = "Employee transaction saved locally and audited.";
                RefreshEmployeeDetails();
            }
            catch (Exception ex) { EmployeeStatus.Text = "Employee transaction was not confirmed. " + ex.Message + " Retry with the same form values or correct them."; }
        }

        private int _reportTab;
        private static string ReportMoney(decimal amount)
        {
            return "₹"+amount.ToString(amount==decimal.Truncate(amount)?"N0":"N2", CultureInfo.GetCultureInfo("en-IN"));
        }

        private static void ReportChoice(Button button,bool selected)
        {
            button.Background=new System.Windows.Media.SolidColorBrush(selected?System.Windows.Media.Color.FromRgb(34,78,178):System.Windows.Media.Color.FromRgb(239,243,250));
            button.Foreground=selected?System.Windows.Media.Brushes.White:System.Windows.Media.Brushes.MidnightBlue;
        }

        private void ReportRange_Click(object sender,RoutedEventArgs e)
        {
            var today=DateTime.Today;
            string range=(string)((Button)sender).Tag;
            ReportFromDate.SelectedDate=range=="month"?today.AddDays(1-today.Day):range=="week"?today.AddDays(-6):today;
            ReportToDate.SelectedDate=today;
            RefreshAnalytics();
        }

        private void ReportTab_Click(object sender,RoutedEventArgs e)
        {
            _reportTab=int.Parse((string)((Button)sender).Tag);
            ShowReportTable();
        }

        private void ShowReportTable()
        {
            var grids=new[]{TopProductsGrid,CategoriesGrid,TrendsGrid,ReportLowStockGrid,ExpenseCategoriesGrid};
            var buttons=new[]{ReportTab0,ReportTab1,ReportTab2,ReportTab3,ReportTab4};
            for(int i=0;i<grids.Length;i++){
                ReportChoice(buttons[i],i==_reportTab);
                grids[i].Visibility=i==_reportTab && grids[i].Items.Count>0?Visibility.Visible:Visibility.Collapsed;
            }
            TrendChart.Visibility=_reportTab==2 && DailyBars.Children.Count>0?Visibility.Visible:Visibility.Collapsed;
            ReportHint.Text=new[]{L("Sales by size and colour","साइज़ और रंग के अनुसार बिक्री"),L("Sales by category","श्रेणी के अनुसार बिक्री"),L("Sales and gross profit by day","दैनिक बिक्री और सकल लाभ"),L("Current stock levels across all dates","आज का स्टॉक, सभी तारीखों के लिए"),L("Expenses by category","श्रेणी के अनुसार खर्च")}[_reportTab];
            ReportEmpty.Visibility=grids[_reportTab].Items.Count==0?Visibility.Visible:Visibility.Collapsed;
            ReportEmptyText.Text=_reportTab==3?L("No items are running low.","कोई सामान कम नहीं है।"):_reportTab==4?L("No expenses recorded for this period.","इस अवधि में कोई खर्च नहीं है।"):L("No sales activity for this period. Try a different date range.","इस अवधि में बिक्री नहीं है। दूसरी तारीख चुनें।");
        }

        private void ReportExpense_Click(object sender,RoutedEventArgs e)
        {
            _reportTab=4;
            ShowReportTable();
            ExpenseForm.Visibility=Visibility.Visible;
            ExpenseCategory.Focus();
            ExpenseForm.BringIntoView();
        }
        private void CloseExpense_Click(object sender,RoutedEventArgs e){ExpenseForm.Visibility=Visibility.Collapsed;}

        private void RefreshAnalytics_Click(object sender, RoutedEventArgs e) { RefreshAnalytics(); }

        private void RefreshAnalytics()
        {
            try
            {
                if (_currentSession == null || _analytics == null) return;
                if (!ReportFromDate.SelectedDate.HasValue || !ReportToDate.SelectedDate.HasValue)
                    throw new ArgumentException("Choose both report dates.");
                var report = _analytics.GetReport(_currentSession.Token, ReportFromDate.SelectedDate.Value, ReportToDate.SelectedDate.Value);
                ReportBody.Visibility=ReportTables.Visibility=Visibility.Visible;
                var first=report.FromDate.Date;
                var last=report.ToDate.Date;
                var today=DateTime.Today;
                bool day=first==today && last==today;
                bool week=first==today.AddDays(-6) && last==today;
                ReportChoice(DayRange,day);
                ReportChoice(WeekRange,week);
                ReportChoice(MonthRange,!day && !week && first==today.AddDays(1-today.Day) && last==today);
                ReportPeriod.Text=first.ToString("dd MMM yyyy")+(first==last?"":" – "+last.ToString("dd MMM yyyy"));
                MetricSales.Text=ReportMoney(report.NetSales);
                DetailSales.Text=L("Gross ","सकल ")+ReportMoney(report.GrossSales);
                MetricProfit.Text=report.OperatingProfitEstimate.HasValue?ReportMoney(report.OperatingProfitEstimate.Value):"—";
                DetailProfit.Text=report.GrossProfit.HasValue?L("Gross profit ","सकल लाभ ")+ReportMoney(report.GrossProfit.Value):L("Missing cost data","खरीद मूल्य अधूरा");
                MetricSpend.Text=ReportMoney(report.Expenses);
                long entries=0;
                foreach(var item in report.ExpenseCategories)entries+=item.EntryCount;
                DetailSpend.Text=entries+L(entries==1?" entry":" entries"," एंट्री");
                MetricBills.Text=report.SaleCount.ToString();
                DetailBills.Text=report.ReturnCount+L(report.ReturnCount==1?" return · ":" returns · "," वापसी · ")+report.ExchangeCount+L(report.ExchangeCount==1?" exchange":" exchanges"," बदलाव");
                MetricRefunds.Text=ReportMoney(report.Refunds);
                MetricStock.Text=ReportMoney(report.StockValue);
                MissingCosts.Text=report.VariantsWithUnknownCost==0?"":report.VariantsWithUnknownCost+L(" without cost"," का मूल्य नहीं है");
                NetCash.Text=L("Cash ","नकद ")+ReportMoney(report.CashNet);
                NetUpi.Text="UPI "+ReportMoney(report.UpiNet);
                bool split=report.CashNet>=0 && report.UpiNet>=0 && report.CashNet+report.UpiNet>0;
                PaymentBar.Visibility=split?Visibility.Visible:Visibility.Collapsed;
                if(split){
                    CashPart.Width=new GridLength((double)(report.CashNet/(report.CashNet+report.UpiNet)),GridUnitType.Star);
                    UpiPart.Width=new GridLength((double)(report.UpiNet/(report.CashNet+report.UpiNet)),GridUnitType.Star);
                }
                TopProductsGrid.ItemsSource = report.TopProducts;
                CategoriesGrid.ItemsSource = report.Categories;
                ExpenseCategoriesGrid.ItemsSource = report.ExpenseCategories;
                TrendsGrid.ItemsSource = report.Trends;
                ReportLowStockGrid.ItemsSource = report.LowStock;
                DrawInsights(report);
                AnalyticsStatus.Text = "";
                ShowReportTable();
            }
            catch (Exception ex) { ReportPeriod.Text=""; ReportBody.Visibility=ReportTables.Visibility=TrendChart.Visibility=Visibility.Collapsed; AnalyticsStatus.Text = L("Check report dates. ","तारीख जाँचें। ") + ex.Message; }
        }

        private void RecordExpense_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_currentSession == null || _analytics == null) throw new UnauthorizedAccessException("Administrator sign-in is required.");
                if (!ExpenseDate.SelectedDate.HasValue) throw new ArgumentException("Choose the expense date.");
                _analytics.AddExpense(_currentSession.Token, ExpenseCategory.Text, ParseMoney(ExpenseAmount.Text, "Expense amount"), ExpenseDescription.Text, ExpenseDate.SelectedDate.Value);
                ExpenseForm.Visibility=Visibility.Collapsed;
                ExpenseCategory.Clear();
                ExpenseAmount.Clear();
                ExpenseDescription.Clear();
                RefreshAnalytics();
                AnalyticsStatus.Text=L("Expense saved. ","खर्च सहेजा गया। ")+ExpenseDate.SelectedDate.Value.ToString("dd MMM yyyy")+"  "+AnalyticsStatus.Text;
            }
            catch (Exception ex) { AnalyticsStatus.Text = "Expense was not saved. " + ex.Message; }
        }

        private void FindReturnBill_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_currentSession == null || _returns == null) throw new UnauthorizedAccessException("Sign in before processing a return.");
                if(_exchangeRows.Count>0 && _loadedBill!=ReturnBillNumber.Text.Trim())throw new InvalidOperationException("Remove replacements before changing the bill.");
                ReturnableLinesGrid.ItemsSource=null;
                _loadedBill=null;
                ReturnableLinesGrid.ItemsSource = _returns.GetReturnableLines(_currentSession.Token, ReturnBillNumber.Text);
                _loadedBill=ReturnBillNumber.Text.Trim();
                if(ReturnableLinesGrid.Items.Count==1)ReturnableLinesGrid.SelectedIndex=0;
                if (ReturnableLinesGrid.Items.Count == 0)
                    ReturnStatus.Text = "No matching original bill was found.";
                else
                    ReturnStatus.Text = "Select an item to return one piece, or edit Return qty. Check condition and payment first.";
            }
            catch (Exception ex) { ReturnStatus.Text = "Could not load original bill. " + ex.Message; }
        }

        private void ExchangeBarcode_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            AddExchangeBarcode();
        }

        private void AddExchangeBarcode_Click(object sender, RoutedEventArgs e) { AddExchangeBarcode(); }

        private void AddExchangeBarcode()
        {
            try
            {
                if (_currentSession == null || _products == null) throw new UnauthorizedAccessException("Sign in before scanning a replacement item.");
                var barcode = (ExchangeBarcode.Text ?? String.Empty).Trim();
                if (barcode.Length == 0) throw new ArgumentException("Scan or enter a replacement barcode.");
                var item = _products.FindByBarcode(_currentSession.Token, barcode);
                if (item == null) throw new InvalidOperationException("No active replacement item matches that barcode.");
                foreach (var row in _exchangeRows)
                {
                    if (String.Equals(row.Barcode, item.Barcode, StringComparison.OrdinalIgnoreCase))
                    {
                        int quantity;
                        if (!Int32.TryParse(row.Quantity, out quantity) || quantity < 1 || quantity >= 1000000)
                            throw new InvalidOperationException("Cannot add another replacement. Enter a whole quantity from 1 to 999999 before scanning again.");
                        row.Quantity = (quantity + 1).ToString(CultureInfo.CurrentCulture);
                        ExchangeBarcode.Clear();
                        ExchangeBarcode.Focus();
                        ReturnStatus.Text = "Replacement quantity increased for " + item.Name + ".";
                        return;
                    }
                }
                _exchangeRows.Add(new ExchangeCartRow
                {
                    Barcode = item.Barcode,
                    ProductName = item.Name,
                    Size = item.Size,
                    Colour = item.Colour,
                    Quantity = "1",
                    FinalUnitPrice = item.SellingPrice.ToString("0.00", CultureInfo.CurrentCulture)
                });
                ExchangeBarcode.Clear();
                ExchangeBarcode.Focus();
                ReturnStatus.Text = "Added replacement " + item.Name + " — " + item.Size + " / " + item.Colour + ".";
            }
            catch (Exception ex)
            {
                ReturnStatus.Text = ex.Message;
                ExchangeBarcode.SelectAll();
                ExchangeBarcode.Focus();
            }
        }

        private void RemoveExchangeLine_Click(object sender, RoutedEventArgs e)
        {
            var selected = ExchangeLinesGrid.SelectedItem as ExchangeCartRow;
            if (selected == null) { ReturnStatus.Text = "Select a replacement line to remove."; return; }
            _exchangeRows.Remove(selected);
        }

        private void ProcessReturn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_currentSession == null || _returns == null) throw new UnauthorizedAccessException("Sign in before processing a return.");
                ReturnableLinesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                ReturnableLinesGrid.CommitEdit(DataGridEditingUnit.Row, true);
                ExchangeLinesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                ExchangeLinesGrid.CommitEdit(DataGridEditingUnit.Row, true);
                if(ReturnableLinesGrid.ItemsSource==null || _loadedBill!=ReturnBillNumber.Text.Trim())throw new ArgumentException("Select the original bill again.");
                var returnLines = new List<ReturnLineDraft>();
                foreach (var line in ReturnableLinesGrid.ItemsSource as IEnumerable<ReturnableLine>)
                {
                    int quantity;
                    if (!Int32.TryParse(line.QuantityToReturn, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantity))
                        throw new ArgumentException("Return quantities must be whole numbers.");
                    if (quantity == 0) continue;
                    if (quantity < 0) throw new ArgumentOutOfRangeException("quantity", "Return quantities cannot be negative.");
                    returnLines.Add(new ReturnLineDraft
                    {
                        OriginalSaleLineId = line.SaleLineId,
                        Quantity = quantity,
                        Condition = String.Equals(line.ConditionLabel, "Damaged", StringComparison.OrdinalIgnoreCase) ? ReturnedItemCondition.Damaged : ReturnedItemCondition.Resalable
                    });
                }
                var exchangeLines = new List<ExchangeLineDraft>();
                foreach (var row in _exchangeRows)
                {
                    int quantity;
                    if (!Int32.TryParse(String.IsNullOrWhiteSpace(row.Quantity)?"1":row.Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantity) || quantity < 1)
                        throw new ArgumentException("Replacement quantities must be positive whole numbers.");
                    exchangeLines.Add(new ExchangeLineDraft { Barcode = row.Barcode, Quantity = quantity, FinalUnitPrice = ParseMoney(row.FinalUnitPrice, "Replacement price") });
                }
                if(_exchangeRows.Count>0 && ReturnTypeChoice.SelectedIndex!=1)throw new InvalidOperationException("Choose Exchange or remove replacement items first.");
                var type = ReturnTypeChoice.SelectedIndex == 1 ? ReturnType.Exchange : ReturnType.Return;
                var payment = ReturnSettlementMethod.SelectedIndex == 1 ? PaymentMethod.Upi : PaymentMethod.Cash;
                var record = _returns.Process(_currentSession.Token, new ReturnDraft
                {
                    RequestId = Guid.NewGuid().ToString("N"),
                    OriginalBillNumber = ReturnBillNumber.Text,
                    Type = type,
                    SettlementMethod = payment,
                    Reason = ReturnReason.Text,
                    Lines = returnLines,
                    ExchangeLines = type == ReturnType.Exchange ? exchangeLines : null
                });
                var confirmation = record.ReturnNumber + " saved locally. Original " + record.OriginalBillNumber +
                    ". Refund " + record.Refund.ToString("0.00", CultureInfo.CurrentCulture) +
                    "; collected " + record.Collected.ToString("0.00", CultureInfo.CurrentCulture) +
                    " by " + record.SettlementMethod.ToString() + ". Cashier: " + record.CashierName + ".";
                RefreshAfterReturn(confirmation, record.OriginalBillNumber, false);
            }
            catch (Exception ex) { ReturnStatus.Text = "Return was not confirmed. " + ex.Message; }
        }

        private void RefreshAfterReturn(string confirmation, string bill, bool reversal)
        {
            try
            {
                ReturnableLinesGrid.ItemsSource = null;
                if (reversal)
                {
                    ReturnReversalNumber.Clear();
                    ReturnReversalReason.Clear();
                }
                else
                {
                    _exchangeRows.Clear();
                    ReturnReason.Clear();
                }
                if (!String.IsNullOrWhiteSpace(bill))
                    ReturnableLinesGrid.ItemsSource = _returns.GetReturnableLines(_currentSession.Token, bill);
                ReturnHistoryGrid.ItemsSource = _returns.GetRecent(_currentSession.Token, 20);
                _loadedBill=bill.Trim();
                ReturnStatus.Text = confirmation;
                RefreshStockAlert();
            }
            catch (Exception refreshError)
            {
                ReturnStatus.Text = confirmation + " Do not submit again. Reload the bill and history. " + refreshError.Message;
            }
        }

        private void RefreshReturnHistory_Click(object sender, RoutedEventArgs e) { RefreshReturnHistory(); }

        private void RefreshReturnHistory()
        {
            try
            {
                if (_currentSession == null || _returns == null) return;
                ReturnHistoryGrid.ItemsSource = _returns.GetRecent(_currentSession.Token, 20);
            }
            catch (Exception ex) { ReturnStatus.Text = "Could not load return history. " + ex.Message; }
        }

        private void ReverseReturn_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                if (_currentSession == null || _returns == null) throw new UnauthorizedAccessException("Administrator sign-in is required.");
                _returns.Reverse(_currentSession.Token, ReturnReversalNumber.Text, ReturnReversalReason.Text);
                RefreshAfterReturn("Return " + ReturnReversalNumber.Text.Trim() + " was reversed and recorded.",
                    ReturnBillNumber.Text, true);
            }
            catch (Exception ex) { ReturnStatus.Text = "Could not reverse return. " + ex.Message; }
        }

        private void BillingBarcode_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (e.IsRepeat) return;
            if (_cartRows.Count > 0 && String.IsNullOrWhiteSpace(BillingBarcode.Text)) Checkout_Click(sender, e);
            else AddBillingBarcode();
        }

        private void AddBillingBarcode_Click(object sender, RoutedEventArgs e)
        {
            AddBillingBarcode();
        }

        private void AddBillingBarcode()
        {
            try
            {
                if (_currentSession == null || _billing == null)
                    throw new UnauthorizedAccessException("Sign in before starting a sale.");
                var barcode = (BillingBarcode.Text ?? String.Empty).Trim();
                if (barcode.Length == 0)
                    throw new ArgumentException("Scan or enter a barcode first.");
                var item = _products.FindByBarcode(_currentSession.Token, barcode);
                if (item == null)
                    throw new InvalidOperationException("No active product matches barcode " + barcode + ".");

                SaleCartRow existing = null;
                foreach (var row in _cartRows)
                    if (String.Equals(row.Barcode, item.Barcode, StringComparison.OrdinalIgnoreCase)) { existing = row; break; }
                if (existing == null)
                {
                    _cartRows.Add(new SaleCartRow
                    {
                        Barcode = item.Barcode,
                        ProductName = item.Name,
                        Size = item.Size,
                        Colour = item.Colour,
                        Quantity = "1",
                        FinalUnitPrice = item.SellingPrice.ToString("0.00", CultureInfo.CurrentCulture)
                    });
                }
                else
                {
                    int quantity;
                    if (!Int32.TryParse(existing.Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantity) || quantity < 1 || quantity >= 1000000)
                        throw new InvalidOperationException("Cart quantity is invalid or exceeds its limit.");
                    existing.Quantity = (quantity + 1).ToString(CultureInfo.CurrentCulture);
                }

                if (BillingCartGrid.IsVisible)
                    BillingCartGrid.ScrollIntoView(existing ?? _cartRows[_cartRows.Count - 1]);
                CompletedBillStatus.Text = String.Empty;
                BillingStatus.Text = "Added " + item.Name + " — " + item.Size + " / " + item.Colour + ". Available stock: " + item.Quantity.ToString(CultureInfo.CurrentCulture) + ".";
                BillingBarcode.Clear();
                BillingBarcode.Focus();
                RecalculateCartTotal();
            }
            catch (Exception ex)
            {
                BillingStatus.Text = ex.Message;
                BillingBarcode.SelectAll();
                BillingBarcode.Focus();
            }
        }

        private void RemoveBillingLine_Click(object sender, RoutedEventArgs e)
        {
            var selected = BillingCartGrid.SelectedItem as SaleCartRow;
            if (selected == null) { BillingStatus.Text = "Select a cart line to remove."; return; }
            var remove = new List<SaleCartRow>();
            foreach(SaleCartRow row in BillingCartGrid.SelectedItems)remove.Add(row);
            foreach(var row in remove)_cartRows.Remove(row);
            BillingStatus.Text = "Removed lines: " + remove.Count;
            BillingBarcode.Focus();
        }

        private void ClearBillingCart_Click(object sender, RoutedEventArgs e)
        {
            if (_cartRows.Count > 0 && MessageBox.Show(this, "Remove all items from this bill?", "Clear bill",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            _cartRows.Clear();
            CompletedBillStatus.Text = String.Empty;
            BillingStatus.Text = "Cart cleared.";
            BillingBarcode.Focus();
        }

        private void BillingPaymentMethod_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_cartRows != null) _saleRequestId = null;
        }

        private void BillingCart_CollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            _saleRequestId = null;
            if (e.OldItems != null)
                foreach (SaleCartRow row in e.OldItems) row.PropertyChanged -= BillingCartRow_PropertyChanged;
            if (e.NewItems != null)
                foreach (SaleCartRow row in e.NewItems) row.PropertyChanged += BillingCartRow_PropertyChanged;
            RecalculateCartTotal();
        }

        private void BillingCartRow_PropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == "Quantity" || e.PropertyName == "FinalUnitPrice")
                _saleRequestId = null;
            if (e.PropertyName == "Quantity" || e.PropertyName == "FinalUnitPrice" || e.PropertyName == "LineTotal")
                RecalculateCartTotal();
        }

        private void BillingCartGrid_CellEditEnding(object sender, DataGridCellEditEndingEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(RecalculateCartTotal));
        }

        private void RecalculateCartTotal()
        {
            if (BillingTotal == null || PieceCount == null || _cartRows == null) return;
            PieceCount.Text = "Check cart";
            long pieces = 0;
            decimal total = 0m;
            foreach (var row in _cartRows)
            {
                int quantity;
                decimal price;
                if (!Int32.TryParse(String.IsNullOrWhiteSpace(row.Quantity)?"1":row.Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantity) || quantity < 1 ||
                    !Decimal.TryParse(row.FinalUnitPrice, NumberStyles.Number, CultureInfo.CurrentCulture, out price) || price <= 0)
                {
                    BillingTotal.Text = "Check quantities/prices";
                    return;
                }
                pieces += quantity;
                try { total = checked(total + price * quantity); }
                catch (OverflowException) { BillingTotal.Text = "Total too large"; return; }
            }
            PieceCount.Text = pieces.ToString(CultureInfo.CurrentCulture) + L(pieces == 1 ? " item" : " items", " पीस");
            BillingTotal.Text = total.ToString("0.00", CultureInfo.CurrentCulture);
        }

        private void Checkout_Click(object sender, RoutedEventArgs e)
        {
            if (_cartRows.Count == 0 || _currentSession == null) return;
            BillingCartGrid.CommitEdit(DataGridEditingUnit.Cell, true);
            BillingCartGrid.CommitEdit(DataGridEditingUnit.Row, true);
            RecalculateCartTotal();
            decimal total;
            if (!Decimal.TryParse(BillingTotal.Text, out total) || total <= 0) { BillingStatus.Text = BillingTotal.Text; return; }
            var panel = new StackPanel { Margin = new Thickness(22) };
            var popup = new Window { Title = L("Complete sale", "बिल पूरा करें"), Content = panel, Owner = this,
                Background = System.Windows.Media.Brushes.White, Width = 390, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize };
            panel.Children.Add(new TextBlock { Text = PieceCount.Text + "    /    ₹" + BillingTotal.Text, FontSize = 15 });
            panel.Children.Add(new TextBlock { Text = L("Final bill amount (₹)", "अंतिम बिल राशि (₹)"), Margin = new Thickness(0,16,0,4) });
            var amount = new TextBox { Text = total.ToString("0.00", CultureInfo.InvariantCulture), FontSize = 24, MaxLength = 15 };
            panel.Children.Add(amount);
            var methods = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0,16,0,10) };
            var cash = new RadioButton { Content = L("Cash", "नकद"), IsChecked = BillingPaymentMethod.SelectedIndex == 0, FontSize = 17 };
            var upi = new RadioButton { Content = "UPI", IsChecked = BillingPaymentMethod.SelectedIndex == 1, FontSize = 17, Margin = new Thickness(32,0,0,0) };
            methods.Children.Add(cash); methods.Children.Add(upi); panel.Children.Add(methods);
            var error = new TextBlock { Foreground = System.Windows.Media.Brushes.Firebrick, TextWrapping = TextWrapping.Wrap };
            panel.Children.Add(error);
            var ok = new Button { Content = L("Save bill  •  Enter", "बिल सहेजें  •  Enter"), IsDefault = true, Padding = new Thickness(12,9,12,9),
                Background = System.Windows.Media.Brushes.RoyalBlue, Foreground = System.Windows.Media.Brushes.White };
            var cancel = new Button { Content = L("Cancel", "रद्द करें"), IsCancel = true, Padding = new Thickness(12,6,12,6) };
            panel.Children.Add(ok); panel.Children.Add(cancel);
            popup.Loaded += delegate { amount.Focus(); amount.SelectAll(); };
            popup.PreviewKeyDown += delegate(object o, KeyEventArgs key) { if (key.Key == Key.Enter && key.IsRepeat) key.Handled = true; };
            ok.Click += delegate {
                try
                {
                    decimal final = QuickPrice(amount.Text, "final bill amount");
                    if (final <= 0) throw new ArgumentException(L("Enter a positive amount.", "शून्य से अधिक राशि दर्ज करें।"));
                    if (final > total && MessageBox.Show(popup, L("Save above the cart total?", "बिल से अधिक राशि सहेजें?"),
                        popup.Title, MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                    BillingPaymentMethod.SelectedIndex = upi.IsChecked == true ? 1 : 0;
                    SaveSale(final);
                    if (_cartRows.Count == 0) popup.DialogResult = true;
                    else error.Text = BillingStatus.Text;
                }
                catch (Exception ex) { error.Text = ex.Message; }
            };
            popup.ShowDialog();
            BillingBarcode.Focus();
        }

        private void CompleteSale_Click(object sender, RoutedEventArgs e) { SaveSale(null); }

        private void SaveSale(decimal? finalTotal)
        {
            try
            {
                if (_currentSession == null || _billing == null)
                    throw new UnauthorizedAccessException("Sign in before completing a sale.");
                BillingCartGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                BillingCartGrid.CommitEdit(DataGridEditingUnit.Row, true);
                if (_cartRows.Count == 0) throw new InvalidOperationException("Scan at least one product before completing the sale.");

                var lines = new List<SaleLineDraft>();
                foreach (var row in _cartRows)
                {
                    int quantity;
                    decimal price;
                    if (!Int32.TryParse(String.IsNullOrWhiteSpace(row.Quantity)?"1":row.Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantity) || quantity < 1)
                        throw new ArgumentException("Each cart quantity must be a positive whole number.");
                    if (!Decimal.TryParse(row.FinalUnitPrice, NumberStyles.Number, CultureInfo.CurrentCulture, out price) || price <= 0)
                        throw new ArgumentException("Each final selling price must be greater than zero.");
                    lines.Add(new SaleLineDraft { Barcode = row.Barcode, Quantity = quantity, FinalUnitPrice = price });
                }

                if (String.IsNullOrEmpty(_saleRequestId)) _saleRequestId = Guid.NewGuid().ToString("N");
                var payment = BillingPaymentMethod.SelectedIndex == 1 ? PaymentMethod.Upi : PaymentMethod.Cash;
                var sale = _billing.CompleteSale(_currentSession.Token, new SaleDraft { RequestId = _saleRequestId, PaymentMethod = payment, Lines = lines, FinalTotal = finalTotal });
                CompletedBillStatus.Text = "Sale saved locally. Bill " + sale.BillNumber + " — " + sale.Total.ToString("0.00", CultureInfo.CurrentCulture) + " — " + sale.PaymentLabel + ".";
                BillingStatus.Text = "Ready for the next item.";
                _cartRows.Clear();
                _saleRequestId = null;
                RefreshSalesHistory();
                RefreshStockAlert();
                RefreshSyncStatus();
                BillingBarcode.Focus();
            }
            catch (Exception ex)
            {
                BillingStatus.Text = "Sale was not confirmed. " + ex.Message + " The cart is available for correction or retry.";
            }
        }

        private void RefreshSalesHistory_Click(object sender, RoutedEventArgs e)
        {
            _salesHistoryPage = 1;
            RefreshSalesHistory();
        }

        private void PreviousSalesPage_Click(object sender, RoutedEventArgs e)
        {
            if (_salesHistoryPage > 1) { _salesHistoryPage--; RefreshSalesHistory(); }
        }

        private void NextSalesPage_Click(object sender, RoutedEventArgs e)
        {
            if ((long)_salesHistoryPage * SalesHistoryPageSize < _salesHistoryTotal) { _salesHistoryPage++; RefreshSalesHistory(); }
        }

        private void RefreshSalesHistory()
        {
            if (_currentSession == null || _billing == null) return;
            try
            {
                var page = _billing.GetRecentSales(_currentSession.Token, _salesHistoryPage, SalesHistoryPageSize);
                _salesHistoryTotal = _billing.GetSalesCount(_currentSession.Token);
                if (page.Count == 0 && _salesHistoryPage > 1)
                {
                    _salesHistoryPage--;
                    page = _billing.GetRecentSales(_currentSession.Token, _salesHistoryPage, SalesHistoryPageSize);
                }
                SalesHistoryGrid.ItemsSource = page;
                var lastPage = Math.Max(1, (int)Math.Ceiling((double)_salesHistoryTotal / SalesHistoryPageSize));
                SalesHistoryPageStatus.Text = "Page " + _salesHistoryPage.ToString(CultureInfo.CurrentCulture) + " of " + lastPage.ToString(CultureInfo.CurrentCulture) + " — " + _salesHistoryTotal.ToString(CultureInfo.CurrentCulture) + " bills";
            }
            catch (Exception ex)
            {
                BillingStatus.Text = "Could not load bill history. " + ex.Message;
            }
        }

        private void RefreshSyncStatus()
        {
            try
            {
                if (_outbox == null) return;
                var pending = _outbox.GetPendingCount();
                SyncStatus.Text = pending == 0
                    ? "No local changes waiting to sync."
                    : pending.ToString(CultureInfo.CurrentCulture) + (pending == 1 ? " change" : " changes") + " saved locally and waiting to sync.";
            }
            catch (Exception ex)
            {
                SyncStatus.Text = "Cloud sync status is unavailable; local sales remain saved. " + ex.Message;
            }
        }

        private void SalesHistoryGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if(SaleDetailsStatus==null)return;
            var details=new List<string>();
            decimal sum=0;
            foreach(SaleRecord sale in SalesHistoryGrid.SelectedItems){
                sum+=sale.Total;
                details.Add(sale.BillNumber+"   •   "+sale.CashierName+"   •   "+sale.PaymentLabel+"   •   ₹"+sale.Total.ToString("0.##"));
                foreach(var line in sale.Lines)
                    details.Add("    "+line.ProductName+"  "+line.Size+" / "+line.Colour+"    "+line.Quantity+" × ₹"+line.UnitSellingPrice.ToString("0.##")+"   =   ₹"+line.LineTotal.ToString("0.##"));
                if(sale.GrossProfit.HasValue)details.Add("Gross profit ₹"+sale.GrossProfit.Value.ToString("0.##"));
            }
            if(SalesHistoryGrid.SelectedItems.Count>1)details.Insert(0,SalesHistoryGrid.SelectedItems.Count+" bills selected   •   ₹"+sum.ToString("0.##"));
            SaleDetailsStatus.Text=String.Join("\n",details);
        }

        private void AddVariant_Click(object sender, RoutedEventArgs e)
        {
            _variantRows.Add(new VariantRow());
            ProductVariantsGrid.SelectedItem = _variantRows[_variantRows.Count - 1];
            ProductVariantsGrid.ScrollIntoView(ProductVariantsGrid.SelectedItem);
        }

        private void RemoveVariant_Click(object sender, RoutedEventArgs e)
        {
            var selected = ProductVariantsGrid.SelectedItem as VariantRow;
            if (selected == null || _variantRows.Count <= 1)
            {
                InventoryStatus.Text = "Keep at least one variant row and select a row to remove.";
                return;
            }
            _variantRows.Remove(selected);
            InventoryStatus.Text = String.Empty;
        }

        private void CreateProduct_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                ProductVariantsGrid.CommitEdit(DataGridEditingUnit.Cell, true);
                ProductVariantsGrid.CommitEdit(DataGridEditingUnit.Row, true);
                int threshold;
                if (!Int32.TryParse(LowStockThreshold.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out threshold))
                    throw new ArgumentException("Low-stock threshold must be a whole number.");

                var variants = new List<VariantDraft>();
                foreach (var row in _variantRows)
                {
                    int quantity;
                    if (!Int32.TryParse(String.IsNullOrWhiteSpace(row.Quantity)?"1":row.Quantity, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantity))
                        throw new ArgumentException("Every variant quantity must be a whole number.");
                    decimal cost = ParseMoney(row.CostPrice, "Cost price");
                    if(cost<=0) throw new ArgumentException("Enter a cost price above zero.");
                    variants.Add(new VariantDraft
                    {
                        Size = String.IsNullOrWhiteSpace(row.Size)?"NA":row.Size,
                        Colour = String.IsNullOrWhiteSpace(row.Colour)?"NA":row.Colour,
                        InitialQuantity = quantity,
                        CostPrice = cost,
                        SellingPrice = ParseMoney(row.SellingPrice, "Selling price")
                    });
                }

                var created = _products.CreateProduct(_currentSession.Token, new ProductDraft
                {
                    Name = ProductName.Text,
                    Description = ProductDescription.Text,
                    Category = ProductCategory.Text,
                    LowStockThreshold = threshold
                }, variants);

                var barcodes = new List<string>();
                foreach (var item in created)
                    barcodes.Add(item.Size + " / " + item.Colour + ": " + item.Barcode);
                CreatedBarcodes.Text = String.Join(Environment.NewLine, barcodes.ToArray());
                StockList_Click(this, e);
                InventoryStatus.Text = "Product and opening stock saved.";
                ProductName.Clear();
                ProductDescription.Clear();
                ProductCategory.Clear();
                LowStockThreshold.Text = "2";
                _variantRows.Clear();
                _variantRows.Add(new VariantRow());
                _inventoryPage = 1;
                _lowStockView = false;
                LoadInventoryPage();
            }
            catch (Exception ex)
            {
                InventoryStatus.Text = ex.Message;
            }
        }

        private void SearchInventory_Click(object sender, RoutedEventArgs e)
        {
            _inventoryPage = 1;
            _lowStockView = false;
            LoadInventoryPage();
        }

        private void LowStock_Click(object sender, RoutedEventArgs e)
        {
            _inventoryPage = 1;
            StockColumns(false);
            _lowStockView = true;
            StockList_Click(sender,e);
            LoadInventoryPage();
        }

        private void PreviousInventoryPage_Click(object sender, RoutedEventArgs e)
        {
            if (_inventoryPage > 1)
            {
                _inventoryPage--;
                LoadInventoryPage();
            }
        }

        private void NextInventoryPage_Click(object sender, RoutedEventArgs e)
        {
            if ((long)_inventoryPage * InventoryPageSize < _inventoryTotal)
            {
                _inventoryPage++;
                LoadInventoryPage();
            }
        }

        private void ArchiveSelected_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                var selected = InventoryGrid.SelectedItem as InventoryItem;
                if (selected == null)
                    throw new InvalidOperationException("Select a product variant to archive its product.");
                if(InventoryGrid.SelectedItems.Count!=1) throw new InvalidOperationException("Select one item to archive.");
                if(MessageBox.Show(this,selected.Name+L(" — archive all sizes and colours of this product?"," — इस सामान के सभी साइज़ और रंग हटाएँ?"),"Archive",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
                _products.ArchiveProduct(_currentSession.Token, selected.ProductId);
                InventoryStatus.Text = "Product archived. Its stock and history remain in the database.";
                LoadInventoryPage();
            }
            catch (Exception ex)
            {
                InventoryStatus.Text = ex.Message;
            }
        }

        private void PreviewLabels_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var items = RequireSelectedLabelItems();
                var count = ParseLabelCount();
                var document = LabelPrintService.CreateDocument(items, count, IncludeCostCodeCheckBox.IsChecked == true);
                var viewer = new DocumentViewer { Document = document };
                var preview = new Window
                {
                    Title = "Barcode label preview — " + items.Count.ToString(CultureInfo.CurrentCulture) + " variant(s)",
                    Width = 850,
                    Height = 620,
                    MinWidth = 640,
                    MinHeight = 480,
                    Owner = this,
                    Content = viewer
                };
                LabelPrinterStatus.Text = "Preview uses " + LabelPrintService.StockDescription + ". Confirm driver stock size and alignment with a test label.";
                preview.ShowDialog();
            }
            catch (Exception ex)
            {
                LabelPrinterStatus.Text = "Label preview failed. " + ex.Message;
            }
        }

        private async void Te244_Click(object sender, RoutedEventArgs e)
        {
            var session = _currentSession;
            if (session == null || session.Role != UserRole.Admin || !Te244Button.IsEnabled) return;
            Te244Button.IsEnabled = false;
            try
            {
                var items = RequireSelectedLabelItems();
                int count = ParseLabelCount();
                bool cost = IncludeCostCodeCheckBox.IsChecked == true;
                var document = LabelPrintService.CreateDocument(items, count, cost);
                string summary = (items.Count * count) + " labels on " + document.Pages.Count +
                    " rows. 38 × 25 mm, 3 mm gaps. Cost code " + (cost ? "on" : "off") + ".";
                if (MessageBox.Show(this, summary, "Print on TSC TE244?", MessageBoxButton.YesNo,
                    MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                var rows = new List<byte[]>();
                foreach (PageContent page in document.Pages)
                {
                    rows.Add(LabelPrintService.EncodeTe244Row(page.Child));
                    if (rows.Count % 8 == 0) await Dispatcher.Yield(DispatcherPriority.Background);
                    if (_currentSession != session) return;
                }
                using (var server = new LocalPrintServer())
                using (var queue = server.GetPrintQueue("TSC TE244"))
                {
                    queue.Refresh();
                    if (queue.QueueDriver.Name != "TSC TE244" || !queue.QueuePort.Name.StartsWith("USB", StringComparison.OrdinalIgnoreCase)
                        || queue.IsOffline || queue.IsPaused || queue.IsInError || queue.IsOutOfPaper)
                        throw new InvalidOperationException("Check the TSC TE244 USB driver and printer status.");
                }
                LabelPrinterStatus.Text = "Sending labels to TSC TE244…";
                int job = await Task.Run(() => LabelPrintService.SubmitTe244(rows));
                if (_currentSession == session) LabelPrinterStatus.Text = "TE244 job " + job + " submitted. " + summary;
            }
            catch (Exception error)
            {
                if (_currentSession == session) LabelPrinterStatus.Text = "Check the print queue before retrying. " + error.Message;
            }
            finally { Te244Button.IsEnabled = true; }
        }

        private void PrintLabels_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var items = RequireSelectedLabelItems();
                var count = ParseLabelCount();
                var document = LabelPrintService.CreateDocument(items, count, IncludeCostCodeCheckBox.IsChecked == true);
                var dialog = new PrintDialog();
                if (dialog.ShowDialog() != true)
                {
                    LabelPrinterStatus.Text = "Printing cancelled.";
                    return;
                }

                if (dialog.PrintQueue == null)
                    throw new InvalidOperationException("No printer was selected.");
                dialog.PrintQueue.Refresh();
                if (dialog.PrintQueue.IsOffline)
                    throw new InvalidOperationException("The selected printer is offline. Check its power, cable and driver queue.");

                var ticket = dialog.PrintTicket;
                var media = ticket == null ? null : ticket.PageMediaSize;
                var landscape = ticket != null && (ticket.PageOrientation == PageOrientation.Landscape ||
                    ticket.PageOrientation == PageOrientation.ReverseLandscape);
                var warning = LabelPrintService.MediaWarning(media == null ? null : media.Width,
                    media == null ? null : media.Height, landscape, ticket == null ? null : ticket.PageScalingFactor,
                    ticket == null ? null : ticket.PagesPerSheet);
                if (warning != null && MessageBox.Show(this, warning, "Check label paper", MessageBoxButton.YesNo,
                    MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
                {
                    LabelPrinterStatus.Text = "No labels sent. Check the printer preferences and try again.";
                    return;
                }
                dialog.PrintDocument(document.DocumentPaginator, "Garment Manager barcode labels");
                LabelPrinterStatus.Text = "Print job sent to " + dialog.PrintQueue.Name + ". Confirm the label size, barcode scan and alignment on the physical printer.";
            }
            catch (Exception ex)
            {
                LabelPrinterStatus.Text = "Print request failed. No physical print is confirmed. " + ex.Message;
            }
        }

        private void DetectPrinters_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var names = new List<string>();
                using (var server = new LocalPrintServer())
                {
                    foreach (var queue in server.GetPrintQueues())
                    {
                        queue.Refresh();
                        names.Add(queue.Name + (queue.IsOffline ? " (offline)" : " (available)"));
                        queue.Dispose();
                    }
                }
                LabelPrinterStatus.Text = names.Count == 0 ? "No printer queues were found. Install a Windows printer driver first." : "Printer queues: " + String.Join("; ", names.ToArray());
            }
            catch (Exception ex)
            {
                LabelPrinterStatus.Text = "Could not inspect Windows printer queues. " + ex.Message;
            }
        }

        private void ScannerTestBarcode_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter)
                return;
            e.Handled = true;
            CheckScannerBarcode();
        }

        private void CheckScannerBarcode_Click(object sender, RoutedEventArgs e)
        {
            CheckScannerBarcode();
        }

        private void CheckScannerBarcode()
        {
            try
            {
                RequireAdminForInventory();
                var barcode = (ScannerTestBarcode.Text ?? String.Empty).Trim();
                if (barcode.Length == 0)
                {
                    ScannerTestStatus.Text = "Enter or scan a barcode first.";
                    return;
                }

                if (String.Equals(_lastScannerTestBarcode, barcode, StringComparison.OrdinalIgnoreCase))
                    _sameBarcodeScanCount++;
                else
                    _sameBarcodeScanCount = 1;
                _lastScannerTestBarcode = barcode;

                var item = _products.FindByBarcode(_currentSession.Token, barcode);
                if (item == null)
                    ScannerTestStatus.Text = "Unknown barcode: " + barcode + ". Scan count: " + _sameBarcodeScanCount.ToString(CultureInfo.CurrentCulture) + ".";
                else
                    ScannerTestStatus.Text = "Found " + item.Name + " — " + item.Size + " / " + item.Colour + ". Price: " + item.SellingPrice.ToString("0.00", CultureInfo.CurrentCulture) + ". Scan count: " + _sameBarcodeScanCount.ToString(CultureInfo.CurrentCulture) + ".";
                ScannerTestBarcode.Clear();
                ScannerTestBarcode.Focus();
            }
            catch (Exception ex)
            {
                ScannerTestStatus.Text = "Barcode check failed. " + ex.Message;
            }
        }

        private IList<InventoryItem> RequireSelectedLabelItems()
        {
            RequireAdminForInventory();
            var selected = new List<InventoryItem>();
            foreach (var entry in InventoryGrid.SelectedItems)
            {
                var item = entry as InventoryItem;
                if (item == null)
                    throw new InvalidOperationException("Select product variants in the inventory list first.");
                if (item.IsArchived)
                    throw new InvalidOperationException("Archived product variants cannot be printed.");
                selected.Add(item);
            }
            if (selected.Count == 0)
                throw new InvalidOperationException("Select one or more product variants in the inventory list first.");
            if (ManualCopies.IsChecked == true) return selected;
            var labels = new List<InventoryItem>();
            foreach (var item in selected)
            {
                if (item.Received < 1) throw new InvalidOperationException("No delivery for " + item.Name + ". Set copies manually.");
                if (item.Received > 2000 - labels.Count) throw new InvalidOperationException("Select up to 2,000 labels at once.");
                for (int i = 0; i < item.Received; i++) labels.Add(item);
            }
            return labels;
        }

        private void CopiesChanged(object sender,RoutedEventArgs e){ LabelSelectionChanged(null,null); }

        private void LabelSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (LabelSummary == null) return;
            long n = 0;
            foreach (InventoryItem item in InventoryGrid.SelectedItems) n += item.Received;
            if(ManualCopies!=null && ManualCopies.IsChecked==true && LabelCountText!=null){
                int copies;
                if(!Int32.TryParse(LabelCountText.Text,out copies) || copies<1 || copies>500){LabelSummary.Text="Check copies (1–500)";return;}
                n=InventoryGrid.SelectedItems.Count*copies;
            }
            LabelSummary.Text = InventoryGrid.SelectedItems.Count == 0 ? L("Select rows to print.","प्रिंट के लिए चुनें।") :
                InventoryGrid.SelectedItems.Count + L(" selected   /   "," चुने   /   ") + n + L(" labels"," लेबल");
        }

        private int ParseLabelCount()
        {
            if (ManualCopies.IsChecked != true) return 1;
            int count;
            if (!Int32.TryParse(LabelCountText.Text, NumberStyles.None, CultureInfo.CurrentCulture, out count) || count < 1 || count > 500)
                throw new ArgumentException("Copies per selected variant must be a whole number from 1 to 500.");
            return count;
        }

        private void ApplyStockAdjustment_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                int quantityDelta;
                if (!Int32.TryParse(AdjustmentQuantity.Text, NumberStyles.Integer, CultureInfo.CurrentCulture, out quantityDelta))
                    throw new ArgumentException("Quantity change must be a whole number.");
                decimal? cost = null;
                if (!String.IsNullOrWhiteSpace(AdjustmentCost.Text))
                    cost = ParseMoney(AdjustmentCost.Text, "Unit cost");
                var balance = _products.AdjustStock(_currentSession.Token, AdjustmentBarcode.Text, quantityDelta, AdjustmentReason.Text, cost);
                InventoryStatus.Text = "Stock saved. New balance: " + balance.ToString(CultureInfo.CurrentCulture) + ".";
                AdjustmentQuantity.Clear();
                AdjustmentReason.Clear();
                AdjustmentCost.Clear();
                _lowStockView = false;
                LoadInventoryPage();
            }
            catch (Exception ex)
            {
                InventoryStatus.Text = ex.Message;
            }
        }

        private void SaveTemplate_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                _products.SaveTemplate(_currentSession.Token, ProductName.Text, ProductDescription.Text, ProductCategory.Text);
                InventoryStatus.Text = "Product description template saved.";
            }
            catch (Exception ex)
            {
                InventoryStatus.Text = ex.Message;
            }
        }

        private void SearchTemplates_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                RequireAdminForInventory();
                ProductTemplatesGrid.ItemsSource = _products.SearchTemplates(_currentSession.Token, TemplateSearchText.Text);
            }
            catch (Exception ex)
            {
                InventoryStatus.Text = ex.Message;
            }
        }

        private void SelectTemplate_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            var selected = ProductTemplatesGrid.SelectedItem as ProductTemplate;
            if (selected == null)
                return;
            ProductName.Text = selected.Name;
            ProductDescription.Text = selected.Description;
            ProductCategory.Text = selected.Category;
            InventoryStatus.Text = "Template loaded. Add size/colour variants and quantities before saving the product.";
        }

        private void LoadInventoryPage()
        {
            if (_products == null || _currentSession == null || _currentSession.Role != UserRole.Admin)
                return;
            try
            {
                var page = _stockHistory ? _products.Additions(_currentSession.Token,InventorySearchText.Text,_inventoryPage,InventoryPageSize) : _lowStockView
                    ? _products.GetLowStock(_currentSession.Token, _inventoryPage, InventoryPageSize)
                    : _products.Search(_currentSession.Token, InventorySearchText.Text, _inventoryPage, InventoryPageSize, IncludeArchivedCheckBox.IsChecked == true, StockFilter.SelectedIndex);
                InventoryGrid.ItemsSource = page.Items;
                RefreshStockAlert();
                _inventoryTotal = page.TotalItems;
                StockPages.Visibility = _inventoryTotal>InventoryPageSize ? Visibility.Visible : Visibility.Collapsed;
                var view = _stockHistory ? "History" : _lowStockView ? "Low stock" : "Inventory";
                InventoryPageStatus.Text = view + " — page " + page.Page.ToString(CultureInfo.CurrentCulture) + ", " + page.TotalItems.ToString(CultureInfo.CurrentCulture) + " variants.";
            }
            catch (Exception ex)
            {
                InventoryStatus.Text = ex.Message;
            }
        }

        private void RequireAdminForInventory()
        {
            if (_currentSession == null)
                throw new UnauthorizedAccessException("A signed-in administrator is required.");
            PermissionPolicy.Require(_currentSession.Role, Permission.ManageInventory);
        }

        private static decimal ParseMoney(string value, string label)
        {
            decimal amount;
            if (!Decimal.TryParse(value, NumberStyles.Number, CultureInfo.CurrentCulture, out amount) &&
                !Decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out amount))
                throw new ArgumentException(label + " must be a valid number.");
            return amount;
        }

        private void Logout_Click(object sender, RoutedEventArgs e)
        {
            if (_currentSession != null)
                _authentication.Logout(_currentSession.Token);
            if (_cartRows != null) _cartRows.Clear();
            if (SalesHistoryGrid != null) SalesHistoryGrid.ItemsSource = null;
            if (BillingStatus != null) BillingStatus.Text = String.Empty;
            if (CompletedBillStatus != null) CompletedBillStatus.Text = String.Empty;
            if (SaleDetailsStatus != null) SaleDetailsStatus.Text = String.Empty;
            if (ReturnStatus != null) ReturnStatus.Text = String.Empty;
            if (ReturnableLinesGrid != null) ReturnableLinesGrid.ItemsSource = null;
            if (ReturnHistoryGrid != null) ReturnHistoryGrid.ItemsSource = null;
            if (TopProductsGrid != null) TopProductsGrid.ItemsSource = null;
            if (CategoriesGrid != null) CategoriesGrid.ItemsSource = null;
            if (TrendsGrid != null) TrendsGrid.ItemsSource = null;
            if(ReportBody!=null){ ReportBody.Visibility=ReportTables.Visibility=TrendChart.Visibility=ExpenseForm.Visibility=Visibility.Collapsed; _reportTab=0; }
            if (ReportLowStockGrid != null) ReportLowStockGrid.ItemsSource = null;
            if (ExpenseCategoriesGrid != null) ExpenseCategoriesGrid.ItemsSource = null;
            if (EmployeesGrid != null) EmployeesGrid.ItemsSource = null;
            if (EmployeeLedgerGrid != null) EmployeeLedgerGrid.ItemsSource = null;
            if (AttendanceGrid != null) AttendanceGrid.ItemsSource = null;
            if (ReturnReversalPanel != null) ReturnReversalPanel.Visibility = Visibility.Collapsed;
            if (_exchangeRows != null) _exchangeRows.Clear();
            _saleRequestId = null;
            _salesHistoryPage = 1;
            _salesHistoryTotal = 0;
            ResetQuickEntry();
            _invoice.Clear();
            InvoiceRef.Clear();
            _imageRequest++;
            _currentSession = null;
            HomePanel.Visibility = Visibility.Collapsed;
            InventoryPanel.Visibility = Visibility.Collapsed;
            BillingPanel.Visibility = Visibility.Collapsed;
            ReturnsPanel.Visibility = Visibility.Collapsed;
            AnalyticsPanel.Visibility = Visibility.Collapsed;
            EmployeesPanel.Visibility = Visibility.Collapsed;
            HomeNav.Visibility = Visibility.Collapsed;
            BillingNav.Visibility = Visibility.Collapsed;
            ReturnsNav.Visibility = Visibility.Collapsed;
            StockAlert.Visibility=Visibility.Collapsed;
            DayBills.ItemsSource=null;
            _loadedBill=null;
            AnalyticsNav.Visibility = Visibility.Collapsed;
            EmployeesNav.Visibility = Visibility.Collapsed;
            ProductsNav.Visibility = Visibility.Collapsed;
            SignOutNav.Visibility = Visibility.Collapsed;
            AdminToolsPanel.Visibility = Visibility.Collapsed;
            CashierUsername.Clear();
            CashierDisplayName.Clear();
            CashierPassword.Clear();
            CashierPasswordConfirm.Clear();
            CashierPin.Clear();
            LoginPassword.Clear();
            LoginPin.Clear();
            HomePanel.Visibility = Visibility.Collapsed;
            AccountHeader.Text = "Shop access";
            AdminToday.Visibility = Visibility.Collapsed;
            TodaySales.Text = TodayBills.Text = TodayExpenses.Text = String.Empty;
            LoginPanel.Visibility = Visibility.Visible;
            RefreshAccounts();
            LoginStatus.Text = "Signed out.";
        }
    }

    public sealed class VariantRow
    {
        public string Size { get; set; }
        public string Colour { get; set; }
        public string Quantity { get; set; }
        public string CostPrice { get; set; }
        public string SellingPrice { get; set; }

        internal VariantRow()
        {
            Size = String.Empty;
            Colour = String.Empty;
            Quantity = "0";
            CostPrice = String.Empty;
            SellingPrice = "0";
        }
    }
}
