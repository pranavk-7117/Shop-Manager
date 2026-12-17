using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.Text;
using GarmentManager.Data;
using GarmentManager.Security;
using GarmentManager.Sync;

namespace GarmentManager.Analytics
{
    internal sealed class AnalyticsService
    {
        private readonly string _databasePath;
        private readonly AuthenticationService _authentication;

        internal AnalyticsService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath)) throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
            _authentication = new AuthenticationService(databasePath);
        }

        internal List<string> VendorNames(string token)
        {
            RequireAdmin(token);
            var options=new List<string>();
            using(var db=DatabaseInitializer.CreateConnection(_databasePath)){
                db.Open();
                using(var cmd=db.CreateCommand()){
                    cmd.CommandText="SELECT DISTINCT substr(description,1,instr(description,' — ')-1) FROM business_expenses WHERE category='Vendor' AND instr(description,' — ')>1 ORDER BY 1 COLLATE NOCASE";
                    using(var rows=cmd.ExecuteReader())while(rows.Read())options.Add(rows.GetString(0));
                }
            }
            return options;
        }

        internal void AddExpense(string token, string category, decimal amount, string description, DateTime occurredLocal)
        {
            var actor = RequireAdmin(token);
            if (String.IsNullOrWhiteSpace(category) || category.Trim().Length > 80) throw new ArgumentException("Expense category must contain 1 to 80 characters.", "category");
            if (description != null && description.Length > 500) throw new ArgumentException("Expense description cannot exceed 500 characters.", "description");
            var minor = MoneyToMinor(amount);
            var eventTime = occurredLocal.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(occurredLocal, DateTimeKind.Local) : occurredLocal;
            var occurredUtc = eventTime.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
            var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var eventId = Guid.NewGuid().ToString("N");
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"INSERT INTO business_expenses(event_id, category, amount_minor, description, actor_user_id, occurred_utc, created_utc)
VALUES (@event, @category, @amount, @description, @actor, @occurred, @created)";
                    command.Parameters.AddWithValue("@event", eventId);
                    command.Parameters.AddWithValue("@category", category.Trim());
                    command.Parameters.AddWithValue("@amount", minor);
                    command.Parameters.AddWithValue("@description", (description ?? String.Empty).Trim());
                    command.Parameters.AddWithValue("@actor", actor.UserId);
                    command.Parameters.AddWithValue("@occurred", occurredUtc);
                    command.Parameters.AddWithValue("@created", now);
                    command.ExecuteNonQuery();
                    OutboxService.AddPayloadEvent(connection, transaction, eventId, "expense", connection.LastInsertRowId.ToString(CultureInfo.InvariantCulture),
                        new Dictionary<string, object>
                        {
                            { "eventId", eventId }, { "schemaVersion", 1 }, { "category", category.Trim() }, { "amountMinor", minor },
                            { "description", (description ?? String.Empty).Trim() }, { "occurredUtc", occurredUtc }
                        }, occurredUtc);
                    AuditWriter.Write(connection, transaction, actor.UserId, "expense_recorded", "expense", Convert.ToString(connection.LastInsertRowId, CultureInfo.InvariantCulture), "{\"category\":\"" + Escape(category.Trim()) + "\"}");
                    transaction.Commit();
                }
            }
        }

        internal BusinessReport GetReport(string token, DateTime fromDate, DateTime toDate)
        {
            var actor = _authentication.ValidateSession(token);
            if (actor == null) throw new UnauthorizedAccessException("A valid signed-in account is required.");
            PermissionPolicy.Require(actor.Role, Permission.ViewProfit);
            var from = fromDate.Date;
            var to = toDate.Date;
            if (from > to || to > DateTime.Today || (to - from).TotalDays > 1825)
                throw new ArgumentOutOfRangeException("fromDate", "Choose a valid date range ending today or earlier, up to five years.");
            var startUtc = DateTime.SpecifyKind(from, DateTimeKind.Local).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
            var endUtc = DateTime.SpecifyKind(to.AddDays(1), DateTimeKind.Local).ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);

            var report = new BusinessReport { FromDate = from, ToDate = to };
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT COUNT(*), COALESCE(SUM(total_minor),0),
COALESCE(SUM(CASE WHEN payment_method = 'Cash' THEN total_minor ELSE 0 END),0),
COALESCE(SUM(CASE WHEN payment_method = 'UPI' THEN total_minor ELSE 0 END),0)
FROM sales WHERE created_utc >= @start AND created_utc < @end";
                    BindRange(command, startUtc, endUtc);
                    using (var reader = command.ExecuteReader())
                    {
                        reader.Read();
                        report.SaleCount = reader.GetInt64(0);
                        report.GrossSales = FromMinor(reader.GetInt64(1));
                        report.CashNet = FromMinor(reader.GetInt64(2));
                        report.UpiNet = FromMinor(reader.GetInt64(3));
                    }
                }

                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT COUNT(*),
