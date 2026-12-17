using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using GarmentManager.Data;
using GarmentManager.Security;
using GarmentManager.Sync;

namespace GarmentManager.Billing
{
    internal sealed class DaySale
    {
        public string Bill { get;set; }
        public string Time { get;set; }
        public string Items { get;set; }
        public string Mode { get;set; }
        public string Amount { get;set; }
    }

    internal sealed class BillingService
    {
        private readonly string _databasePath;
        private readonly AuthenticationService _authentication;

        internal BillingService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath))
                throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
            _authentication = new AuthenticationService(databasePath);
        }

        // Allocate the negotiated total across units without losing a paise on returns.
        internal static IList<SaleLineDraft> PricedLines(SaleDraft draft)
        {
            if (!draft.FinalTotal.HasValue) return draft.Lines;
            long target = MoneyToMinor(draft.FinalTotal.Value, true);
            long original = 0, units = 0;
            foreach (var line in draft.Lines)
            {
                original = checked(original + MoneyToMinor(line.FinalUnitPrice, true) * line.Quantity);
                units += line.Quantity;
            }
            if (target == original) return draft.Lines;
            if (target < units) throw new ArgumentException("Final price must allow at least one paisa per piece.");
            var rows = new List<SaleLineDraft>();
            long assigned = 0, weight = 0, remaining = units;
            foreach (var line in draft.Lines)
            {
                weight = checked(weight + MoneyToMinor(line.FinalUnitPrice, true) * line.Quantity);
                long cumulative = (long)Decimal.Round((decimal)weight / original * target, 0, MidpointRounding.AwayFromZero);
                remaining -= line.Quantity;
                // Keep the exact proportional share unless a piece would receive less than one paisa.
                cumulative = Math.Max(assigned + line.Quantity, Math.Min(target - remaining, cumulative));
                long amount = cumulative - assigned;
                assigned = cumulative;
                int extra = (int)(amount % line.Quantity);
                long each = amount / line.Quantity;
                rows.Add(new SaleLineDraft { Barcode = line.Barcode, Quantity = line.Quantity - extra, FinalUnitPrice = each / 100m });
                if (extra > 0) rows.Add(new SaleLineDraft { Barcode = line.Barcode, Quantity = extra, FinalUnitPrice = (each + 1) / 100m });
            }
            if (rows.Count > 100) throw new ArgumentException("Split this large bill or enter final unit prices.");
            return rows;
        }

        internal SaleRecord CompleteSale(string sessionToken, SaleDraft draft)
        {
            var actor = RequireSaleSession(sessionToken);
            ValidateDraft(draft);
            var requestId = Guid.Parse(draft.RequestId).ToString("N");
            var lines = new List<PreparedLine>();
            var totalMinor = 0L;
            var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var businessDate = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    var existingId = FindSaleIdByRequest(connection, transaction, requestId);
                    if (existingId.HasValue)
                    {
                        var existingOwner = GetSaleOwner(connection, transaction, existingId.Value);
                        if (existingOwner != actor.UserId)
                            throw new UnauthorizedAccessException("The request ID is already associated with another cashier.");
                        transaction.Commit();
                        return ReadSale(connection, existingId.Value, actor.Role);
                    }

                    foreach (var line in PricedLines(draft))
                    {
                        var barcode = line.Barcode.Trim();
                        var unitSellingMinor = MoneyToMinor(line.FinalUnitPrice, true);
                        var lineTotal = checked(unitSellingMinor * line.Quantity);
                        totalMinor = checked(totalMinor + lineTotal);
                        lines.Add(ReadPreparedLine(connection, transaction, barcode, line.Quantity, unitSellingMinor, lineTotal));
                    }
                    if (totalMinor <= 0)
                        throw new ArgumentException("The sale total must be greater than zero.", "draft");

                    var billNumber = NextBillNumber(connection, transaction, businessDate);
                    long saleId;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = @"INSERT INTO sales(bill_number, request_id, cashier_user_id, payment_method, total_minor, created_utc)
VALUES (@bill, @request, @cashier, @payment, @total, @created)";
                        command.Parameters.AddWithValue("@bill", billNumber);
                        command.Parameters.AddWithValue("@request", requestId);
                        command.Parameters.AddWithValue("@cashier", actor.UserId);
                        command.Parameters.AddWithValue("@payment", draft.PaymentMethod == PaymentMethod.Cash ? "Cash" : "UPI");
                        command.Parameters.AddWithValue("@total", totalMinor);
                        command.Parameters.AddWithValue("@created", now);
                        command.ExecuteNonQuery();
                        saleId = Convert.ToInt64(connection.LastInsertRowId, CultureInfo.InvariantCulture);
                    }

                    for (var index = 0; index < lines.Count; index++)
                    {
                        var line = lines[index];
                        using (var command = connection.CreateCommand())
                        {
                            command.Transaction = transaction;
                            command.CommandText = @"UPDATE product_variants SET on_hand = on_hand - @quantity, updated_utc = @updated
WHERE id = @variant AND on_hand >= @quantity";
                            command.Parameters.AddWithValue("@quantity", line.Quantity);
                            command.Parameters.AddWithValue("@updated", now);
                            command.Parameters.AddWithValue("@variant", line.VariantId);
                            if (command.ExecuteNonQuery() != 1)
                                throw new InvalidOperationException("Insufficient stock for " + line.ProductName + " " + line.Size + " / " + line.Colour + ".");
                        }

                        using (var command = connection.CreateCommand())
                        {
                            command.Transaction = transaction;
                            command.CommandText = @"INSERT INTO sale_lines(sale_id, variant_id, barcode_snapshot, product_name_snapshot, size_snapshot, colour_snapshot, quantity, unit_selling_minor, unit_cost_minor, line_total_minor)
VALUES (@sale, @variant, @barcode, @name, @size, @colour, @quantity, @selling, @cost, @total)";
                            command.Parameters.AddWithValue("@sale", saleId);
                            command.Parameters.AddWithValue("@variant", line.VariantId);
                            command.Parameters.AddWithValue("@barcode", line.Barcode);
                            command.Parameters.AddWithValue("@name", line.ProductName);
                            command.Parameters.AddWithValue("@size", line.Size);
                            command.Parameters.AddWithValue("@colour", line.Colour);
                            command.Parameters.AddWithValue("@quantity", line.Quantity);
                            command.Parameters.AddWithValue("@selling", line.UnitSellingMinor);
                            command.Parameters.AddWithValue("@cost", (object)line.UnitCostMinor ?? DBNull.Value);
                            command.Parameters.AddWithValue("@total", line.LineTotalMinor);
                            command.ExecuteNonQuery();
                        }

                        using (var command = connection.CreateCommand())
                        {
                            command.Transaction = transaction;
                            command.CommandText = @"INSERT INTO stock_movements(event_id, variant_id, movement_type, quantity_delta, unit_cost_minor, reason, actor_user_id, created_utc)
VALUES (@event, @variant, 'sale', @delta, @cost, @reason, @actor, @created)";
                            command.Parameters.AddWithValue("@event", requestId + ":" + index.ToString(CultureInfo.InvariantCulture));
                            command.Parameters.AddWithValue("@variant", line.VariantId);
                            command.Parameters.AddWithValue("@delta", -line.Quantity);
                            command.Parameters.AddWithValue("@cost", (object)line.UnitCostMinor ?? DBNull.Value);
                            command.Parameters.AddWithValue("@reason", "Sale " + billNumber);
                            command.Parameters.AddWithValue("@actor", actor.UserId);
                            command.Parameters.AddWithValue("@created", now);
                            command.ExecuteNonQuery();
                        }
                        OutboxService.AddProductSnapshotForVariant(connection, transaction, line.VariantId, now);
                    }

                    var syncLines = new List<SaleLineRecord>();
                    foreach (var line in lines)
                        syncLines.Add(new SaleLineRecord
                        {
                            Barcode = line.Barcode,
                            ProductName = line.ProductName,
                            Size = line.Size,
                            Colour = line.Colour,
                            Category = line.Category,
                            Quantity = line.Quantity,
                            UnitSellingPrice = line.UnitSellingMinor / 100m,
                            UnitCost = line.UnitCostMinor.HasValue ? (decimal?)(line.UnitCostMinor.Value / 100m) : null,
                            LineTotal = line.LineTotalMinor / 100m
                        });
                    OutboxService.AddSaleEvent(connection, transaction, requestId, saleId, billNumber,
                        draft.PaymentMethod == PaymentMethod.Cash ? "Cash" : "UPI", totalMinor, now, syncLines);
                    AuditWriter.Write(connection, transaction, actor.UserId, "sale_completed", "sale", saleId.ToString(CultureInfo.InvariantCulture), "{\"bill\":\"" + billNumber + "\",\"lines\":" + lines.Count.ToString(CultureInfo.InvariantCulture) + "}");
                    transaction.Commit();
                    return ReadSale(connection, saleId, actor.Role);
                }
            }
        }

        internal SaleRecord FindByBillNumber(string sessionToken, string billNumber)
        {
            var actor = RequireSaleSession(sessionToken);
            if (String.IsNullOrWhiteSpace(billNumber))
                return null;
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                long saleId;
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id FROM sales WHERE bill_number = @bill COLLATE NOCASE";
                    command.Parameters.AddWithValue("@bill", billNumber.Trim());
                    var result = command.ExecuteScalar();
                    if (result == null || result == DBNull.Value) return null;
                    saleId = Convert.ToInt64(result, CultureInfo.InvariantCulture);
                }
                return ReadSale(connection, saleId, actor.Role);
            }
        }

        internal void CorrectLastPayment(string token, SaleRecord expected, string target)
        {
            var actor = RequireSaleSession(token);
            if (actor.Role != UserRole.Admin) throw new UnauthorizedAccessException("Administrator required.");
            if ((target != "Cash" && target != "UPI") || target == expected.PaymentLabel)
                throw new ArgumentException("Check payment method.");
            using (var db = DatabaseInitializer.CreateConnection(_databasePath))
            {
                db.Open();
                using (var tx = db.BeginTransaction(IsolationLevel.Serializable))
                using (var cmd = db.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = @"UPDATE sales SET payment_method=@new WHERE id=@id AND id=(SELECT MAX(id) FROM sales)
AND request_id=@request AND payment_method=@old";
                    cmd.Parameters.AddWithValue("@id",expected.Id);
                    cmd.Parameters.AddWithValue("@request",expected.RequestId);
                    cmd.Parameters.AddWithValue("@old",expected.PaymentLabel);
                    cmd.Parameters.AddWithValue("@new",target);
                    if (cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("Bill changed. Review it again.");
                    cmd.CommandText = "SELECT created_utc FROM sales WHERE id=@id";
                    string date = Convert.ToString(cmd.ExecuteScalar());
                    cmd.CommandText = "SELECT COUNT(*) FROM sync_outbox WHERE entity_type='payment_correction' AND entity_id=CAST(@id AS TEXT)";
                    long revision = Convert.ToInt64(cmd.ExecuteScalar())+1;
                    string key = Guid.NewGuid().ToString("N");
                    string json = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(new {
                        eventId=key, billNumber=expected.BillNumber, createdUtc=date, revision=revision,
                        previousMethod=expected.PaymentLabel, paymentMethod=target });
                    cmd.CommandText = @"INSERT INTO sync_outbox(event_id,entity_type,entity_id,payload_json,created_utc)
VALUES(@key,'payment_correction',@id,@json,@now)";
                    cmd.Parameters.AddWithValue("@key",key);
                    cmd.Parameters.AddWithValue("@json",json);
                    cmd.Parameters.AddWithValue("@now",DateTime.UtcNow.ToString("o",CultureInfo.InvariantCulture));
                    cmd.ExecuteNonQuery();
                    AuditWriter.Write(db,tx,actor.UserId,"payment_corrected","sale",expected.Id.ToString(CultureInfo.InvariantCulture),json);
                    tx.Commit();
                }
            }
        }

        internal IList<DaySale> SalesOn(string token,DateTime day)
        {
            RequireSaleSession(token);
            var entries=new List<DaySale>();
            DateTime from=DateTime.SpecifyKind(day.Date,DateTimeKind.Local);
            using(var db=DatabaseInitializer.CreateConnection(_databasePath))
            using(var cmd=db.CreateCommand()){
                db.Open();
                cmd.CommandText=@"SELECT s.bill_number,s.created_utc,s.payment_method,s.total_minor,
GROUP_CONCAT(l.product_name_snapshot || ' ' || l.size_snapshot || ' × ' || l.quantity, ', ')
FROM sales s JOIN sale_lines l ON l.sale_id=s.id WHERE s.created_utc>=@from AND s.created_utc<@until
GROUP BY s.id ORDER BY s.id DESC";
                cmd.Parameters.AddWithValue("@from",from.ToUniversalTime().ToString("o",CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("@until",from.AddDays(1).ToUniversalTime().ToString("o",CultureInfo.InvariantCulture));
                using(var reader=cmd.ExecuteReader())while(reader.Read())
                    entries.Add(new DaySale{ Bill=reader.GetString(0), Time=DateTime.Parse(reader.GetString(1),CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind).ToLocalTime().ToString("hh:mm tt"),
                        Mode=reader.GetString(2),Amount="₹"+(reader.GetInt64(3)/100m).ToString("N2",CultureInfo.GetCultureInfo("en-IN")),Items=reader.GetString(4)});
            }
            return entries;
        }

        internal IList<SaleRecord> GetRecentSales(string sessionToken, int page, int pageSize)
        {
            var actor = RequireSaleSession(sessionToken);
            if (page < 1) throw new ArgumentOutOfRangeException("page");
            if (pageSize < 1 || pageSize > 100) throw new ArgumentOutOfRangeException("pageSize");
            var ids = new List<long>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id FROM sales ORDER BY id DESC LIMIT @limit OFFSET @offset";
                    command.Parameters.AddWithValue("@limit", pageSize);
                    command.Parameters.AddWithValue("@offset", checked((page - 1) * pageSize));
                    using (var reader = command.ExecuteReader())
                        while (reader.Read()) ids.Add(reader.GetInt64(0));
                }

                var records = new List<SaleRecord>();
                foreach (var id in ids) records.Add(ReadSale(connection, id, actor.Role));
                return records;
            }
        }

        internal long GetSalesCount(string sessionToken)
        {
            RequireSaleSession(sessionToken);
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT COUNT(*) FROM sales";
                    return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
            }
        }

        private AuthSession RequireSaleSession(string token)
        {
            var actor = _authentication.ValidateSession(token);
            if (actor == null) throw new UnauthorizedAccessException("A valid signed-in account is required.");
            PermissionPolicy.Require(actor.Role, Permission.CompleteSale);
            return actor;
        }

        private static void ValidateDraft(SaleDraft draft)
        {
            if (draft == null) throw new ArgumentNullException("draft");
            Guid requestId;
            if (!Guid.TryParse(draft.RequestId, out requestId))
                throw new ArgumentException("A valid unique request ID is required.", "draft");
            if (draft.PaymentMethod != PaymentMethod.Cash && draft.PaymentMethod != PaymentMethod.Upi)
                throw new ArgumentOutOfRangeException("draft", "Choose Cash or UPI as the payment method.");
            if (draft.Lines == null || draft.Lines.Count == 0 || draft.Lines.Count > 100)
                throw new ArgumentException("A sale must contain between 1 and 100 cart lines.", "draft");

            var barcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in draft.Lines)
            {
                if (line == null || String.IsNullOrWhiteSpace(line.Barcode) || line.Barcode.Trim().Length > 64)
                    throw new ArgumentException("Every cart line requires a valid barcode.", "draft");
                if (!barcodes.Add(line.Barcode.Trim()))
                    throw new ArgumentException("Each barcode may appear only once in the cart.", "draft");
                if (line.Quantity < 1 || line.Quantity > 1000000)
                    throw new ArgumentOutOfRangeException("draft", "Cart quantities must be positive whole numbers.");
                MoneyToMinor(line.FinalUnitPrice, true);
            }
        }

        private static long? FindSaleIdByRequest(SQLiteConnection connection, SQLiteTransaction transaction, string requestId)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT id FROM sales WHERE request_id = @request";
                command.Parameters.AddWithValue("@request", requestId);
                var result = command.ExecuteScalar();
                return result == null || result == DBNull.Value ? (long?)null : Convert.ToInt64(result, CultureInfo.InvariantCulture);
            }
        }

        private static long GetSaleOwner(SQLiteConnection connection, SQLiteTransaction transaction, long saleId)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT cashier_user_id FROM sales WHERE id = @id";
                command.Parameters.AddWithValue("@id", saleId);
                return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        private static PreparedLine ReadPreparedLine(SQLiteConnection connection, SQLiteTransaction transaction, string barcode, int quantity, long unitSellingMinor, long lineTotalMinor)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"SELECT v.id, p.name, v.size, v.colour, v.barcode, v.cost_price_minor, v.on_hand, p.category
