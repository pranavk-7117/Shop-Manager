using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Web.Script.Serialization;
using GarmentManager.Data;
using GarmentManager.Billing;
using GarmentManager.Analytics;
using GarmentManager.Employees;
using GarmentManager.Inventory;
using GarmentManager.Printing;
using GarmentManager.Security;
using GarmentManager.Sync;

namespace GarmentManager.DatabaseSmokeTest
{
    internal static class Program
    {
        [STAThread]
        private static int Main()
        {
            var directory = Path.Combine(Path.GetTempPath(), "GarmentManager.DbSmokeTest", Guid.NewGuid().ToString("N"));
            var databasePath = Path.Combine(directory, "isolated.sqlite");
            try
            {
                Directory.CreateDirectory(directory);
                var previousTestDataDirectory = Environment.GetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR");
                var configuredTestDataDirectory = Path.Combine(directory, "application-data");
                try
                {
                    Environment.SetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR", configuredTestDataDirectory);
                    DatabaseInitializer.Initialize();
                    Assert(File.Exists(DatabaseInitializer.DefaultDatabasePath) && DatabaseInitializer.DefaultDatabasePath.StartsWith(configuredTestDataDirectory, StringComparison.OrdinalIgnoreCase), "debug application data override initializes an isolated database");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR", previousTestDataDirectory);
                }
                try
                {
                    Environment.SetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR", null);
                    Throws<InvalidOperationException>(delegate { var unused = DatabaseInitializer.DefaultDatabasePath; }, "test build refuses to fall back to the shop database without an isolated test directory");
                    Assert(AppLogger.ResolveLogDirectory() == null, "test build refuses to fall back to ProgramData for logs without an isolated test directory");
                }
                finally
                {
                    Environment.SetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR", previousTestDataDirectory);
                }
                DatabaseInitializer.InitializeAt(databasePath);
                DatabaseInitializer.InitializeAt(databasePath);
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 1 AND length(checksum) = 64") == 1, "migration is recorded with checksum");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 3 AND name = 'sales_and_bill_sequences'") == 1, "sales migration is applied and checksummed");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 4 AND name = 'durable_sync_outbox' AND length(checksum) = 64") == 1, "durable sync outbox migration is applied and checksummed");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 5 AND name = 'returns_and_exchanges'") == 1 && QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 6 AND name = 'return_reversal_records'") == 1, "returns and reversal migrations are applied");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 7 AND name = 'business_expenses'") == 1, "business expense migration is applied");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 8 AND name = 'employees_attendance_and_payroll'") == 1, "employee and payroll migration is applied");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations WHERE version = 9 AND name = 'mobile_stock_command_receipts' AND length(checksum) = 64") == 1, "mobile stock command receipts migration is applied");

                var users = new UserService(databasePath);
                Assert(!users.HasAnyUsers(), "new database has no accounts");
                Throws<ArgumentException>(delegate { users.CreateInitialAdmin("ad", "Admin", "weak"); }, "invalid first-admin inputs are rejected");

                var admin = users.CreateInitialAdmin("admin", "Shop Admin", "Admin!Password123");
                Assert(admin.Role == UserRole.Admin && admin.IsActive, "initial account is an active admin");
                Assert(users.HasAnyUsers(), "account persists in SQLite");
                Throws<InvalidOperationException>(delegate { users.CreateInitialAdmin("second", "Second Admin", "Second!Password123"); }, "first-admin setup cannot be repeated");

                var auth = new AuthenticationService(databasePath);
                Assert(auth.LoginWithPassword("admin", "wrong-password") == null, "incorrect password is rejected");
                Assert(auth.LoginWithPassword("missing-user", "Admin!Password123") == null, "unknown account is rejected");
                Assert(auth.LoginWithPassword(" ADMIN ", "Admin!Password123") != null, "valid password login accepts case-insensitive username");
                var adminSession = auth.LoginWithPassword("admin", "Admin!Password123");
                Assert(adminSession != null && adminSession.ExpiresUtc > DateTime.UtcNow, "valid password creates an expiring session");
                Assert(auth.ValidateSession(adminSession.Token) != null, "session token validates");

                var cashier = users.CreateCashier(adminSession.Token, "cashier1", "Counter Cashier", "Cashier!Password123", "7391");
                Assert(cashier.Role == UserRole.Cashier, "admin can create a cashier");
                var cashierSession = auth.LoginWithPin("cashier1", "7390");
                Assert(cashierSession == null, "incorrect PIN is rejected");
                cashierSession = auth.LoginWithPin("cashier1", "7391");
                Assert(cashierSession != null && cashierSession.Role == UserRole.Cashier, "valid PIN creates a cashier session");
                Assert(auth.LoginWithPassword("cashier1", "Cashier!Password123") != null, "cashier can also use password login");

                Assert(PermissionPolicy.Can(UserRole.Admin, Permission.ViewCost), "admin can view cost");
                Assert(PermissionPolicy.Can(UserRole.Admin, Permission.ViewProfit), "admin can view profit");
                Assert(PermissionPolicy.Can(UserRole.Admin, Permission.ManageUsers), "admin can manage users");
                Assert(PermissionPolicy.Can(UserRole.Cashier, Permission.CompleteSale), "cashier can complete sales");
                Assert(!PermissionPolicy.Can(UserRole.Cashier, Permission.ViewCost), "cashier cannot view cost");
                Assert(!PermissionPolicy.Can(UserRole.Cashier, Permission.ViewProfit), "cashier cannot view profit");
                Assert(!PermissionPolicy.Can(UserRole.Cashier, Permission.ManageInventory), "cashier cannot manage inventory");
                Throws<UnauthorizedAccessException>(delegate { PermissionPolicy.Require(UserRole.Cashier, Permission.ViewCost); }, "forbidden permission throws");
                Throws<UnauthorizedAccessException>(delegate { users.CreateCashier(cashierSession.Token, "cashier2", "Second Cashier", "Second!Password123", "8392"); }, "cashier cannot create users");
                Throws<ArgumentException>(delegate { users.CreateCashier(adminSession.Token, "cashier2", "Second Cashier", "Second!Password123", "12x4"); }, "non-numeric PIN is rejected");

                var passwordHash = QueryText(databasePath, "SELECT password_hash FROM users WHERE username = 'admin'");
                Assert(passwordHash.StartsWith("pbkdf2-sha256$150000$", StringComparison.Ordinal), "password is stored as a salted PBKDF2 hash");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM auth_sessions WHERE length(token_hash) = 32") >= 3, "only fixed-length token hashes are persisted");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM audit_events WHERE action = 'login_failed'") == 3, "failed authentication attempts are audited");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM audit_events WHERE action = 'cashier_created'") == 1, "user creation is audited");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM audit_events WHERE details <> '{}' AND details LIKE '%Password%'") == 0, "audit records do not contain credentials");

                for (var attempt = 0; attempt < 5; attempt++)
                    Assert(auth.LoginWithPin("cashier1", "0000") == null, "incorrect PIN attempt " + (attempt + 1) + " is rejected");
                Assert(auth.LoginWithPin("cashier1", "7391") == null, "account is locked after five failed PIN attempts");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM audit_events WHERE action = 'login_throttled'") == 1, "locked sign-in attempt is audited");
                using (var connection = DatabaseInitializer.CreateConnection(databasePath))
                {
                    connection.Open();
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "UPDATE login_throttles SET locked_until_utc = @expired WHERE username_key = 'cashier1'";
                        command.Parameters.AddWithValue("@expired", DateTime.UtcNow.AddMinutes(-1).ToString("o", CultureInfo.InvariantCulture));
                        command.ExecuteNonQuery();
                    }
                }
                Assert(auth.LoginWithPin("cashier1", "7391") != null, "valid PIN works after the lockout expires");

                var products = new ProductService(databasePath);
                var variantDrafts = new List<VariantDraft>
                {
                    new VariantDraft { Size = "S", Colour = "Red", InitialQuantity = 5, CostPrice = 250m, SellingPrice = 499m },
                    new VariantDraft { Size = "M", Colour = "Red", InitialQuantity = 2, CostPrice = 260m, SellingPrice = 499m },
                    new VariantDraft { Size = "L", Colour = "Blue", InitialQuantity = 0, CostPrice = 270m, SellingPrice = 529m },
                    new VariantDraft { Size = "XL", Colour = "Blue", InitialQuantity = 1, CostPrice = 280m, SellingPrice = 549m }
                };
                var createdVariants = products.CreateProduct(adminSession.Token, new ProductDraft
                {
                    Name = "Classic T-Shirt", Description = "Basic cotton tee", Category = "T-Shirts", LowStockThreshold = 2
                }, variantDrafts);
                Assert(createdVariants.Count == 4, "product is created with four size/colour variants");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'product_snapshot' AND synced_utc IS NULL") == 4, "product variants enqueue transactionally scoped inventory snapshots");
                var barcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var variant in createdVariants)
                Assert(variant.Barcode.Length == 8 && variant.Barcode[0] == 'G' && barcodes.Add(variant.Barcode), "variant gets a unique compact Code 39 barcode: " + variant.Barcode);
                Assert(createdVariants[0].Quantity == 5 && createdVariants[1].Quantity == 2 && createdVariants[2].Quantity == 0 && createdVariants[3].Quantity == 1, "variant opening stock remains independent");
                var adminProduct = products.FindByBarcode(adminSession.Token, createdVariants[0].Barcode);
                Assert(adminProduct != null && adminProduct.CostPrice == 250m && adminProduct.SellingPrice == 499m, "admin barcode lookup returns the saved product and cost");
                Assert(LabelPrintService.IsValidCode39(adminProduct.Barcode) && !LabelPrintService.IsValidCode39("BAD?CODE"), "Code 39 barcode validation accepts generated IDs and rejects unsupported characters");
                Assert(LabelPrintService.CreateCostCode(adminProduct.CostPrice) == "0125010" && LabelPrintService.CreateCostCode(100m) == "0110010" && LabelPrintService.CreateCostCode(100.25m) == "01100.2510" && LabelPrintService.CreateCostCode(null) == null, "label cost code wraps rupees in 01 and 10");
                Assert(LabelPrintService.StockDescription == "38 × 25 mm labels, 2-up with 3 mm center gap; 4,000 labels per roll; 1-inch core", "label stock profile matches the requested roll specification");
                var labelDocument = LabelPrintService.CreateDocument(adminProduct, 3, true);
                var paper = labelDocument.DocumentPaginator.PageSize;
                Assert(Math.Abs(paper.Width - LabelPrintService.PageWidth) < 0.1 && Math.Abs(paper.Height - LabelPrintService.LabelHeight) < 0.1,
                    "label paginator requests a 79 by 25 mm row, observed " + paper.ToString());
                Assert(LabelPrintService.MediaWarning(paper.Width, paper.Height, false, 100, 1) == null &&
                       LabelPrintService.MediaWarning(paper.Height, paper.Width, true, 100, 1) == null &&
                       LabelPrintService.MediaWarning(76 * 96.0 / 25.4, paper.Height, false, 100, 1) != null &&
                       LabelPrintService.MediaWarning(816, 1056, false, 100, 1) != null &&
                       LabelPrintService.MediaWarning(null, null, false, null, null) != null &&
                       LabelPrintService.MediaWarning(paper.Width, paper.Height, false, 80, 1) != null &&
                       LabelPrintService.MediaWarning(paper.Width, paper.Height, false, 100, 2) != null &&
                       LabelPrintService.MediaWarning(paper.Width, paper.Height, true, 100, 1) != null,
                       "driver media checks handle orientation, unknown size, scaling and extra pages per sheet");
                Assert(labelDocument.Pages.Count == 2, "label printer groups odd copy counts into two-up print rows");
                var labelPage = ((PageContent)labelDocument.Pages[0]).Child as FixedPage;
                Assert(labelPage != null && Math.Abs(labelPage.Width - LabelPrintService.PageWidth) < 0.1 && Math.Abs(labelPage.Height - LabelPrintService.LabelHeight) < 0.1 && labelPage.Children.Count == 2, "two-up label page dimensions match a pair of 38 by 25 mm labels");
                Assert(Math.Abs(FixedPage.GetLeft(labelPage.Children[1]) * 25.4 / 96 - 41) < 0.01 &&
                       Math.Abs(paper.Width * 25.4 / 96 - 79) < 0.01, "3 mm center gap separates two 38 mm columns");
                var singleLabelPage = ((PageContent)labelDocument.Pages[1]).Child as FixedPage;
                Assert(singleLabelPage != null && singleLabelPage.Children.Count == 1, "odd final label leaves the second slot blank");
                Throws<ArgumentOutOfRangeException>(delegate { LabelPrintService.CreateDocument(adminProduct, 0, false); }, "zero label count is rejected");
                var batchLabels = LabelPrintService.CreateDocument(new List<InventoryItem> { adminProduct, products.FindByBarcode(adminSession.Token, createdVariants[1].Barcode) }, 1, true);
                Assert(batchLabels.Pages.Count == 1 && ((FixedPage)((PageContent)batchLabels.Pages[0]).Child).Children.Count == 2, "selected variant batch prints one label for each variant on a shared two-up row");
                CheckLabelRaster();
                Throws<ArgumentException>(delegate { LabelPrintService.CreateDocument(new List<InventoryItem>(), 1, false); }, "empty label batch is rejected");
                var cashierProduct = products.FindByBarcode(cashierSession.Token, createdVariants[0].Barcode);
                Assert(cashierProduct != null && !cashierProduct.CostPrice.HasValue && cashierProduct.SellingPrice == 499m, "cashier barcode lookup never exposes cost");
                Assert(products.FindByBarcode(adminSession.Token, "UNKNOWN1") == null, "unknown barcode lookup returns no product");
                Assert(products.FindByBarcode(adminSession.Token, createdVariants[0].Barcode).VariantId == adminProduct.VariantId, "repeated barcode lookup resolves to the same inventory variant");
                Assert(products.Search(adminSession.Token, "red", 1, 1, false).TotalItems == 2, "inventory search matches colour and counts pagination results");
                Assert(products.Search(adminSession.Token, "cotton", 1, 10, false).Items.Count == 4, "inventory search includes previous product descriptions");
                Assert(products.GetLowStock(adminSession.Token, 1, 2).TotalItems == 3 && products.GetLowStock(adminSession.Token, 2, 2).Items.Count == 1, "low-stock results use each variant balance and support pagination");
                Throws<UnauthorizedAccessException>(delegate
                {
                    products.CreateProduct(cashierSession.Token, new ProductDraft { Name = "Blocked", Category = "Test", LowStockThreshold = 1 }, variantDrafts);
                }, "cashier cannot create products");
                Throws<UnauthorizedAccessException>(delegate { products.Search(cashierSession.Token, "", 1, 10, false); }, "cashier cannot search cost-bearing inventory");
                Throws<UnauthorizedAccessException>(delegate { products.GetLowStock(cashierSession.Token, 1, 10); }, "cashier cannot view cost-bearing low-stock results");
                Throws<UnauthorizedAccessException>(delegate { products.GetMovements(cashierSession.Token, createdVariants[0].Barcode); }, "cashier cannot view stock movement history");

                Assert(products.AdjustStock(adminSession.Token, createdVariants[0].Barcode, 3, "Received from supplier", 275m) == 8, "positive adjustment increases stock");
                Assert(products.AdjustStock(adminSession.Token, createdVariants[0].Barcode, -8, "Damaged stock", null) == 0, "negative adjustment decreases stock");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'stock_adjustment'") == 2 && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'product_snapshot' AND entity_id = '" + createdVariants[0].VariantId.ToString(CultureInfo.InvariantCulture) + "'") == 3, "each stock adjustment atomically queues its movement and updated inventory snapshot");
                Throws<InvalidOperationException>(delegate { products.AdjustStock(adminSession.Token, createdVariants[0].Barcode, -1, "Overdraw test", null); }, "stock cannot become negative");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'stock_adjustment'") == 2, "rejected stock adjustment does not create a cloud event");
                var mobileCommandId = Guid.NewGuid().ToString("D");
                var mobileApplied = products.ApplyMobileStockCommand(adminSession.Token, mobileCommandId, createdVariants[2].Barcode, 5, "Phone stock receipt");
                Assert(mobileApplied.Applied && products.FindByBarcode(adminSession.Token, createdVariants[2].Barcode).Quantity == 5, "mobile stock command updates local stock and movement ledger");
                var mobileRetry = products.ApplyMobileStockCommand(adminSession.Token, mobileCommandId, createdVariants[2].Barcode, 500, "Changed retry payload");
                Assert(mobileRetry.Applied && products.FindByBarcode(adminSession.Token, createdVariants[2].Barcode).Quantity == 5 && QueryLong(databasePath, "SELECT COUNT(*) FROM stock_movements WHERE event_id = 'mobile:" + Guid.Parse(mobileCommandId).ToString("N") + "'") == 1, "mobile stock command retry cannot apply twice");
                var rejectedCommandId = Guid.NewGuid().ToString("D");
                var rejectedCommand = products.ApplyMobileStockCommand(adminSession.Token, rejectedCommandId, createdVariants[2].Barcode, -6, "Overdraw from phone");
                var rejectedRetry = products.ApplyMobileStockCommand(adminSession.Token, rejectedCommandId, createdVariants[2].Barcode, -1, "Retry after correction");
                Assert(!rejectedCommand.Applied && !rejectedRetry.Applied && products.FindByBarcode(adminSession.Token, createdVariants[2].Barcode).Quantity == 5 && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_command_receipts WHERE event_id = '" + Guid.Parse(rejectedCommandId).ToString("N") + "' AND result = 'rejected'") == 1, "rejected mobile stock command stays auditable and cannot be changed by retry");
                var mobileProductId = Guid.NewGuid().ToString("D");
                var mobileProductDraft = new ProductDraft { Name = "Phone Reviewed Shirt", Description = "Blue cotton shirt", Category = "T-Shirts", LowStockThreshold = 2 };
                var mobileVariants = new List<VariantDraft>
                {
                    new VariantDraft { Size = "S", Colour = "Blue", InitialQuantity = 3, CostPrice = 300m, SellingPrice = 800m },
                    new VariantDraft { Size = "M", Colour = "Blue", InitialQuantity = 5, CostPrice = 300m, SellingPrice = 800m }
                };
                var mobileProductApplied = products.ApplyMobileProductCommand(adminSession.Token, mobileProductId, mobileProductDraft, mobileVariants);
                Assert(mobileProductApplied.Applied && QueryLong(databasePath, "SELECT COUNT(*) FROM products WHERE name = 'Phone Reviewed Shirt'") == 1 && QueryLong(databasePath, "SELECT COUNT(*) FROM product_variants WHERE product_id = (SELECT id FROM products WHERE name = 'Phone Reviewed Shirt')") == 2, "reviewed mobile product command creates one local product with two independent variants");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'product_snapshot' AND entity_id IN (SELECT CAST(id AS TEXT) FROM product_variants WHERE product_id = (SELECT id FROM products WHERE name = 'Phone Reviewed Shirt'))") == 2 && QueryLong(databasePath, "SELECT SUM(quantity_delta) FROM stock_movements WHERE variant_id IN (SELECT id FROM product_variants WHERE product_id = (SELECT id FROM products WHERE name = 'Phone Reviewed Shirt'))") == 8, "mobile product creation atomically records opening stock movements and cloud snapshots");
                var mobileProductRetry = products.ApplyMobileProductCommand(adminSession.Token, mobileProductId, new ProductDraft { Name = "Changed retry", Category = "Other" }, new List<VariantDraft> { new VariantDraft { Size = "One", Colour = "Green", SellingPrice = 1m } });
                Assert(mobileProductRetry.Applied && QueryLong(databasePath, "SELECT COUNT(*) FROM products WHERE name IN ('Phone Reviewed Shirt','Changed retry')") == 1, "mobile product creation retry returns its receipt without creating a second product");
                var rejectedProductId = Guid.NewGuid().ToString("D");
                var duplicateMobileVariants = new List<VariantDraft> { new VariantDraft { Size = "M", Colour = "Black", SellingPrice = 5m }, new VariantDraft { Size = "m", Colour = "black", SellingPrice = 6m } };
                var rejectedProduct = products.ApplyMobileProductCommand(adminSession.Token, rejectedProductId, new ProductDraft { Name = "Invalid mobile product", Category = "T-Shirts" }, duplicateMobileVariants);
                var rejectedProductRetry = products.ApplyMobileProductCommand(adminSession.Token, rejectedProductId, mobileProductDraft, mobileVariants);
                Assert(!rejectedProduct.Applied && !rejectedProductRetry.Applied && QueryLong(databasePath, "SELECT COUNT(*) FROM products WHERE name = 'Invalid mobile product'") == 0, "invalid mobile product request is rejected and cannot be changed by a retry");
                var commandTransport = new FakeCommandSyncTransport();
                commandTransport.Commands.Add(new MobileStockCommand { EventId = Guid.NewGuid().ToString("D"), EntityType = "mobile_product_creation", Product = new ProductDraft { Name = "Transport Product", Category = "Accessories" }, Variants = new List<VariantDraft> { new VariantDraft { Size = "One", Colour = "Black", InitialQuantity = 1, SellingPrice = 15m } } });
                commandTransport.Commands.Add(new MobileStockCommand { EventId = Guid.NewGuid().ToString("D"), EntityType = "mobile_product_creation", Product = new ProductDraft { Name = "Transport Rejected", Category = "Accessories" }, Variants = duplicateMobileVariants });
                var commandClient = new CloudSyncClient(new OutboxService(databasePath), commandTransport);
                Assert(commandClient.ApplyIncomingStockCommands("https://cloud.example.test", "cloud-token", products, adminSession.Token, 100) == 2 && commandTransport.Acknowledgements.Count == 2 && commandTransport.Acknowledgements[0].Result == "applied" && commandTransport.Acknowledgements[1].Result == "rejected" && !String.IsNullOrEmpty(commandTransport.Acknowledgements[1].Reason), "desktop applies mobile product commands and acknowledges both the result and rejection reason");
                var stockLedger = products.GetMovements(adminSession.Token, createdVariants[0].Barcode);
                var ledgerTotal = 0;
                foreach (var movement in stockLedger)
                    ledgerTotal += movement.QuantityDelta;
                Assert(stockLedger.Count == 3 && ledgerTotal == products.FindByBarcode(adminSession.Token, createdVariants[0].Barcode).Quantity, "stock ledger sum matches on-hand balance");
                Assert(stockLedger[0].UnitCostSnapshot == 250m && stockLedger[1].UnitCostSnapshot == 275m && stockLedger[2].UnitCostSnapshot == 275m, "stock ledger retains historical cost snapshots");
                Assert(products.FindByBarcode(adminSession.Token, createdVariants[0].Barcode).CostPrice == 275m, "stock receipt updates current variant cost");
                Throws<ArgumentException>(delegate { products.CreateProduct(adminSession.Token, new ProductDraft { Name = "Duplicate", Category = "T-Shirts" }, new List<VariantDraft> { variantDrafts[0], new VariantDraft { Size = "s", Colour = "RED", InitialQuantity = 1, SellingPrice = 500m } }); }, "duplicate size/colour variant is rejected");
                Throws<ArgumentOutOfRangeException>(delegate { products.CreateProduct(adminSession.Token, new ProductDraft { Name = "Bad price", Category = "T-Shirts" }, new List<VariantDraft> { new VariantDraft { Size = "S", Colour = "Black", SellingPrice = 0.001m } }); }, "sub-minor-unit selling price is rejected");

                var template = products.SaveTemplate(adminSession.Token, "T-Shirt template", "Basic garment description", "T-Shirts");
                Assert(products.SearchTemplates(adminSession.Token, "Basic garment").Count == 1 && template.Id > 0, "product description template is saved and searchable");

                var billing = new BillingService(databasePath);
                var outbox = new OutboxService(databasePath);
                var pendingBeforeFirstSale = outbox.GetPendingCount();
                var firstSaleDraft = new SaleDraft
                {
                    RequestId = Guid.NewGuid().ToString("N"),
                    PaymentMethod = PaymentMethod.Upi,
                    Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = createdVariants[1].Barcode, Quantity = 1, FinalUnitPrice = 475.50m } }
                };
                var firstSale = billing.CompleteSale(cashierSession.Token, firstSaleDraft);
                Assert(firstSale.BillNumber.StartsWith("GM-", StringComparison.Ordinal) && firstSale.PaymentMethod == PaymentMethod.Upi && firstSale.PaymentLabel == "UPI" && firstSale.Total == 475.50m && firstSale.CashierName == "Counter Cashier", "UPI sale saves bill number, amount and cashier");
                Assert(products.FindByBarcode(adminSession.Token, createdVariants[1].Barcode).Quantity == 1, "sale reduces variant stock exactly once");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'product_snapshot' AND entity_id = '" + createdVariants[1].VariantId.ToString(CultureInfo.InvariantCulture) + "' AND payload_json LIKE '%\"onHand\":1%'") >= 1, "sale transaction queues an updated cloud inventory snapshot");
                var queuedEvents = outbox.GetPendingEvents(100);
                SyncOutboxEvent firstSaleEvent = null;
                foreach (var queuedEvent in queuedEvents) if (queuedEvent.EventId == firstSale.RequestId) firstSaleEvent = queuedEvent;
                Assert(outbox.GetPendingCount() == pendingBeforeFirstSale + 2 && firstSaleEvent != null && firstSaleEvent.EntityType == "sale" && firstSaleEvent.PayloadJson.Contains("\"billNumber\":\"" + firstSale.BillNumber + "\"") && firstSaleEvent.PayloadJson.Contains("\"totalMinor\":47550"), "sale and complete sync payload are durably queued in the same local transaction");
                var parsedOutboxPayload = firstSaleEvent == null ? null : new JavaScriptSerializer().DeserializeObject(firstSaleEvent.PayloadJson) as Dictionary<string, object>;
                Assert(parsedOutboxPayload != null && parsedOutboxPayload.ContainsKey("lines") && ((object[])parsedOutboxPayload["lines"]).Length == 1, "queued sale event is valid JSON with line snapshots");
                outbox.MarkAttemptFailed(firstSale.RequestId, "offline test");
                queuedEvents = new OutboxService(databasePath).GetPendingEvents(100);
                firstSaleEvent = null;
                foreach (var queuedEvent in queuedEvents) if (queuedEvent.EventId == firstSale.RequestId) firstSaleEvent = queuedEvent;
                Assert(new OutboxService(databasePath).GetPendingCount() == pendingBeforeFirstSale + 2 && firstSaleEvent != null && firstSaleEvent.Attempts == 1 && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE event_id = '" + firstSale.RequestId + "' AND last_error = 'offline test'") == 1, "failed cloud attempt remains pending across service restart");
                outbox.MarkSynced(firstSale.RequestId);
                Assert(outbox.GetPendingCount() == pendingBeforeFirstSale + 1 && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE event_id = '" + firstSale.RequestId + "' AND synced_utc IS NOT NULL AND attempts = 2") == 1, "server acknowledgement marks outbox event synced once");
                Throws<InvalidOperationException>(delegate { outbox.MarkSynced(firstSale.RequestId); }, "already acknowledged outbox event cannot be acknowledged twice");
                var retryDraft = new SaleDraft { RequestId = firstSaleDraft.RequestId.ToUpperInvariant(), PaymentMethod = firstSaleDraft.PaymentMethod, Lines = firstSaleDraft.Lines };
                var retrySale = new BillingService(databasePath).CompleteSale(cashierSession.Token, retryDraft);
                Assert(retrySale.Id == firstSale.Id && QueryLong(databasePath, "SELECT COUNT(*) FROM sales") == 1, "repeated sale request stays idempotent across service restart and GUID casing");
                var cashierSale = billing.FindByBillNumber(cashierSession.Token, firstSale.BillNumber);
                Assert(cashierSale != null && !cashierSale.GrossProfit.HasValue && !cashierSale.Lines[0].UnitCost.HasValue && !cashierSale.Lines[0].LineProfit.HasValue, "cashier bill history hides cost and profit");
                var adminSale = billing.FindByBillNumber(adminSession.Token, firstSale.BillNumber);
                Assert(adminSale.GrossProfit == 215.50m && adminSale.Lines[0].UnitCost == 260m && adminSale.Lines[0].LineProfit == 215.50m, "admin bill history shows historical cost and profit");
                Throws<UnauthorizedAccessException>(delegate { billing.CompleteSale(adminSession.Token, firstSaleDraft); }, "another cashier cannot reuse an idempotency request");

                var insufficientSale = new SaleDraft
                {
                    RequestId = Guid.NewGuid().ToString("N"),
                    PaymentMethod = PaymentMethod.Cash,
                    Lines = new List<SaleLineDraft>
                    {
                        new SaleLineDraft { Barcode = createdVariants[1].Barcode, Quantity = 1, FinalUnitPrice = 499m },
                        new SaleLineDraft { Barcode = createdVariants[3].Barcode, Quantity = 2, FinalUnitPrice = 549m }
                    }
                };
                Throws<InvalidOperationException>(delegate { billing.CompleteSale(cashierSession.Token, insufficientSale); }, "sale rejects insufficient variant stock");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sales") == 1 && products.FindByBarcode(adminSession.Token, createdVariants[1].Barcode).Quantity == 1, "failed sale leaves header and stock unchanged");
                Throws<ArgumentException>(delegate { billing.CompleteSale(cashierSession.Token, new SaleDraft { RequestId = "bad-id", PaymentMethod = PaymentMethod.Cash, Lines = insufficientSale.Lines }); }, "sale requires a valid idempotency request ID");
                Throws<ArgumentOutOfRangeException>(delegate { billing.CompleteSale(cashierSession.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = createdVariants[1].Barcode, Quantity = 1, FinalUnitPrice = 0m } } }); }, "sale rejects zero final price");

                var cashSale = billing.CompleteSale(cashierSession.Token, new SaleDraft
                {
                    RequestId = Guid.NewGuid().ToString("N"),
                    PaymentMethod = PaymentMethod.Cash,
                    Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = createdVariants[3].Barcode, Quantity = 1, FinalUnitPrice = 549m } }
                });
                Assert(cashSale.PaymentMethod == PaymentMethod.Cash && !cashSale.GrossProfit.HasValue && !cashSale.Lines[0].UnitCost.HasValue && cashSale.Lines[0].Quantity == 1, "cashier cash sale keeps cost hidden");
                Assert(billing.FindByBillNumber(adminSession.Token, cashSale.BillNumber).GrossProfit == 269m, "admin cash sale history calculates profit from saved cost snapshot");
                Assert(cashSale.BillNumber.EndsWith("000002", StringComparison.Ordinal) && billing.FindByBillNumber(cashierSession.Token, "UNKNOWN-BILL") == null, "bill sequence increments and unknown bill lookup returns no result");
                Assert(billing.GetRecentSales(cashierSession.Token, 1, 10).Count == 2 && billing.GetRecentSales(cashierSession.Token, 2, 10).Count == 0, "bill history is ordered and paginated");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM audit_events WHERE action = 'sale_completed'") == 2, "completed sales are audited");
                var multiVariants = products.CreateProduct(adminSession.Token, new ProductDraft { Name = "Multi-line Billing Test", Category = "Test", LowStockThreshold = 1 }, new List<VariantDraft>
                {
                    new VariantDraft { Size = "S", Colour = "White", InitialQuantity = 2, CostPrice = 40m, SellingPrice = 100m },
                    new VariantDraft { Size = "M", Colour = "Black", InitialQuantity = 3, CostPrice = 60m, SellingPrice = 150m }
                });
                var multiLineSale = billing.CompleteSale(cashierSession.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft>
                {
                    new SaleLineDraft { Barcode = multiVariants[0].Barcode, Quantity = 1, FinalUnitPrice = 95.50m },
                    new SaleLineDraft { Barcode = multiVariants[1].Barcode, Quantity = 2, FinalUnitPrice = 145m }
                }});
                Assert(multiLineSale.Lines.Count == 2 && multiLineSale.Total == 385.50m && products.FindByBarcode(adminSession.Token, multiVariants[0].Barcode).Quantity == 1 && products.FindByBarcode(adminSession.Token, multiVariants[1].Barcode).Quantity == 1, "multi-line bill totals and deducts each variant exactly once");

                var productId = createdVariants[0].ProductId;
                products.ArchiveProduct(adminSession.Token, productId);
                Assert(products.FindByBarcode(adminSession.Token, createdVariants[0].Barcode) == null, "archived product is omitted from barcode lookup");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'product_snapshot' AND payload_json LIKE '%\"isArchived\":true%' AND entity_id IN (SELECT CAST(id AS TEXT) FROM product_variants WHERE product_id = " + productId.ToString(CultureInfo.InvariantCulture) + ")") == 4, "product archive queues removal snapshots for every variant");
                Assert(products.Search(adminSession.Token, "Classic", 1, 10, false).TotalItems == 0, "archived products are omitted from normal search");
                Assert(products.Search(adminSession.Token, "Classic", 1, 10, true).Items.Count == 4, "archived product can be found when requested");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM stock_movements WHERE variant_id IN (SELECT id FROM product_variants WHERE product_id = " + productId.ToString(CultureInfo.InvariantCulture) + ")") == 8, "opening, adjustment, mobile command and sale movements are retained after archive");

                var returnService = new ReturnService(databasePath);
                var returnItem = products.CreateProduct(adminSession.Token, new ProductDraft { Name = "Return Test Garment", Category = "Test", LowStockThreshold = 1 }, new List<VariantDraft> { new VariantDraft { Size = "M", Colour = "Navy", InitialQuantity = 2, CostPrice = 100m, SellingPrice = 250m } })[0];
                var returnSale = billing.CompleteSale(adminSession.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = returnItem.Barcode, Quantity = 2, FinalUnitPrice = 230m } } });
                var returnable = returnService.GetReturnableLines(cashierSession.Token, returnSale.BillNumber);
                Assert(returnable.Count == 1 && returnable[0].RemainingQuantity == 2 && returnable[0].UnitRefund == 230m, "original bill lookup lists sold and returnable quantities");
                var returnRequest = Guid.NewGuid().ToString("N");
                var partialReturnDraft = new ReturnDraft { RequestId = returnRequest, OriginalBillNumber = returnSale.BillNumber, Type = ReturnType.Return, SettlementMethod = PaymentMethod.Upi, Reason = "Size exchange not needed", Lines = new List<ReturnLineDraft> { new ReturnLineDraft { OriginalSaleLineId = returnSale.Lines[0].Id, Quantity = 1, Condition = ReturnedItemCondition.Resalable } } };
                var partialReturn = returnService.Process(cashierSession.Token, partialReturnDraft);
                Assert(partialReturn.ReturnNumber.StartsWith("RT-", StringComparison.Ordinal) && partialReturn.Refund == 230m && partialReturn.Collected == 0m && partialReturn.SettlementMethod == PaymentMethod.Upi && products.FindByBarcode(adminSession.Token, returnItem.Barcode).Quantity == 1, "resalable partial return refunds original price and restores stock");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'return' AND payload_json LIKE '%\"returnNumber\":\"" + partialReturn.ReturnNumber + "\"%'") == 1 && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'product_snapshot' AND entity_id = '" + returnItem.VariantId.ToString(CultureInfo.InvariantCulture) + "' AND payload_json LIKE '%\"onHand\":1%'") >= 1, "return and resulting stock snapshot are queued atomically");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'return' AND payload_json LIKE '%\"returnNumber\":\"" + partialReturn.ReturnNumber + "\"%' AND payload_json LIKE '%\"barcode\":\"" + returnItem.Barcode + "\"%' AND payload_json LIKE '%\"category\":\"Test\"%'") == 1, "return cloud event carries barcode and category snapshots for immediate product and category report reconciliation");
                var retriedReturn = new ReturnService(databasePath).Process(cashierSession.Token, partialReturnDraft);
                Assert(retriedReturn.ReturnNumber == partialReturn.ReturnNumber && products.FindByBarcode(adminSession.Token, returnItem.Barcode).Quantity == 1 && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'return' AND payload_json LIKE '%\"returnNumber\":\"" + partialReturn.ReturnNumber + "\"%'") == 1, "return retries are idempotent across service restart");
                Throws<UnauthorizedAccessException>(delegate { returnService.Reverse(cashierSession.Token, partialReturn.ReturnNumber, "cashier not allowed"); }, "cashier cannot reverse a return");
                returnService.Reverse(adminSession.Token, partialReturn.ReturnNumber, "Corrected duplicate entry");
                Assert(returnService.FindByReturnNumber(adminSession.Token, partialReturn.ReturnNumber).IsReversed && returnService.GetReturnableLines(cashierSession.Token, returnSale.BillNumber)[0].RemainingQuantity == 2 && products.FindByBarcode(adminSession.Token, returnItem.Barcode).Quantity == 0, "admin reversal preserves record and restores returnable balance and stock");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'return_reversal' AND payload_json LIKE '%\"returnNumber\":\"" + partialReturn.ReturnNumber + "\"%'") == 1, "return reversal queues one immutable cloud audit event");
                var remainingReturn = returnService.Process(cashierSession.Token, new ReturnDraft { RequestId = Guid.NewGuid().ToString("N"), OriginalBillNumber = returnSale.BillNumber, Type = ReturnType.Return, SettlementMethod = PaymentMethod.Cash, Reason = "Damaged", Lines = new List<ReturnLineDraft> { new ReturnLineDraft { OriginalSaleLineId = returnSale.Lines[0].Id, Quantity = 1, Condition = ReturnedItemCondition.Damaged } } });
                var lastReturn = returnService.Process(cashierSession.Token, new ReturnDraft { RequestId = Guid.NewGuid().ToString("N"), OriginalBillNumber = returnSale.BillNumber, Type = ReturnType.Return, SettlementMethod = PaymentMethod.Cash, Reason = "Damaged", Lines = new List<ReturnLineDraft> { new ReturnLineDraft { OriginalSaleLineId = returnSale.Lines[0].Id, Quantity = 1, Condition = ReturnedItemCondition.Damaged } } });
                Assert(remainingReturn.Refund == 230m && lastReturn.Refund == 230m && returnService.GetReturnableLines(cashierSession.Token, returnSale.BillNumber)[0].RemainingQuantity == 0 && products.FindByBarcode(adminSession.Token, returnItem.Barcode).Quantity == 0 && QueryLong(databasePath, "SELECT COALESCE(SUM(quantity_delta), 0) FROM stock_movements WHERE variant_id = " + returnItem.VariantId.ToString(CultureInfo.InvariantCulture)) == 0 && QueryLong(databasePath, "SELECT COUNT(*) FROM stock_movements WHERE variant_id = " + returnItem.VariantId.ToString(CultureInfo.InvariantCulture) + " AND movement_type = 'return'") == 1, "damaged returns are refunded but not restocked and remaining quantity reaches zero");
                Throws<InvalidOperationException>(delegate { returnService.Process(cashierSession.Token, new ReturnDraft { RequestId = Guid.NewGuid().ToString("N"), OriginalBillNumber = returnSale.BillNumber, Type = ReturnType.Return, SettlementMethod = PaymentMethod.Cash, Reason = "Duplicate item", Lines = new List<ReturnLineDraft> { new ReturnLineDraft { OriginalSaleLineId = returnSale.Lines[0].Id, Quantity = 1, Condition = ReturnedItemCondition.Resalable } } }); }, "already returned quantity cannot be returned twice");
                Assert(returnService.FindByReturnNumber(cashierSession.Token, partialReturn.ReturnNumber).OriginalBillNumber == returnSale.BillNumber, "return record remains linked to original bill");

                var exchangeOld = products.CreateProduct(adminSession.Token, new ProductDraft { Name = "Exchange Original", Category = "Test", LowStockThreshold = 1 }, new List<VariantDraft> { new VariantDraft { Size = "S", Colour = "Grey", InitialQuantity = 1, CostPrice = 80m, SellingPrice = 100m } })[0];
                var exchangeNew = products.CreateProduct(adminSession.Token, new ProductDraft { Name = "Exchange Replacement", Category = "Test", LowStockThreshold = 1 }, new List<VariantDraft> { new VariantDraft { Size = "L", Colour = "Blue", InitialQuantity = 2, CostPrice = 120m, SellingPrice = 160m } })[0];
                var exchangeSale = billing.CompleteSale(adminSession.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = exchangeOld.Barcode, Quantity = 1, FinalUnitPrice = 100m } } });
                var failedExchange = new ReturnDraft { RequestId = Guid.NewGuid().ToString("N"), OriginalBillNumber = exchangeSale.BillNumber, Type = ReturnType.Exchange, SettlementMethod = PaymentMethod.Cash, Reason = "Replace size", Lines = new List<ReturnLineDraft> { new ReturnLineDraft { OriginalSaleLineId = exchangeSale.Lines[0].Id, Quantity = 1, Condition = ReturnedItemCondition.Resalable } }, ExchangeLines = new List<ExchangeLineDraft> { new ExchangeLineDraft { Barcode = exchangeNew.Barcode, Quantity = 3, FinalUnitPrice = 160m } } };
                Throws<InvalidOperationException>(delegate { returnService.Process(cashierSession.Token, failedExchange); }, "exchange rejects insufficient replacement stock");
                Assert(returnService.GetReturnableLines(cashierSession.Token, exchangeSale.BillNumber)[0].RemainingQuantity == 1 && products.FindByBarcode(adminSession.Token, exchangeOld.Barcode).Quantity == 0 && products.FindByBarcode(adminSession.Token, exchangeNew.Barcode).Quantity == 2, "failed exchange rolls back return and replacement stock");
                var exchangeDraft = new ReturnDraft { RequestId = Guid.NewGuid().ToString("N"), OriginalBillNumber = exchangeSale.BillNumber, Type = ReturnType.Exchange, SettlementMethod = PaymentMethod.Upi, Reason = "Replace size", Lines = failedExchange.Lines, ExchangeLines = new List<ExchangeLineDraft> { new ExchangeLineDraft { Barcode = exchangeNew.Barcode, Quantity = 1, FinalUnitPrice = 160m } } };
                var exchangeRecord = returnService.Process(cashierSession.Token, exchangeDraft);
                Assert(exchangeRecord.Type == ReturnType.Exchange && exchangeRecord.Refund == 0m && exchangeRecord.Collected == 60m && exchangeRecord.Difference == 60m && products.FindByBarcode(adminSession.Token, exchangeOld.Barcode).Quantity == 1 && products.FindByBarcode(adminSession.Token, exchangeNew.Barcode).Quantity == 1, "exchange links returned and replacement stock with correct price difference");
                returnService.Reverse(adminSession.Token, exchangeRecord.ReturnNumber, "Exchange voided and items received");
                Assert(returnService.FindByReturnNumber(adminSession.Token, exchangeRecord.ReturnNumber).IsReversed && returnService.GetReturnableLines(cashierSession.Token, exchangeSale.BillNumber)[0].RemainingQuantity == 1 && products.FindByBarcode(adminSession.Token, exchangeOld.Barcode).Quantity == 0 && products.FindByBarcode(adminSession.Token, exchangeNew.Barcode).Quantity == 2, "exchange reversal restores stock, original returnable balance and reversal history");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM audit_events WHERE action IN ('sale_returned', 'sale_exchanged')") == 4 && QueryLong(databasePath, "SELECT COUNT(*) FROM audit_events WHERE action = 'return_reversed'") == 2, "returns and reversals create audit records");

                var costlessVariant = products.CreateProduct(adminSession.Token, new ProductDraft { Name = "Costless Test Item", Category = "Test", LowStockThreshold = 1 }, new List<VariantDraft> { new VariantDraft { Size = "One", Colour = "Black", InitialQuantity = 2, CostPrice = null, SellingPrice = 100m } })[0];
                var costlessSale = billing.CompleteSale(adminSession.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = costlessVariant.Barcode, Quantity = 1, FinalUnitPrice = 100m } } });
                Assert(!costlessSale.GrossProfit.HasValue && !costlessSale.Lines[0].UnitCost.HasValue, "admin profit stays unavailable when historical cost is missing");
                const string escapedName = "Escaped \"Product\"\tName";
                var escapedVariant = products.CreateProduct(adminSession.Token, new ProductDraft { Name = escapedName, Category = "Test", LowStockThreshold = 1 }, new List<VariantDraft> { new VariantDraft { Size = "One", Colour = "Black", InitialQuantity = 1, CostPrice = 1m, SellingPrice = 2m } })[0];
                var escapedSale = billing.CompleteSale(adminSession.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = escapedVariant.Barcode, Quantity = 1, FinalUnitPrice = 2.34m } } });
                var escapedEvent = new OutboxService(databasePath).GetPendingEvents(500);
                SyncOutboxEvent escapedPayloadEvent = null;
                foreach (var queuedEvent in escapedEvent) if (queuedEvent.EventId == escapedSale.RequestId) escapedPayloadEvent = queuedEvent;
                var escapedPayload = escapedPayloadEvent == null ? null : new JavaScriptSerializer().DeserializeObject(escapedPayloadEvent.PayloadJson) as Dictionary<string, object>;
                Assert(escapedPayload != null && ((object[])escapedPayload["lines"])[0] is Dictionary<string, object> && (string)((Dictionary<string, object>)((object[])escapedPayload["lines"])[0])["productName"] == escapedName, "sync JSON safely preserves quotes and tabs in product names");

                var syncTransport = new FakeSyncTransport();
                var syncClient = new CloudSyncClient(new OutboxService(databasePath), syncTransport);
                Throws<ArgumentException>(delegate { syncClient.SendPending("http://localhost", "token", 100); }, "cloud sync refuses non-HTTPS endpoints");
                syncTransport.AcknowledgeAll = false;
                var pendingBeforeSync = new OutboxService(databasePath).GetPendingCount();
                var incompleteSync = syncClient.SendPending("https://cloud.example.test", "test-token", 100);
                Assert(incompleteSync.Acknowledged == 0 && new OutboxService(databasePath).GetPendingCount() == pendingBeforeSync && new OutboxService(databasePath).GetPendingEvents(100)[0].Attempts == 1, "incomplete cloud acknowledgement retains all events and records retry attempt");
                syncTransport.AcknowledgeAll = true;
                syncTransport.WrongAcknowledgement = true;
                var mismatchedSync = syncClient.SendPending("https://cloud.example.test", "test-token", 100);
                Assert(mismatchedSync.Acknowledged == 0 && new OutboxService(databasePath).GetPendingCount() == pendingBeforeSync && new OutboxService(databasePath).GetPendingEvents(100)[0].Attempts == 2, "mismatched cloud event IDs cannot clear pending events");
                syncTransport.WrongAcknowledgement = false;
                syncTransport.FailuresRemaining = 2;
                var firstSentIds = String.Join(",", syncTransport.LastEventIds);
                var firstOfflineRetry = syncClient.SendPending("https://cloud.example.test", "test-token", 100);
                var afterFirstOffline = new OutboxService(databasePath).GetPendingEvents(100);
                Assert(firstOfflineRetry.Acknowledged == 0 && new OutboxService(databasePath).GetPendingCount() == pendingBeforeSync && afterFirstOffline[0].Attempts == 3 && String.Join(",", syncTransport.LastEventIds) == firstSentIds && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE synced_utc IS NULL AND last_error = 'Simulated offline failure.'") == pendingBeforeSync, "first network failure retains the exact event batch and records an offline retry");
                var loopbackPort = Environment.GetEnvironmentVariable("GM_SMOKE_TLS_PORT");
                var testServer = "https://cloud.example.test";
                var testToken = "test-token";
                var originalValidation = ServicePointManager.ServerCertificateValidationCallback;
                try
                {
                    if (!String.IsNullOrEmpty(loopbackPort))
                    {
                        testServer = "https://127.0.0.1:" + UInt16.Parse(loopbackPort, CultureInfo.InvariantCulture);
                        testToken = Environment.GetEnvironmentVariable("GM_SMOKE_TLS_TOKEN");
                        var pin = Environment.GetEnvironmentVariable("GM_SMOKE_TLS_CERT");
                        ServicePointManager.ServerCertificateValidationCallback = (sender, certificate, chain, errors) =>
                            certificate != null && Convert.ToBase64String(certificate.GetRawCertData()) == pin &&
                            (errors & ~System.Net.Security.SslPolicyErrors.RemoteCertificateChainErrors) == 0;
                        syncClient = new CloudSyncClient(new OutboxService(databasePath), new HttpCloudSyncTransport());
                    }
                    var secondOfflineRetry = syncClient.SendPending(testServer, testToken, 100);
                    var afterSecondOffline = new OutboxService(databasePath).GetPendingEvents(100);
                    Assert(secondOfflineRetry.Acknowledged == 0 && new OutboxService(databasePath).GetPendingCount() == pendingBeforeSync && afterSecondOffline[0].Attempts == 4 && String.Join(",", syncTransport.LastEventIds) == firstSentIds, "repeated network failure keeps every event pending with the same IDs");
                    syncTransport.AcknowledgeAll = true;
                    var successfulSync = syncClient.SendPending(testServer, testToken, 100);
                    if (successfulSync.Acknowledged != pendingBeforeSync) throw new InvalidOperationException(successfulSync.Status);
                    Assert(successfulSync.Acknowledged == pendingBeforeSync && new OutboxService(databasePath).GetPendingCount() == 0 && QueryLong(databasePath, "SELECT COUNT(*) FROM sync_outbox WHERE synced_utc IS NOT NULL AND last_error IS NULL AND attempts = 5") == pendingBeforeSync, "reconnection replays the retained batch and clears events only after exact acknowledgement");
                    if (!String.IsNullOrEmpty(loopbackPort))
                    {
                        Throws<WebException>(delegate { syncClient.ApplyIncomingStockCommands(testServer, testToken, products, adminSession.Token, 100); }, "interrupted command acknowledgement is surfaced");
                        Assert(syncClient.ApplyIncomingStockCommands(testServer, testToken, products, adminSession.Token, 100) == 3, "all commands are acknowledged after redelivery");
                        Assert(syncClient.ApplyIncomingStockCommands(testServer, testToken, products, adminSession.Token, 100) == 0, "acknowledged commands leave the queue");
                        Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM products WHERE name = 'TLS Reviewed Tee'") == 1, "reviewed product is created once");
                        var changes = syncClient.SendPending(testServer, testToken, 100);
                        Assert(changes.Acknowledged > 0 && new OutboxService(databasePath).GetPendingCount() == 0, "command effects synchronize back to mobile");
                    }

                }
                finally { ServicePointManager.ServerCertificateValidationCallback = originalValidation; }
                auth.Logout(adminSession.Token);
                Assert(auth.ValidateSession(adminSession.Token) == null, "logout revokes the session");
                Assert(new AuthenticationService(databasePath).ValidateSession(cashierSession.Token) != null, "session survives service restart");

                using (var connection = DatabaseInitializer.CreateConnection(databasePath))
                {
                    connection.Open();
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "UPDATE users SET is_active = 0 WHERE username = 'cashier1'";
                        command.ExecuteNonQuery();
                    }
                }
                Assert(new AuthenticationService(databasePath).ValidateSession(cashierSession.Token) == null, "deactivated account loses existing session access");

                var firstHash = PasswordHasher.Hash("Same!Password123");
                var secondHash = PasswordHasher.Hash("Same!Password123");
                Assert(firstHash != secondHash, "same password receives independent random salts");
                Assert(PasswordHasher.Verify("Same!Password123", firstHash), "password hash verifies");
                Assert(!PasswordHasher.Verify("Different!Password123", firstHash), "password hash rejects a different password");

                var reportDatabase = Path.Combine(directory, "report.sqlite");
                DatabaseInitializer.InitializeAt(reportDatabase);
                var reportUsers = new UserService(reportDatabase);
                reportUsers.CreateInitialAdmin("reportadmin", "Report Admin", "Report!Password123");
                var reportAuth = new AuthenticationService(reportDatabase);
                var reportAdmin = reportAuth.LoginWithPassword("reportadmin", "Report!Password123");
                reportUsers.CreateCashier(reportAdmin.Token, "reportcashier", "Report Cashier", "Cashier!Password123", "1234");
                var reportCashier = reportAuth.LoginWithPin("reportcashier", "1234");
                var reportProducts = new ProductService(reportDatabase);
                var reportVariant = reportProducts.CreateProduct(reportAdmin.Token, new ProductDraft { Name = "Report Tee", Category = "Tops", LowStockThreshold = 4 }, new List<VariantDraft> { new VariantDraft { Size = "M", Colour = "Red", InitialQuantity = 5, CostPrice = 10m, SellingPrice = 20m } })[0];
                var reportBilling = new BillingService(reportDatabase);
                var reportSale = reportBilling.CompleteSale(reportCashier.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = reportVariant.Barcode, Quantity = 2, FinalUnitPrice = 25m } } });
                var reportReturns = new ReturnService(reportDatabase);
                reportReturns.Process(reportCashier.Token, new ReturnDraft { RequestId = Guid.NewGuid().ToString("N"), OriginalBillNumber = reportSale.BillNumber, Type = ReturnType.Return, SettlementMethod = PaymentMethod.Upi, Reason = "Manual analytics fixture", Lines = new List<ReturnLineDraft> { new ReturnLineDraft { OriginalSaleLineId = reportSale.Lines[0].Id, Quantity = 1, Condition = ReturnedItemCondition.Resalable } } });
                var analytics = new AnalyticsService(reportDatabase);
                analytics.AddExpense(reportAdmin.Token, "Utilities", 3.50m, "Electric bill", DateTime.Now);
                Assert(QueryLong(reportDatabase, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'expense' AND payload_json LIKE '%\"category\":\"Utilities\"%'") == 1, "expense entry queues its cloud event in the same transaction");
                var report = analytics.GetReport(reportAdmin.Token, DateTime.Today, DateTime.Today);
                Assert(report.SaleCount == 1 && report.ReturnCount == 1 && report.GrossSales == 50m && report.NetSales == 25m && report.Refunds == 25m, "analytics net sales and refunds match a hand-calculated sale and return");
                Assert(report.CashNet == 50m && report.UpiNet == -25m && report.Expenses == 3.50m && report.GrossProfit == 15m && report.OperatingProfitEstimate == 11.50m, "analytics cash, UPI, gross profit and operating estimate match the manual calculation");
                Assert(report.StockValue == 40m && report.LowStock.Count == 1 && report.TopProducts.Count == 1 && report.TopProducts[0].NetQuantity == 1 && report.TopProducts[0].NetSales == 25m && report.Categories[0].Category == "Tops", "analytics stock valuation, low stock, top product and category use persisted records");
                Assert(report.Trends.Count == 1 && report.Trends[0].NetSales == 25m && report.Trends[0].GrossProfit == 15m, "analytics trend totals reconcile with the date-range report");
                Assert(report.ExpenseCategories.Count == 1 && report.ExpenseCategories[0].Category == "Utilities" && report.ExpenseCategories[0].Amount == 3.50m, "expense category report reconciles with the expense ledger");
                Throws<UnauthorizedAccessException>(delegate { analytics.GetReport(reportCashier.Token, DateTime.Today, DateTime.Today); }, "cashier cannot access profit reports");
                Throws<UnauthorizedAccessException>(delegate { analytics.AddExpense(reportCashier.Token, "Utilities", 1m, "forbidden", DateTime.Now); }, "cashier cannot record business expenses");
                var employeeService = new EmployeeService(reportDatabase);
                var employee = employeeService.Create(reportAdmin.Token, "EMP-001", "Asha Employee", "9876543210", "Sales Assistant", 30000m);
                Assert(QueryLong(reportDatabase, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'employee_profile' AND payload_json LIKE '%\"employeeCode\":\"EMP-001\"%'") == 1, "employee profile is queued for cloud synchronization");
                Assert(employeeService.GetEmployees(reportAdmin.Token, false).Count == 1 && employee.MonthlySalary == 30000m, "employee profile and monthly salary persist");
                employeeService.RecordAttendance(reportAdmin.Token, employee.Id, DateTime.Today, "Present", "Opening shift");
                employeeService.RecordAttendance(reportAdmin.Token, employee.Id, DateTime.Today, "HalfDay", "Updated shift record");
                Assert(QueryLong(reportDatabase, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'attendance' AND payload_json LIKE '%\"employeeId\":" + employee.Id.ToString(CultureInfo.InvariantCulture) + "%'") == 2, "attendance create and upsert changes are both queued with unique event IDs");
                Assert(employeeService.GetAttendance(reportAdmin.Token, DateTime.Today, DateTime.Today).Count == 1 && employeeService.GetAttendance(reportAdmin.Token, DateTime.Today, DateTime.Today)[0].Status == "HalfDay", "attendance updates one employee/day record without duplication");
                var salaryRequest = Guid.NewGuid().ToString("N");
                var salaryId = employeeService.RecordSalaryPayment(reportAdmin.Token, employee.Id, salaryRequest, 10000m, "First part", DateTime.Now);
                Assert(employeeService.RecordSalaryPayment(reportAdmin.Token, employee.Id, salaryRequest.ToUpperInvariant(), 10000m, "First part", DateTime.Now) == salaryId, "salary payment retry is idempotent");
                Assert(QueryLong(reportDatabase, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'employee_transaction' AND payload_json LIKE '%\"transactionType\":\"SalaryPayment\"%'") == 1 && QueryLong(reportDatabase, "SELECT COUNT(*) FROM sync_outbox WHERE entity_type = 'expense' AND payload_json LIKE '%\"category\":\"Salaries\"%'") == 1, "salary and salary-expense cloud events are written once despite an idempotent retry");
                employeeService.RecordSalaryPayment(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 20000m, "Balance", DateTime.Now);
                var salaryBalances = employeeService.GetBalances(reportAdmin.Token, employee.Id, DateTime.Today);
                Assert(salaryBalances.SalaryDue == 30000m && salaryBalances.SalaryPaid == 30000m && salaryBalances.SalaryPending == 0m, "partial salary payments reconcile to monthly due without double counting");
                Throws<InvalidOperationException>(delegate { employeeService.RecordSalaryPayment(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 1m, "Overpay", DateTime.Now); }, "salary payment cannot exceed monthly due");
                employeeService.RecordAdvance(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 3000m, "Advance", DateTime.Now);
                var advanceRepaymentId = employeeService.RepayAdvance(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 500m, "Repayment", DateTime.Now);
                var advanceBalance = employeeService.RepayAdvance(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 0.01m, "Small repayment", DateTime.Now);
                Assert(advanceRepaymentId > 0 && advanceBalance > 0 && employeeService.GetBalances(reportAdmin.Token, employee.Id, DateTime.Today).AdvanceOutstanding == 2499.99m, "advance repayment updates the outstanding balance");
                Throws<InvalidOperationException>(delegate { employeeService.RepayAdvance(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 3000m, "Too much", DateTime.Now); }, "advance repayment cannot exceed outstanding balance");
                employeeService.DisburseLoan(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 5000m, "Loan", DateTime.Now);
                employeeService.RepayLoan(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 1000m, "Loan payment", DateTime.Now);
                Assert(employeeService.GetBalances(reportAdmin.Token, employee.Id, DateTime.Today).LoanOutstanding == 4000m && employeeService.GetLedger(reportAdmin.Token, employee.Id, 20).Count == 7, "loan repayment and employee ledger reconcile without payroll overlap");
                Throws<InvalidOperationException>(delegate { employeeService.RepayLoan(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 5000m, "Too much", DateTime.Now); }, "loan repayment cannot exceed outstanding balance");
                Throws<UnauthorizedAccessException>(delegate { employeeService.GetEmployees(reportCashier.Token, false); }, "cashier cannot view employee salary records");
                Assert(QueryLong(reportDatabase, "SELECT SUM(amount_minor) FROM business_expenses WHERE category = 'Salaries'") == 3000000, "paid salary rows synchronize with expenses exactly once");
                Assert(analytics.GetReport(reportAdmin.Token, DateTime.Today, DateTime.Today).Expenses == 30003.50m, "paid payroll is included in operating expenses once, separate from advance and loan balances");
                employeeService.SetActive(reportAdmin.Token, employee.Id, false);
                Assert(employeeService.GetEmployees(reportAdmin.Token, false).Count == 0 && !employeeService.GetEmployees(reportAdmin.Token, true)[0].IsActive, "employee can be deactivated without deleting financial history");
                Throws<InvalidOperationException>(delegate { employeeService.DisburseLoan(reportAdmin.Token, employee.Id, Guid.NewGuid().ToString("N"), 10m, "Inactive", DateTime.Now); }, "inactive employee cannot receive a new loan");
                var unknownCostVariant = reportProducts.CreateProduct(reportAdmin.Token, new ProductDraft { Name = "Unknown Cost", Category = "Tops", LowStockThreshold = 1 }, new List<VariantDraft> { new VariantDraft { Size = "One", Colour = "Green", InitialQuantity = 2, CostPrice = null, SellingPrice = 5m } })[0];
                reportBilling.CompleteSale(reportCashier.Token, new SaleDraft { RequestId = Guid.NewGuid().ToString("N"), PaymentMethod = PaymentMethod.Cash, Lines = new List<SaleLineDraft> { new SaleLineDraft { Barcode = unknownCostVariant.Barcode, Quantity = 1, FinalUnitPrice = 5m } } });
                var incompleteCostReport = analytics.GetReport(reportAdmin.Token, DateTime.Today, DateTime.Today);
                Assert(!incompleteCostReport.GrossProfit.HasValue && !incompleteCostReport.OperatingProfitEstimate.HasValue && incompleteCostReport.VariantsWithUnknownCost == 1 && incompleteCostReport.Trends.Count == 1 && !incompleteCostReport.Trends[0].GrossProfit.HasValue, "analytics does not invent summary or daily profit when stock cost is missing");
                Throws<ArgumentOutOfRangeException>(delegate { analytics.GetReport(reportAdmin.Token, DateTime.Today.AddDays(1), DateTime.Today); }, "analytics rejects reversed date range");

                if (!String.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("GM_SMOKE_SYNC_FIXTURE")))
                {
                    var reportTransport = new FakeSyncTransport { AcknowledgeAll = true, FixtureSuffix = ".payroll.json" };
                    var reportSync = new CloudSyncClient(new OutboxService(reportDatabase), reportTransport);
                    var exported = reportSync.SendPending("https://cloud.example.test", "test-token", 100);
                    Assert(exported.Acknowledged > 0 && new OutboxService(reportDatabase).GetPendingCount() == 0, "complete reporting and payroll batch exported");
                }
                var tamperedPath = Path.Combine(directory, "tampered.sqlite");
                DatabaseInitializer.InitializeAt(tamperedPath);
                using (var connection = DatabaseInitializer.CreateConnection(tamperedPath))
                {
                    connection.Open();
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "UPDATE schema_migrations SET checksum = 'tampered' WHERE version = 1";
                        command.ExecuteNonQuery();
                    }
                }
                Throws<InvalidOperationException>(delegate { DatabaseInitializer.InitializeAt(tamperedPath); }, "changed migration checksum is rejected");

                var backupService = new DatabaseBackupService();
                var backupDirectory = Path.Combine(directory, "backups");
                var backupPath = Path.Combine(backupDirectory, "verified.sqlite");
                backupService.CreateBackup(databasePath, backupPath);
                Assert(QueryText(backupPath, "PRAGMA integrity_check") == "ok", "online database backup passes SQLite integrity_check");
                using (var connection = DatabaseInitializer.CreateConnection(databasePath))
                {
                    connection.Open();
                    using (var command = connection.CreateCommand())
                    {
                        command.CommandText = "INSERT INTO app_settings(setting_key, setting_value) VALUES ('backup_test', 'after-backup')";
                        command.ExecuteNonQuery();
                    }
                }
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM app_settings WHERE setting_key = 'backup_test'") == 1, "backup restore fixture changes the live database");
                var restoreResult = backupService.RestoreBackup(backupPath, databasePath, backupDirectory);
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM app_settings WHERE setting_key = 'backup_test'") == 0, "restore replaces live records with the selected backup");
                Assert(File.Exists(restoreResult.SafetyBackupPath) && QueryLong(restoreResult.SafetyBackupPath, "SELECT COUNT(*) FROM app_settings WHERE setting_key = 'backup_test'") == 1, "restore creates a verified pre-restore safety backup");
                Throws<ArgumentException>(delegate { backupService.CreateBackup(databasePath, databasePath); }, "backup cannot target the live database");
                var corruptBackup = Path.Combine(backupDirectory, "corrupt.sqlite");
                File.WriteAllText(corruptBackup, "not a SQLite database");
                Throws<Exception>(delegate { backupService.RestoreBackup(corruptBackup, databasePath, backupDirectory); }, "corrupt backup is rejected before replacing live records");
                Assert(QueryLong(databasePath, "SELECT COUNT(*) FROM schema_migrations") == 9, "rejected corrupt restore leaves the live database intact");

                Console.WriteLine("PASS: migration, authentication, role enforcement, product inventory, stock ledger, audit logging, and persistence.");
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("FAIL: " + exception);
                return 1;
            }
            finally
            {
                try { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
                catch (IOException) { }
            }
        }

        private static void CheckLabelRaster()
        {
            var sample = new InventoryItem { Name = "Lux Venus", Category = "Underwear", Description = "Full", Size = "95", SellingPrice = 205m, CostPrice = 100m, Barcode = "60069242" };
            foreach (var show in new[] { false, true })
            {
                var row = LabelPrintService.CreateDocument(sample, 2, show).Pages[0].Child;
                var dimensions = new System.Windows.Size(row.Width, row.Height);
                row.Measure(dimensions);
                row.Arrange(new System.Windows.Rect(dimensions));
                row.UpdateLayout();
                foreach (Canvas label in row.Children)
                {
                    var fields = new List<string>();
                    foreach (var child in label.Children)
                    {
                        var field = child as TextBlock;
                        if (field != null) fields.Add(field.Text);
                    }
                    Assert(String.Join("|", fields) == "SANJAY D. S.|60069242|UNDERWEAR|FULL|LUX VENUS|95|\u20B9205" + (show ? "|0110010" : ""), "sample shop label and cost visibility");
                }
                var raw = LabelPrintService.EncodeTe244Row(row);
                Assert(raw.Length == 15899 && Encoding.ASCII.GetString(raw, raw.Length - 13, 13).EndsWith("PRINT 1,1\r\n"), "TE244 one native print command per two-up row");
                if (show)
                    using (var sha = System.Security.Cryptography.SHA256.Create())
                        Console.WriteLine("TE244 sample SHA256 " + BitConverter.ToString(sha.ComputeHash(raw)).Replace("-", ""));
                var preview = Environment.GetEnvironmentVariable("GM_LABEL_PREVIEW");
                if (show && !String.IsNullOrEmpty(preview))
                {
                    var raster = new System.Windows.Media.Imaging.RenderTargetBitmap(632, 200, 203, 203, System.Windows.Media.PixelFormats.Pbgra32);
                    raster.Render(row);
                    var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(raster));
                    using (var file = File.Open(preview, FileMode.CreateNew)) png.Save(file);
                }
            }
            var codes = new[] { "G0123456", "G789ABCD", "GEFGHIJK", "GLMNOPQR", "GSTUVWXY", "GZ000ZZZ" };
            var items = new List<InventoryItem>();
            foreach (var code in codes)
                items.Add(new InventoryItem { Name = "Classic T-Shirt", Barcode = code, Colour = "Navy", Size = "XL", CostPrice = 250m, SellingPrice = 499m });
            var document = LabelPrintService.CreateDocument(items, 1, true);
            for (var i = 0; i < document.Pages.Count; ++i)
            {
                var page = ((PageContent)document.Pages[i]).Child;
                var size = new System.Windows.Size(page.Width, page.Height);
                page.Measure(size);
                page.Arrange(new System.Windows.Rect(size));
                page.UpdateLayout();
                var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(632, 200, 203, 203, System.Windows.Media.PixelFormats.Pbgra32);
                bitmap.Render(page);
                var pixels = new byte[632 * 200 * 4];
                bitmap.CopyPixels(pixels, 632 * 4, 0);
                for (var slot = 0; slot < 2; ++slot)
                {
                    var expected = codes[i * 2 + slot];
                    foreach (var y in new[] { 38, 54, 70 })
                    {
                        var actual = DecodeLabelRow(pixels, slot * 328, y);
                        if (actual != "*" + expected + "*")
                            throw new InvalidOperationException("Label raster mismatch for " + expected + " at row " + y + ": " + actual);
                    }
                    var canvas = (Canvas)page.Children[slot];
                    var footer = (TextBlock)canvas.Children[canvas.Children.Count - 1];
                    Assert(footer.Text == "0125010" && ((System.Windows.Media.RotateTransform)footer.RenderTransform).Angle == 90,
                        "203 dpi software decode and vertical cost for " + expected + " in column " + (slot + 1));
                }
            }
        }

        private static string DecodeLabelRow(byte[] pixels, int left, int y)
        {
            // Independent Code 39 masks for the generated barcode alphabet, checked against ReportLab.
            const string alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ*";
            var masks = new[] { 0x34,0x121,0x61,0x160,0x31,0x130,0x70,0x25,0x124,0x64,
                0x109,0x49,0x148,0x19,0x118,0x58,0xd,0x10c,0x4c,0x1c,0x103,0x43,0x142,
                0x13,0x112,0x52,0x7,0x106,0x46,0x16,0x181,0xc1,0x1c0,0x91,0x190,0xd0,0x94 };
            var runs = new List<int>();
            var black = false;
            var start = 0;
            for (var x = 0; x < 304; ++x)
            {
                var offset = (y * 632 + left + x) * 4;
                var ink = pixels[offset + 3] - pixels[offset] >= 128;
                if (ink == black) continue;
                runs.Add(x - start);
                start = x;
                black = ink;
            }
            runs.Add(304 - start);
            if (runs.Count != 101 || runs[0] < 19 || runs[100] < 19)
                throw new InvalidOperationException("Unexpected Code 39 bar count or insufficient blank margin: " + String.Join(",", runs));
            var decoded = new StringBuilder();
            for (var i = 1; i < 100; i += 10)
            {
                var mask = 0;
                for (var j = 0; j < 9; ++j)
                    mask = (mask << 1) | (runs[i + j] >= 3 ? 1 : 0);
                var index = Array.IndexOf(masks, mask);
                decoded.Append(index < 0 ? '?' : alphabet[index]);
            }
            return decoded.ToString();
        }

        private sealed class FakeSyncTransport : ICloudSyncTransport
        {
            internal string FixtureSuffix { get; set; }
            internal bool AcknowledgeAll { get; set; }
            internal bool WrongAcknowledgement { get; set; }
            internal int FailuresRemaining { get; set; }
            internal IList<string> LastEventIds { get; private set; }

            internal FakeSyncTransport()
            {
                LastEventIds = new List<string>();
            }

            public IList<string> Send(Uri endpoint, string bearerToken, IList<CloudSyncEnvelope> events)
            {
                LastEventIds = new List<string>();
                foreach (var item in events) LastEventIds.Add(item.EventId);
                var fixture = Environment.GetEnvironmentVariable("GM_SMOKE_SYNC_FIXTURE");
                if (!String.IsNullOrWhiteSpace(fixture))
                {
                    fixture += FixtureSuffix;
                    var wireEvents = new List<object>();
                    foreach (var item in events)
                        wireEvents.Add(new { event_id = item.EventId, entity_type = item.EntityType, payload = item.Payload });
                    var json = new JavaScriptSerializer().Serialize(new { events = wireEvents });
                    if (File.Exists(fixture))
                        Assert(File.ReadAllText(fixture) == json, "retry preserves the complete desktop batch");
                    else
                        using (var writer = new StreamWriter(new FileStream(fixture, FileMode.CreateNew, FileAccess.Write)))
                            writer.Write(json);
                }
                if (FailuresRemaining > 0)
                {
                    FailuresRemaining--;
                    throw new WebException("Simulated offline failure.");
                }
                var acknowledgements = new List<string>();
                var count = AcknowledgeAll ? events.Count : Math.Max(0, events.Count - 1);
                for (var index = 0; index < count; index++) acknowledgements.Add(events[index].EventId);
                if (WrongAcknowledgement && acknowledgements.Count > 0) acknowledgements[0] = Guid.NewGuid().ToString("D");
                return acknowledgements;
            }
        }

        private sealed class FakeCommandSyncTransport : ICloudSyncTransport, ICloudCommandTransport
        {
            internal IList<MobileStockCommand> Commands { get; private set; }
            internal IList<CommandAcknowledgement> Acknowledgements { get; private set; }

            internal FakeCommandSyncTransport()
            {
                Commands = new List<MobileStockCommand>();
                Acknowledgements = new List<CommandAcknowledgement>();
            }

            public IList<string> Send(Uri endpoint, string bearerToken, IList<CloudSyncEnvelope> events)
            {
                var result = new List<string>();
                foreach (var item in events) result.Add(item.EventId);
                return result;
            }

            public IList<MobileStockCommand> GetMobileStockCommands(Uri server, string bearerToken, int limit)
            {
                return Commands;
            }

            public void AcknowledgeMobileStockCommand(Uri server, string bearerToken, string eventId, string result, string reason)
            {
                Acknowledgements.Add(new CommandAcknowledgement { EventId = eventId, Result = result, Reason = reason });
            }
        }

        private sealed class CommandAcknowledgement
        {
            internal string EventId { get; set; }
            internal string Result { get; set; }
            internal string Reason { get; set; }
        }

        private static long QueryLong(string databasePath, string sql)
        {
            using (var connection = DatabaseInitializer.CreateConnection(databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = sql;
                    return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
            }
        }

        private static string QueryText(string databasePath, string sql)
        {
            using (var connection = DatabaseInitializer.CreateConnection(databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = sql;
                    return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
            }
        }

        private static void Assert(bool condition, string description)
        {
            if (!condition)
                throw new InvalidOperationException("Assertion failed: " + description);
            Console.WriteLine("PASS: " + description);
        }

        private static void Throws<TException>(Action action, string description) where TException : Exception
        {
            try { action(); }
            catch (TException) { Console.WriteLine("PASS: " + description); return; }
            throw new InvalidOperationException("Assertion failed: " + description + " did not throw " + typeof(TException).Name + ".");
        }
    }
}