COALESCE(SUM(CASE WHEN return_type = 'Exchange' THEN 1 ELSE 0 END),0),
COALESCE(SUM(refund_minor),0), COALESCE(SUM(collected_minor),0),
COALESCE(SUM(CASE WHEN settlement_method = 'Cash' THEN collected_minor - refund_minor ELSE 0 END),0),
COALESCE(SUM(CASE WHEN settlement_method = 'UPI' THEN collected_minor - refund_minor ELSE 0 END),0)
FROM returns r WHERE created_utc >= @start AND created_utc < @end
AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)";
                    BindRange(command, startUtc, endUtc);
                    using (var reader = command.ExecuteReader())
                    {
                        reader.Read();
                        report.ReturnCount = reader.GetInt64(0);
                        report.ExchangeCount = reader.GetInt64(1);
                        report.Refunds = FromMinor(reader.GetInt64(2));
                        report.CashNet += FromMinor(reader.GetInt64(4));
                        report.UpiNet += FromMinor(reader.GetInt64(5));
                    }
                }

                var exchangeSalesMinor = Sum(connection, @"SELECT COALESCE(SUM(el.line_total_minor),0) FROM exchange_lines el
JOIN returns r ON r.id = el.return_id WHERE r.created_utc >= @start AND r.created_utc < @end
AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)", startUtc, endUtc);
                var returnCreditMinor = Sum(connection, @"SELECT COALESCE(SUM(rl.line_refund_minor),0) FROM return_lines rl
JOIN returns r ON r.id = rl.return_id WHERE r.created_utc >= @start AND r.created_utc < @end
AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)", startUtc, endUtc);
                report.NetSales = report.GrossSales + FromMinor(exchangeSalesMinor - returnCreditMinor);
                var expenseMinor = Sum(connection, "SELECT COALESCE(SUM(amount_minor),0) FROM business_expenses WHERE occurred_utc >= @start AND occurred_utc < @end", startUtc, endUtc);
                report.Expenses = FromMinor(expenseMinor);

                var profit = Sum(connection, @"SELECT COALESCE(SUM(sl.line_total_minor - sl.unit_cost_minor * sl.quantity),0)
FROM sale_lines sl JOIN sales s ON s.id = sl.sale_id WHERE s.created_utc >= @start AND s.created_utc < @end", startUtc, endUtc);
                var exchangeProfit = Sum(connection, @"SELECT COALESCE(SUM(el.line_total_minor - el.unit_cost_minor * el.quantity),0)
FROM exchange_lines el JOIN returns r ON r.id = el.return_id WHERE r.created_utc >= @start AND r.created_utc < @end
AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)", startUtc, endUtc);
                var returnAdjustment = Sum(connection, @"SELECT COALESCE(SUM(-rl.line_refund_minor +
CASE WHEN rl.item_condition = 'Resalable' THEN sl.unit_cost_minor * rl.quantity ELSE 0 END),0)
FROM return_lines rl JOIN returns r ON r.id = rl.return_id JOIN sale_lines sl ON sl.id = rl.original_sale_line_id
WHERE r.created_utc >= @start AND r.created_utc < @end
AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)", startUtc, endUtc);
                var missingSaleCosts = Count(connection, @"SELECT COUNT(*) FROM sale_lines sl JOIN sales s ON s.id = sl.sale_id
WHERE sl.unit_cost_minor IS NULL AND s.created_utc >= @start AND s.created_utc < @end", startUtc, endUtc);
                var missingExchangeCosts = Count(connection, @"SELECT COUNT(*) FROM exchange_lines el JOIN returns r ON r.id = el.return_id
WHERE el.unit_cost_minor IS NULL AND r.created_utc >= @start AND r.created_utc < @end
AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)", startUtc, endUtc);
                var missingReturnCosts = Count(connection, @"SELECT COUNT(*) FROM return_lines rl JOIN returns r ON r.id = rl.return_id
JOIN sale_lines sl ON sl.id = rl.original_sale_line_id WHERE sl.unit_cost_minor IS NULL AND r.created_utc >= @start AND r.created_utc < @end
AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)", startUtc, endUtc);
                if (missingSaleCosts + missingExchangeCosts + missingReturnCosts == 0)
                {
                    report.GrossProfit = FromMinor(profit + exchangeProfit + returnAdjustment);
                    report.OperatingProfitEstimate = report.GrossProfit.Value - report.Expenses;
                }
                else
                {
                    report.GrossProfit = null;
                    report.OperatingProfitEstimate = null;
                }

                report.StockValue = FromMinor(Sum(connection, "SELECT COALESCE(SUM(on_hand * cost_price_minor),0) FROM product_variants WHERE cost_price_minor IS NOT NULL", null, null));
                report.VariantsWithUnknownCost = Count(connection, "SELECT COUNT(*) FROM product_variants WHERE on_hand > 0 AND cost_price_minor IS NULL", null, null);
                report.TopProducts = GetTopProducts(connection, startUtc, endUtc);
                report.Categories = GetCategories(connection, startUtc, endUtc);
                report.ExpenseCategories = GetExpenseCategories(connection, startUtc, endUtc);
                report.Trends = GetTrends(connection, startUtc, endUtc);
                report.LowStock = GetLowStock(connection);
            }
            return report;
        }

        private AuthSession RequireAdmin(string token)
        {
            var actor = _authentication.ValidateSession(token);
            if (actor == null) throw new UnauthorizedAccessException("A valid signed-in account is required.");
            PermissionPolicy.Require(actor.Role, Permission.ManageInventory);
            return actor;
        }

        private static IList<ReportProductRow> GetTopProducts(SQLiteConnection connection, string start, string end)
        {
            var rows = new List<ReportProductRow>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT product_name, size, colour, SUM(quantity), SUM(amount_minor)
FROM (
 SELECT sl.product_name_snapshot product_name, sl.size_snapshot size, sl.colour_snapshot colour, sl.quantity quantity, sl.line_total_minor amount_minor
 FROM sale_lines sl JOIN sales s ON s.id = sl.sale_id WHERE s.created_utc >= @start AND s.created_utc < @end
 UNION ALL
 SELECT sl.product_name_snapshot, sl.size_snapshot, sl.colour_snapshot, -rl.quantity, -rl.line_refund_minor
 FROM return_lines rl JOIN returns r ON r.id = rl.return_id JOIN sale_lines sl ON sl.id = rl.original_sale_line_id
 WHERE r.created_utc >= @start AND r.created_utc < @end AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)
 UNION ALL
 SELECT el.product_name_snapshot, el.size_snapshot, el.colour_snapshot, el.quantity, el.line_total_minor
 FROM exchange_lines el JOIN returns r ON r.id = el.return_id WHERE r.created_utc >= @start AND r.created_utc < @end
 AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)
) GROUP BY product_name, size, colour ORDER BY SUM(amount_minor) DESC, SUM(quantity) DESC LIMIT 10";
                BindRange(command, start, end);
                using (var reader = command.ExecuteReader()) while (reader.Read()) rows.Add(new ReportProductRow { ProductName = reader.GetString(0), Size = reader.GetString(1), Colour = reader.GetString(2), NetQuantity = reader.GetInt64(3), NetSales = FromMinor(reader.GetInt64(4)) });
            }
            return rows;
        }

        private static IList<ReportCategoryRow> GetCategories(SQLiteConnection connection, string start, string end)
        {
            var rows = new List<ReportCategoryRow>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT category, SUM(quantity), SUM(amount_minor) FROM (
 SELECT p.category, sl.quantity quantity, sl.line_total_minor amount_minor FROM sale_lines sl JOIN sales s ON s.id = sl.sale_id JOIN product_variants v ON v.id = sl.variant_id JOIN products p ON p.id = v.product_id WHERE s.created_utc >= @start AND s.created_utc < @end
 UNION ALL
 SELECT p.category, -rl.quantity, -rl.line_refund_minor FROM return_lines rl JOIN returns r ON r.id = rl.return_id JOIN product_variants v ON v.id = rl.variant_id JOIN products p ON p.id = v.product_id WHERE r.created_utc >= @start AND r.created_utc < @end AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)
 UNION ALL
 SELECT p.category, el.quantity, el.line_total_minor FROM exchange_lines el JOIN returns r ON r.id = el.return_id JOIN product_variants v ON v.id = el.variant_id JOIN products p ON p.id = v.product_id WHERE r.created_utc >= @start AND r.created_utc < @end AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)
) GROUP BY category ORDER BY SUM(amount_minor) DESC";
                BindRange(command, start, end);
                using (var reader = command.ExecuteReader()) while (reader.Read()) rows.Add(new ReportCategoryRow { Category = reader.GetString(0), Quantity = reader.GetInt64(1), NetSales = FromMinor(reader.GetInt64(2)) });
            }
            return rows;
        }

        private static IList<ReportTrendRow> GetTrends(SQLiteConnection connection, string start, string end)
        {
            var rows = new List<ReportTrendRow>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT day, SUM(net_minor), SUM(profit_minor), SUM(missing_cost) FROM (
 SELECT date(s.created_utc, 'localtime') day, sl.line_total_minor net_minor,
 CASE WHEN sl.unit_cost_minor IS NULL THEN 0 ELSE sl.line_total_minor - sl.unit_cost_minor * sl.quantity END profit_minor,
 CASE WHEN sl.unit_cost_minor IS NULL THEN 1 ELSE 0 END missing_cost
 FROM sale_lines sl JOIN sales s ON s.id = sl.sale_id WHERE s.created_utc >= @start AND s.created_utc < @end
 UNION ALL
 SELECT date(r.created_utc, 'localtime'), el.line_total_minor,
 CASE WHEN el.unit_cost_minor IS NULL THEN 0 ELSE el.line_total_minor - el.unit_cost_minor * el.quantity END,
 CASE WHEN el.unit_cost_minor IS NULL THEN 1 ELSE 0 END
 FROM exchange_lines el JOIN returns r ON r.id = el.return_id WHERE r.created_utc >= @start AND r.created_utc < @end AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)
 UNION ALL
 SELECT date(r.created_utc, 'localtime'), -rl.line_refund_minor,
 -rl.line_refund_minor + CASE WHEN rl.item_condition = 'Resalable' AND sl.unit_cost_minor IS NOT NULL THEN sl.unit_cost_minor * rl.quantity ELSE 0 END,
 CASE WHEN sl.unit_cost_minor IS NULL THEN 1 ELSE 0 END
 FROM return_lines rl JOIN returns r ON r.id = rl.return_id JOIN sale_lines sl ON sl.id = rl.original_sale_line_id WHERE r.created_utc >= @start AND r.created_utc < @end AND NOT EXISTS (SELECT 1 FROM return_reversals rv WHERE rv.return_id = r.id)
) GROUP BY day ORDER BY day";
                BindRange(command, start, end);
                using (var reader = command.ExecuteReader()) while (reader.Read()) rows.Add(new ReportTrendRow { Date = reader.GetString(0), NetSales = FromMinor(reader.GetInt64(1)), GrossProfit = reader.GetInt64(3) == 0 ? (decimal?)FromMinor(reader.GetInt64(2)) : null });
            }
            return rows;
        }

        private static IList<ReportExpenseRow> GetExpenseCategories(SQLiteConnection connection, string start, string end)
        {
            var rows = new List<ReportExpenseRow>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT category, COUNT(*), SUM(amount_minor) FROM business_expenses
WHERE occurred_utc >= @start AND occurred_utc < @end GROUP BY category ORDER BY SUM(amount_minor) DESC";
                BindRange(command, start, end);
                using (var reader = command.ExecuteReader()) while (reader.Read()) rows.Add(new ReportExpenseRow { Category = reader.GetString(0), EntryCount = reader.GetInt64(1), Amount = FromMinor(reader.GetInt64(2)) });
            }
            return rows;
        }

        private static IList<ReportLowStockRow> GetLowStock(SQLiteConnection connection)
        {
            var rows = new List<ReportLowStockRow>();
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT p.name, v.size, v.colour, v.barcode, v.on_hand, p.low_stock_threshold
FROM product_variants v JOIN products p ON p.id = v.product_id WHERE p.is_archived = 0 AND v.on_hand <= p.low_stock_threshold
ORDER BY v.on_hand, p.name COLLATE NOCASE LIMIT 100";
                using (var reader = command.ExecuteReader()) while (reader.Read()) rows.Add(new ReportLowStockRow { ProductName = reader.GetString(0), Size = reader.GetString(1), Colour = reader.GetString(2), Barcode = reader.GetString(3), Quantity = reader.GetInt32(4), Threshold = reader.GetInt32(5) });
            }
            return rows;
        }

        private static void BindRange(SQLiteCommand command, string start, string end)
        {
            if (start != null) command.Parameters.AddWithValue("@start", start);
            if (end != null) command.Parameters.AddWithValue("@end", end);
        }

        private static long Sum(SQLiteConnection connection, string sql, string start, string end)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = sql;
                BindRange(command, start, end);
                return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        private static long Count(SQLiteConnection connection, string sql, string start, string end)
        {
            return Sum(connection, sql, start, end);
        }

        private static long MoneyToMinor(decimal amount)
        {
            if (amount <= 0 || amount > 999999999.99m) throw new ArgumentOutOfRangeException("amount", "Expense must be greater than zero and within the supported range.");
            return checked((long)Decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero));
        }

        private static decimal FromMinor(long amount) { return amount / 100m; }

        private static string Escape(string value)
        {
            var escaped = new StringBuilder(value.Length + 8);
            foreach (var character in value)
            {
                switch (character)
                {
                    case '\\': escaped.Append("\\\\"); break;
                    case '"': escaped.Append("\\\""); break;
                    case '\n': escaped.Append("\\n"); break;
                    case '\r': escaped.Append("\\r"); break;
                    case '\t': escaped.Append("\\t"); break;
                    default:
                        if (character < 0x20) escaped.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        else escaped.Append(character);
                        break;
                }
            }
            return escaped.ToString();
        }
    }
}