FROM product_variants v JOIN products p ON p.id = v.product_id
WHERE v.barcode = @barcode COLLATE NOCASE AND p.is_archived = 0";
                command.Parameters.AddWithValue("@barcode", barcode);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) throw new InvalidOperationException("No active product matches barcode " + barcode + ".");
                    var available = reader.GetInt32(6);
                    if (available < quantity)
                        throw new InvalidOperationException("Insufficient stock for " + reader.GetString(1) + " " + reader.GetString(2) + " / " + reader.GetString(3) + ". Available: " + available.ToString(CultureInfo.CurrentCulture) + ".");
                    return new PreparedLine
                    {
                        VariantId = reader.GetInt64(0),
                        ProductName = reader.GetString(1),
                        Size = reader.GetString(2),
                        Colour = reader.GetString(3),
                        Barcode = reader.GetString(4),
                        UnitCostMinor = reader.IsDBNull(5) ? (long?)null : reader.GetInt64(5),
                        Category = reader.GetString(7),
                        Quantity = quantity,
                        UnitSellingMinor = unitSellingMinor,
                        LineTotalMinor = lineTotalMinor
                    };
                }
            }
        }

        private static string NextBillNumber(SQLiteConnection connection, SQLiteTransaction transaction, string businessDate)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT OR IGNORE INTO bill_sequences(business_date, next_number) VALUES (@date, 1)";
                command.Parameters.AddWithValue("@date", businessDate);
                command.ExecuteNonQuery();
            }
            long sequence;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT next_number FROM bill_sequences WHERE business_date = @date";
                command.Parameters.AddWithValue("@date", businessDate);
                sequence = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE bill_sequences SET next_number = next_number + 1 WHERE business_date = @date";
                command.Parameters.AddWithValue("@date", businessDate);
                command.ExecuteNonQuery();
            }
            return "GM-" + businessDate + "-" + sequence.ToString("D6", CultureInfo.InvariantCulture);
        }

        private static SaleRecord ReadSale(SQLiteConnection connection, long saleId, UserRole role)
        {
            SaleRecord sale;
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT s.id, s.bill_number, s.request_id, u.display_name, s.payment_method, s.total_minor, s.created_utc
FROM sales s JOIN users u ON u.id = s.cashier_user_id WHERE s.id = @id";
                command.Parameters.AddWithValue("@id", saleId);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    sale = new SaleRecord
                    {
                        Id = reader.GetInt64(0),
                        BillNumber = reader.GetString(1),
                        RequestId = reader.GetString(2),
                        CashierName = reader.GetString(3),
                        PaymentMethod = String.Equals(reader.GetString(4), "UPI", StringComparison.Ordinal) ? PaymentMethod.Upi : PaymentMethod.Cash,
                        PaymentLabel = reader.GetString(4),
                        Total = MinorToMoney(reader.GetInt64(5)),
                        CreatedUtc = DateTime.Parse(reader.GetString(6), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                        Lines = new List<SaleLineRecord>()
                    };
                }
            }

            var canViewProfit = PermissionPolicy.Can(role, Permission.ViewProfit);
            decimal grossProfit = 0m;
            var allCostsKnown = true;
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT id, barcode_snapshot, product_name_snapshot, size_snapshot, colour_snapshot, quantity, unit_selling_minor, unit_cost_minor, line_total_minor
FROM sale_lines WHERE sale_id = @sale ORDER BY id";
                command.Parameters.AddWithValue("@sale", saleId);
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var quantity = reader.GetInt32(5);
                        var unitCost = reader.IsDBNull(7) ? (decimal?)null : MinorToMoney(reader.GetInt64(7));
                        decimal? lineProfit = null;
                        if (unitCost.HasValue)
                        {
                            lineProfit = MinorToMoney(reader.GetInt64(8)) - unitCost.Value * quantity;
                            grossProfit += lineProfit.Value;
                        }
                        else allCostsKnown = false;

                        sale.Lines.Add(new SaleLineRecord
                        {
                            Id = reader.GetInt64(0),
                            Barcode = reader.GetString(1),
                            ProductName = reader.GetString(2),
                            Size = reader.GetString(3),
                            Colour = reader.GetString(4),
                            Quantity = quantity,
                            UnitSellingPrice = MinorToMoney(reader.GetInt64(6)),
                            LineTotal = MinorToMoney(reader.GetInt64(8)),
                            UnitCost = canViewProfit ? unitCost : (decimal?)null,
                            LineProfit = canViewProfit ? lineProfit : (decimal?)null
                        });
                    }
                }
            }
            sale.GrossProfit = canViewProfit && allCostsKnown ? (decimal?)grossProfit : null;
            return sale;
        }

        private static long MoneyToMinor(decimal amount, bool mustBePositive)
        {
            if (amount < 0 || amount > 999999999.99m || (mustBePositive && amount <= 0))
                throw new ArgumentOutOfRangeException("amount", "Final selling price is outside the supported range.");
            var minor = checked((long)Decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero));
            if (mustBePositive && minor <= 0)
                throw new ArgumentOutOfRangeException("amount", "Final selling price must be at least one minor currency unit.");
            return minor;
        }

        private static decimal MinorToMoney(long amount)
        {
            return amount / 100m;
        }

        private sealed class PreparedLine
        {
            internal long VariantId;
            internal string ProductName;
            internal string Size;
            internal string Colour;
            internal string Category;
            internal string Barcode;
            internal int Quantity;
            internal long UnitSellingMinor;
            internal long? UnitCostMinor;
            internal long LineTotalMinor;
        }
    }
}

