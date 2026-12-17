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
    internal sealed class ReturnService
    {
        private readonly string _databasePath;
        private readonly AuthenticationService _authentication;

        internal ReturnService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath)) throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
            _authentication = new AuthenticationService(databasePath);
        }

        internal IList<ReturnableLine> GetReturnableLines(string token, string billNumber)
        {
            RequireSession(token);
            if (String.IsNullOrWhiteSpace(billNumber)) return new List<ReturnableLine>();
            var lines = new List<ReturnableLine>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                long saleId;
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id FROM sales WHERE bill_number = @bill COLLATE NOCASE";
                    command.Parameters.AddWithValue("@bill", billNumber.Trim());
                    var id = command.ExecuteScalar();
                    if (id == null || id == DBNull.Value) return lines;
                    saleId = Convert.ToInt64(id, CultureInfo.InvariantCulture);
                }
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT sl.id, sl.barcode_snapshot, sl.product_name_snapshot, sl.size_snapshot,
sl.colour_snapshot, sl.quantity, sl.unit_selling_minor,
COALESCE((SELECT SUM(rl.quantity) FROM return_lines rl JOIN returns rt ON rt.id = rl.return_id
LEFT JOIN return_reversals rv ON rv.return_id = rt.id WHERE rl.original_sale_line_id = sl.id AND rv.id IS NULL), 0)
FROM sale_lines sl WHERE sl.sale_id = @sale ORDER BY sl.id";
                    command.Parameters.AddWithValue("@sale", saleId);
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                        {
                            var sold = reader.GetInt32(5);
                            var returned = reader.GetInt32(7);
                            lines.Add(new ReturnableLine
                            {
                                SaleLineId = reader.GetInt64(0),
                                Barcode = reader.GetString(1),
                                ProductName = reader.GetString(2),
                                Size = reader.GetString(3),
                                Colour = reader.GetString(4),
                                SoldQuantity = sold,
                                AlreadyReturnedQuantity = returned,
                                RemainingQuantity = sold - returned,
                                UnitRefund = reader.GetInt64(6) / 100m
                            });
                        }
                    }
                }
            }
            return lines;
        }

        internal ReturnRecord Process(string token, ReturnDraft draft)
        {
            var actor = RequireSession(token);
            ValidateDraft(draft);
            var requestId = Guid.Parse(draft.RequestId).ToString("N");
            var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
            var returnDate = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    long? existingId = FindReturnId(connection, transaction, requestId);
                    if (existingId.HasValue)
                    {
                        if (GetReturnOwner(connection, transaction, existingId.Value) != actor.UserId)
                            throw new UnauthorizedAccessException("The request ID is already associated with another cashier.");
                        transaction.Commit();
                        return ReadReturn(connection, existingId.Value);
                    }

                    var saleId = FindSaleId(connection, transaction, draft.OriginalBillNumber);
                    if (!saleId.HasValue) throw new InvalidOperationException("The original bill was not found.");
                    var preparedReturns = new List<PreparedReturnLine>();
                    long returnValueMinor = 0;
                    foreach (var line in draft.Lines)
                    {
                        var prepared = ReadReturnLine(connection, transaction, saleId.Value, line);
                        returnValueMinor = checked(returnValueMinor + checked(prepared.UnitRefundMinor * line.Quantity));
                        prepared.Quantity = line.Quantity;
                        prepared.Condition = line.Condition;
                        prepared.LineRefundMinor = checked(prepared.UnitRefundMinor * line.Quantity);
                        preparedReturns.Add(prepared);
                    }

                    var preparedExchanges = new List<PreparedExchangeLine>();
                    long exchangeValueMinor = 0;
                    if (draft.Type == ReturnType.Exchange)
                    {
                        foreach (var line in draft.ExchangeLines)
                        {
                            var priceMinor = MoneyToMinor(line.FinalUnitPrice);
                            var total = checked(priceMinor * line.Quantity);
                            exchangeValueMinor = checked(exchangeValueMinor + total);
                            preparedExchanges.Add(ReadExchangeLine(connection, transaction, line, priceMinor, total));
                        }
                    }
                    var refundMinor = draft.Type == ReturnType.Return ? returnValueMinor : Math.Max(0, returnValueMinor - exchangeValueMinor);
                    var collectedMinor = draft.Type == ReturnType.Exchange ? Math.Max(0, exchangeValueMinor - returnValueMinor) : 0;
                    var returnNumber = NextReturnNumber(connection, transaction, returnDate);
                    long returnId;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = @"INSERT INTO returns(return_number, request_id, original_sale_id, cashier_user_id,
return_type, settlement_method, refund_minor, collected_minor, reason, created_utc)
VALUES (@number, @request, @sale, @cashier, @type, @method, @refund, @collected, @reason, @created)";
                        command.Parameters.AddWithValue("@number", returnNumber);
                        command.Parameters.AddWithValue("@request", requestId);
                        command.Parameters.AddWithValue("@sale", saleId.Value);
                        command.Parameters.AddWithValue("@cashier", actor.UserId);
                        command.Parameters.AddWithValue("@type", draft.Type == ReturnType.Return ? "Return" : "Exchange");
                        command.Parameters.AddWithValue("@method", draft.SettlementMethod == PaymentMethod.Cash ? "Cash" : "UPI");
                        command.Parameters.AddWithValue("@refund", refundMinor);
                        command.Parameters.AddWithValue("@collected", collectedMinor);
                        command.Parameters.AddWithValue("@reason", draft.Reason.Trim());
                        command.Parameters.AddWithValue("@created", now);
                        command.ExecuteNonQuery();
                        returnId = connection.LastInsertRowId;
                    }

                    for (var index = 0; index < preparedReturns.Count; index++)
                        PersistReturnedLine(connection, transaction, returnId, requestId, actor.UserId, now, preparedReturns[index], index);
                    for (var index = 0; index < preparedExchanges.Count; index++)
                        PersistExchangeLine(connection, transaction, returnId, returnNumber, requestId, actor.UserId, now, preparedExchanges[index], index);

                    var returnEventId = requestId;
                    var returnLines = new List<Dictionary<string, object>>();
                    foreach (var line in preparedReturns)
                        returnLines.Add(new Dictionary<string, object>
                        {
                            { "originalSaleLineId", line.SaleLineId }, { "variantId", line.VariantId }, { "quantity", line.Quantity },
                            { "barcode", line.Barcode }, { "productName", line.ProductName }, { "size", line.Size },
                            { "colour", line.Colour }, { "category", line.Category },
                            { "condition", line.Condition == ReturnedItemCondition.Resalable ? "Resalable" : "Damaged" },
                            { "unitRefundMinor", line.UnitRefundMinor }, { "lineRefundMinor", line.LineRefundMinor },
                            { "unitCostMinor", (object)line.UnitCostMinor ?? null }
                        });
                    var exchangeLines = new List<Dictionary<string, object>>();
                    foreach (var line in preparedExchanges)
                        exchangeLines.Add(new Dictionary<string, object>
                        {
                            { "variantId", line.VariantId }, { "barcode", line.Barcode }, { "productName", line.ProductName },
                            { "size", line.Size }, { "colour", line.Colour }, { "category", line.Category }, { "quantity", line.Quantity },
                            { "unitSellingMinor", line.UnitPriceMinor }, { "unitCostMinor", (object)line.UnitCostMinor ?? null },
                            { "lineTotalMinor", line.LineTotalMinor }
                        });
                    OutboxService.AddPayloadEvent(connection, transaction, returnEventId, "return", returnId.ToString(CultureInfo.InvariantCulture),
                        new Dictionary<string, object>
                        {
                            { "eventId", returnEventId }, { "schemaVersion", 1 }, { "returnNumber", returnNumber },
                            { "originalBillNumber", draft.OriginalBillNumber.Trim() }, { "returnType", draft.Type == ReturnType.Return ? "Return" : "Exchange" },
                            { "settlementMethod", draft.SettlementMethod == PaymentMethod.Cash ? "Cash" : "UPI" },
                            { "refundMinor", refundMinor }, { "collectedMinor", collectedMinor }, { "reason", draft.Reason.Trim() },
                            { "createdUtc", now }, { "lines", returnLines }, { "exchangeLines", exchangeLines }
                        }, now);
                    var changedVariants = new HashSet<long>();
                    foreach (var line in preparedReturns) if (line.Condition == ReturnedItemCondition.Resalable) changedVariants.Add(line.VariantId);
                    foreach (var line in preparedExchanges) changedVariants.Add(line.VariantId);
                    foreach (var variantId in changedVariants) OutboxService.AddProductSnapshotForVariant(connection, transaction, variantId, now);

                    AuditWriter.Write(connection, transaction, actor.UserId,
                        draft.Type == ReturnType.Return ? "sale_returned" : "sale_exchanged", "return",
                        returnId.ToString(CultureInfo.InvariantCulture), "{\"returnNumber\":\"" + returnNumber + "\",\"originalBill\":\"" + draft.OriginalBillNumber.Trim() + "\"}");
                    transaction.Commit();
                    return ReadReturn(connection, returnId);
                }
            }
        }

        internal ReturnRecord FindByReturnNumber(string token, string returnNumber)
        {
            RequireSession(token);
            if (String.IsNullOrWhiteSpace(returnNumber)) return null;
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                long id;
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id FROM returns WHERE return_number = @number COLLATE NOCASE";
                    command.Parameters.AddWithValue("@number", returnNumber.Trim());
                    var result = command.ExecuteScalar();
                    if (result == null || result == DBNull.Value) return null;
                    id = Convert.ToInt64(result, CultureInfo.InvariantCulture);
                }
                return ReadReturn(connection, id);
            }
        }

        internal IList<ReturnRecord> GetRecent(string token, int limit)
        {
            RequireSession(token);
            if (limit < 1 || limit > 100) throw new ArgumentOutOfRangeException("limit");
            var ids = new List<long>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id FROM returns ORDER BY id DESC LIMIT @limit";
                    command.Parameters.AddWithValue("@limit", limit);
                    using (var reader = command.ExecuteReader()) while (reader.Read()) ids.Add(reader.GetInt64(0));
                }
                var records = new List<ReturnRecord>();
                foreach (var id in ids) records.Add(ReadReturn(connection, id));
                return records;
            }
        }

        internal void Reverse(string token, string returnNumber, string reason)
        {
            var actor = RequireSession(token);
            PermissionPolicy.Require(actor.Role, Permission.ManageInventory);
            if (String.IsNullOrWhiteSpace(returnNumber)) throw new ArgumentException("A return number is required.", "returnNumber");
            if (String.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 200) throw new ArgumentException("A reversal reason of 1 to 200 characters is required.", "reason");
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    long returnId;
                    string canonicalNumber;
                    long refundMinor;
                    long collectedMinor;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = @"SELECT r.id, r.return_number, r.refund_minor, r.collected_minor
FROM returns r LEFT JOIN return_reversals rv ON rv.return_id = r.id
WHERE r.return_number = @number COLLATE NOCASE AND rv.id IS NULL";
                        command.Parameters.AddWithValue("@number", returnNumber.Trim());
                        using (var reader = command.ExecuteReader())
                        {
                            if (!reader.Read()) throw new InvalidOperationException("Return was not found or has already been reversed.");
                            returnId = reader.GetInt64(0);
                            canonicalNumber = reader.GetString(1);
                            refundMinor = reader.GetInt64(2);
                            collectedMinor = reader.GetInt64(3);
                        }
                    }

                    var returnMovements = ReadReversalMovements(connection, transaction, returnId, false);
                    var exchangeMovements = ReadReversalMovements(connection, transaction, returnId, true);
                    var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    foreach (var movement in returnMovements)
                    {
                        if (!movement.Resalable) continue;
                        AdjustStock(connection, transaction, movement.VariantId, -movement.Quantity, movement.RequireAvailable, now,
                            "Cannot reverse this return because the resalable quantity is no longer in stock.");
                        InsertMovement(connection, transaction, "reverse:" + returnId.ToString(CultureInfo.InvariantCulture) + ":return:" + movement.LineId.ToString(CultureInfo.InvariantCulture),
                            movement.VariantId, "adjustment", -movement.Quantity, movement.UnitCostMinor, "Reverse return " + canonicalNumber, actor.UserId, now);
                    }
                    foreach (var movement in exchangeMovements)
                    {
                        AdjustStock(connection, transaction, movement.VariantId, movement.Quantity, false, now, "Could not restore exchanged stock.");
                        InsertMovement(connection, transaction, "reverse:" + returnId.ToString(CultureInfo.InvariantCulture) + ":exchange:" + movement.LineId.ToString(CultureInfo.InvariantCulture),
                            movement.VariantId, "return", movement.Quantity, movement.UnitCostMinor, "Reverse exchange " + canonicalNumber, actor.UserId, now);
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = @"INSERT INTO return_reversals(return_id, reversed_by, reason, reversed_refund_minor,
reversed_collected_minor, created_utc) VALUES (@return, @actor, @reason, @refund, @collected, @created)";
                        command.Parameters.AddWithValue("@return", returnId);
                        command.Parameters.AddWithValue("@actor", actor.UserId);
                        command.Parameters.AddWithValue("@reason", reason.Trim());
                        command.Parameters.AddWithValue("@refund", refundMinor);
                        command.Parameters.AddWithValue("@collected", collectedMinor);
                        command.Parameters.AddWithValue("@created", now);
                        command.ExecuteNonQuery();
                    }
                    var reversalEventId = Guid.NewGuid().ToString("N");
                    OutboxService.AddPayloadEvent(connection, transaction, reversalEventId, "return_reversal", returnId.ToString(CultureInfo.InvariantCulture),
                        new Dictionary<string, object>
                        {
                            { "eventId", reversalEventId }, { "schemaVersion", 1 }, { "returnNumber", canonicalNumber },
                            { "occurredUtc", now }, { "reason", reason.Trim() }, { "reversedRefundMinor", refundMinor },
                            { "reversedCollectedMinor", collectedMinor }
                        }, now);
                    var changedVariants = new HashSet<long>();
                    foreach (var movement in returnMovements) if (movement.Resalable) changedVariants.Add(movement.VariantId);
                    foreach (var movement in exchangeMovements) changedVariants.Add(movement.VariantId);
                    foreach (var variantId in changedVariants) OutboxService.AddProductSnapshotForVariant(connection, transaction, variantId, now);
                    AuditWriter.Write(connection, transaction, actor.UserId, "return_reversed", "return",
                        returnId.ToString(CultureInfo.InvariantCulture), "{\"returnNumber\":\"" + canonicalNumber + "\"}");
                    transaction.Commit();
                }
            }
        }

        private AuthSession RequireSession(string token)
        {
            var actor = _authentication.ValidateSession(token);
            if (actor == null) throw new UnauthorizedAccessException("A valid signed-in account is required.");
            PermissionPolicy.Require(actor.Role, Permission.CompleteSale);
            return actor;
        }

        private static void ValidateDraft(ReturnDraft draft)
        {
            if (draft == null) throw new ArgumentNullException("draft");
            Guid request;
            if (!Guid.TryParse(draft.RequestId, out request)) throw new ArgumentException("A valid request ID is required.", "draft");
            if (String.IsNullOrWhiteSpace(draft.OriginalBillNumber) || draft.OriginalBillNumber.Trim().Length > 64)
                throw new ArgumentException("Enter the original bill number.", "draft");
            if (draft.Type != ReturnType.Return && draft.Type != ReturnType.Exchange) throw new ArgumentOutOfRangeException("draft");
            if (draft.SettlementMethod != PaymentMethod.Cash && draft.SettlementMethod != PaymentMethod.Upi) throw new ArgumentOutOfRangeException("draft");
            if (draft.Reason == null || draft.Reason.Trim().Length == 0 || draft.Reason.Trim().Length > 200)
                throw new ArgumentException("A return reason of 1 to 200 characters is required.", "draft");
            if (draft.Lines == null || draft.Lines.Count == 0 || draft.Lines.Count > 100) throw new ArgumentException("Select at least one original sale line.", "draft");
            var originalIds = new HashSet<long>();
            foreach (var line in draft.Lines)
            {
                if (line == null || line.OriginalSaleLineId <= 0 || !originalIds.Add(line.OriginalSaleLineId)) throw new ArgumentException("Return lines must be unique original sale items.", "draft");
                if (line.Quantity < 1 || line.Quantity > 1000000) throw new ArgumentOutOfRangeException("draft", "Return quantity must be a positive whole number.");
                if (line.Condition != ReturnedItemCondition.Resalable && line.Condition != ReturnedItemCondition.Damaged) throw new ArgumentOutOfRangeException("draft");
            }
            if (draft.Type == ReturnType.Return && draft.ExchangeLines != null && draft.ExchangeLines.Count != 0)
                throw new ArgumentException("A return cannot include exchange items.", "draft");
            if (draft.Type == ReturnType.Exchange && (draft.ExchangeLines == null || draft.ExchangeLines.Count == 0 || draft.ExchangeLines.Count > 100))
                throw new ArgumentException("An exchange requires at least one replacement item.", "draft");
            if (draft.ExchangeLines != null)
            {
                var barcodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in draft.ExchangeLines)
                {
                    if (line == null || String.IsNullOrWhiteSpace(line.Barcode) || line.Barcode.Trim().Length > 64 || !barcodes.Add(line.Barcode.Trim()))
                        throw new ArgumentException("Exchange items require unique valid barcodes.", "draft");
                    if (line.Quantity < 1 || line.Quantity > 1000000) throw new ArgumentOutOfRangeException("draft", "Exchange quantity must be positive.");
                    MoneyToMinor(line.FinalUnitPrice);
                }
            }
        }

        private static PreparedReturnLine ReadReturnLine(SQLiteConnection connection, SQLiteTransaction transaction, long saleId, ReturnLineDraft line)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"SELECT sl.variant_id, sl.quantity, sl.unit_selling_minor, sl.unit_cost_minor,
COALESCE((SELECT SUM(rl.quantity) FROM return_lines rl JOIN returns rt ON rt.id = rl.return_id
LEFT JOIN return_reversals rv ON rv.return_id = rt.id WHERE rl.original_sale_line_id = sl.id AND rv.id IS NULL), 0),
sl.barcode_snapshot, sl.product_name_snapshot, sl.size_snapshot, sl.colour_snapshot, p.category
FROM sale_lines sl JOIN product_variants v ON v.id = sl.variant_id JOIN products p ON p.id = v.product_id
WHERE sl.id = @line AND sl.sale_id = @sale";
                command.Parameters.AddWithValue("@line", line.OriginalSaleLineId);
                command.Parameters.AddWithValue("@sale", saleId);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) throw new InvalidOperationException("The selected item does not belong to the original bill.");
                    var remaining = reader.GetInt32(1) - reader.GetInt32(4);
                    if (line.Quantity > remaining) throw new InvalidOperationException("Return quantity exceeds the remaining returnable quantity of " + remaining.ToString(CultureInfo.CurrentCulture) + ".");
                    return new PreparedReturnLine
                    {
                        SaleLineId = line.OriginalSaleLineId,
                        VariantId = reader.GetInt64(0),
                        UnitRefundMinor = reader.GetInt64(2),
                        UnitCostMinor = reader.IsDBNull(3) ? (long?)null : reader.GetInt64(3),
                        Barcode = reader.GetString(5),
                        ProductName = reader.GetString(6),
                        Size = reader.GetString(7),
                        Colour = reader.GetString(8),
                        Category = reader.IsDBNull(9) ? "Uncategorized" : reader.GetString(9)
                    };
                }
            }
        }

        private static List<ReversalMovement> ReadReversalMovements(SQLiteConnection connection, SQLiteTransaction transaction, long returnId, bool exchange)
        {
            var movements = new List<ReversalMovement>();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = exchange
                    ? "SELECT id, variant_id, quantity, unit_cost_minor, 1 FROM exchange_lines WHERE return_id = @return"
                    : "SELECT rl.id, rl.variant_id, rl.quantity, sl.unit_cost_minor, CASE WHEN rl.item_condition = 'Resalable' THEN 1 ELSE 0 END FROM return_lines rl JOIN sale_lines sl ON sl.id = rl.original_sale_line_id WHERE rl.return_id = @return";
                command.Parameters.AddWithValue("@return", returnId);
                using (var reader = command.ExecuteReader())
                    while (reader.Read())
                        movements.Add(new ReversalMovement
                        {
                            LineId = reader.GetInt64(0),
                            VariantId = reader.GetInt64(1),
                            Quantity = reader.GetInt32(2),
                            UnitCostMinor = reader.IsDBNull(3) ? (long?)null : reader.GetInt64(3),
                            Resalable = reader.GetInt32(4) == 1
                        });
            }
            return movements;
        }

        private static void AdjustStock(SQLiteConnection connection, SQLiteTransaction transaction, long variantId, int delta,
            bool requireAvailable, string now, string failureMessage)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = requireAvailable
                    ? "UPDATE product_variants SET on_hand = on_hand + @delta, updated_utc = @now WHERE id = @variant AND on_hand >= -@delta"
                    : "UPDATE product_variants SET on_hand = on_hand + @delta, updated_utc = @now WHERE id = @variant";
                command.Parameters.AddWithValue("@delta", delta);
                command.Parameters.AddWithValue("@now", now);
                command.Parameters.AddWithValue("@variant", variantId);
                if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException(failureMessage);
            }
        }

        private static PreparedExchangeLine ReadExchangeLine(SQLiteConnection connection, SQLiteTransaction transaction, ExchangeLineDraft line, long priceMinor, long totalMinor)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"SELECT v.id, v.on_hand, v.cost_price_minor, v.barcode, p.name, v.size, v.colour, p.category
FROM product_variants v JOIN products p ON p.id = v.product_id WHERE v.barcode = @barcode COLLATE NOCASE AND p.is_archived = 0";
                command.Parameters.AddWithValue("@barcode", line.Barcode.Trim());
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) throw new InvalidOperationException("No active replacement product matches barcode " + line.Barcode.Trim() + ".");
                    var available = reader.GetInt32(1);
                    if (line.Quantity > available) throw new InvalidOperationException("Insufficient replacement stock. Available: " + available.ToString(CultureInfo.CurrentCulture) + ".");
                    return new PreparedExchangeLine
                    {
                        VariantId = reader.GetInt64(0),
                        Barcode = reader.GetString(3),
                        ProductName = reader.GetString(4),
                        Size = reader.GetString(5),
                        Colour = reader.GetString(6),
                        Category = reader.IsDBNull(7) ? "Uncategorized" : reader.GetString(7),
                        Quantity = line.Quantity,
                        UnitPriceMinor = priceMinor,
                        UnitCostMinor = reader.IsDBNull(2) ? (long?)null : reader.GetInt64(2),
                        LineTotalMinor = totalMinor
                    };
                }
            }
        }

        private static void PersistReturnedLine(SQLiteConnection connection, SQLiteTransaction transaction, long returnId,
            string requestId, long actorUserId, string now, PreparedReturnLine line, int index)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO return_lines(return_id, original_sale_line_id, variant_id, quantity,
item_condition, unit_refund_minor, line_refund_minor) VALUES (@return, @saleLine, @variant, @quantity, @condition, @unit, @total)";
                command.Parameters.AddWithValue("@return", returnId);
                command.Parameters.AddWithValue("@saleLine", line.SaleLineId);
                command.Parameters.AddWithValue("@variant", line.VariantId);
                command.Parameters.AddWithValue("@quantity", line.Quantity);
                command.Parameters.AddWithValue("@condition", line.Condition == ReturnedItemCondition.Resalable ? "Resalable" : "Damaged");
                command.Parameters.AddWithValue("@unit", line.UnitRefundMinor);
                command.Parameters.AddWithValue("@total", line.LineRefundMinor);
                command.ExecuteNonQuery();
            }
            if (line.Condition == ReturnedItemCondition.Resalable)
            {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "UPDATE product_variants SET on_hand = on_hand + @qty, updated_utc = @now WHERE id = @variant";
                    command.Parameters.AddWithValue("@qty", line.Quantity);
                    command.Parameters.AddWithValue("@now", now);
                    command.Parameters.AddWithValue("@variant", line.VariantId);
                    if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("Could not restore returned stock.");
                }
                InsertMovement(connection, transaction, requestId + ":return:" + index.ToString(CultureInfo.InvariantCulture),
                    line.VariantId, "return", line.Quantity, line.UnitCostMinor, "Resalable customer return", actorUserId, now);
            }
        }

        private static void PersistExchangeLine(SQLiteConnection connection, SQLiteTransaction transaction, long returnId,
            string returnNumber, string requestId, long actorUserId, string now, PreparedExchangeLine line, int index)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO exchange_lines(return_id, variant_id, barcode_snapshot, product_name_snapshot,
size_snapshot, colour_snapshot, quantity, unit_selling_minor, unit_cost_minor, line_total_minor)
VALUES (@return, @variant, @barcode, @name, @size, @colour, @qty, @price, @cost, @total)";
                command.Parameters.AddWithValue("@return", returnId);
                command.Parameters.AddWithValue("@variant", line.VariantId);
                command.Parameters.AddWithValue("@barcode", line.Barcode);
                command.Parameters.AddWithValue("@name", line.ProductName);
                command.Parameters.AddWithValue("@size", line.Size);
                command.Parameters.AddWithValue("@colour", line.Colour);
                command.Parameters.AddWithValue("@qty", line.Quantity);
                command.Parameters.AddWithValue("@price", line.UnitPriceMinor);
                command.Parameters.AddWithValue("@cost", (object)line.UnitCostMinor ?? DBNull.Value);
                command.Parameters.AddWithValue("@total", line.LineTotalMinor);
                command.ExecuteNonQuery();
            }
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE product_variants SET on_hand = on_hand - @qty, updated_utc = @now WHERE id = @variant AND on_hand >= @qty";
                command.Parameters.AddWithValue("@qty", line.Quantity);
                command.Parameters.AddWithValue("@now", now);
                command.Parameters.AddWithValue("@variant", line.VariantId);
                if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("Insufficient replacement stock for " + line.ProductName + ".");
            }
            InsertMovement(connection, transaction, "exchange:" + requestId + ":" + index.ToString(CultureInfo.InvariantCulture),
                line.VariantId, "sale", -line.Quantity, line.UnitCostMinor, "Exchange " + returnNumber, actorUserId, now);
        }

        private static void InsertMovement(SQLiteConnection connection, SQLiteTransaction transaction, string eventId,
            long variantId, string type, int delta, long? unitCostMinor, string reason, long actorUserId, string now)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO stock_movements(event_id, variant_id, movement_type, quantity_delta,
unit_cost_minor, reason, actor_user_id, created_utc) VALUES (@event, @variant, @type, @delta, @cost, @reason, @actor, @created)";
                command.Parameters.AddWithValue("@event", eventId);
                command.Parameters.AddWithValue("@variant", variantId);
                command.Parameters.AddWithValue("@type", type);
                command.Parameters.AddWithValue("@delta", delta);
                command.Parameters.AddWithValue("@cost", (object)unitCostMinor ?? DBNull.Value);
                command.Parameters.AddWithValue("@reason", reason);
                command.Parameters.AddWithValue("@actor", actorUserId);
                command.Parameters.AddWithValue("@created", now);
                command.ExecuteNonQuery();
            }
        }

        private static long? FindReturnId(SQLiteConnection connection, SQLiteTransaction transaction, string requestId)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT id FROM returns WHERE request_id = @request";
                command.Parameters.AddWithValue("@request", requestId);
                var result = command.ExecuteScalar();
                return result == null || result == DBNull.Value ? (long?)null : Convert.ToInt64(result, CultureInfo.InvariantCulture);
            }
        }

        private static long GetReturnOwner(SQLiteConnection connection, SQLiteTransaction transaction, long returnId)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT cashier_user_id FROM returns WHERE id = @id";
                command.Parameters.AddWithValue("@id", returnId);
                return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        private static long? FindSaleId(SQLiteConnection connection, SQLiteTransaction transaction, string billNumber)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT id FROM sales WHERE bill_number = @bill COLLATE NOCASE";
                command.Parameters.AddWithValue("@bill", billNumber.Trim());
                var result = command.ExecuteScalar();
                return result == null || result == DBNull.Value ? (long?)null : Convert.ToInt64(result, CultureInfo.InvariantCulture);
            }
        }

        private static string NextReturnNumber(SQLiteConnection connection, SQLiteTransaction transaction, string date)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT OR IGNORE INTO return_sequences(business_date, next_number) VALUES (@date, 1)";
                command.Parameters.AddWithValue("@date", date);
                command.ExecuteNonQuery();
            }
            long sequence;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT next_number FROM return_sequences WHERE business_date = @date";
                command.Parameters.AddWithValue("@date", date);
                sequence = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                command.CommandText = "UPDATE return_sequences SET next_number = next_number + 1 WHERE business_date = @date";
                command.ExecuteNonQuery();
            }
            return "RT-" + date + "-" + sequence.ToString("D6", CultureInfo.InvariantCulture);
        }

        private static ReturnRecord ReadReturn(SQLiteConnection connection, long id)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"SELECT r.return_number, s.bill_number, u.display_name, r.return_type,
r.settlement_method, r.refund_minor, r.collected_minor, r.reason,
CASE WHEN rv.id IS NULL THEN 0 ELSE 1 END
FROM returns r JOIN sales s ON s.id = r.original_sale_id JOIN users u ON u.id = r.cashier_user_id
LEFT JOIN return_reversals rv ON rv.return_id = r.id WHERE r.id = @id";
                command.Parameters.AddWithValue("@id", id);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    var refund = reader.GetInt64(5) / 100m;
                    var collected = reader.GetInt64(6) / 100m;
                    return new ReturnRecord
                    {
                        ReturnNumber = reader.GetString(0),
                        OriginalBillNumber = reader.GetString(1),
                        CashierName = reader.GetString(2),
                        Type = String.Equals(reader.GetString(3), "Exchange", StringComparison.Ordinal) ? ReturnType.Exchange : ReturnType.Return,
                        SettlementMethod = String.Equals(reader.GetString(4), "UPI", StringComparison.Ordinal) ? PaymentMethod.Upi : PaymentMethod.Cash,
                        Refund = refund,
                        Collected = collected,
                        Difference = collected - refund,
                        Reason = reader.GetString(7),
                        IsReversed = reader.GetInt32(8) == 1
                    };
                }
            }
        }

        private static long MoneyToMinor(decimal amount)
        {
            if (amount <= 0 || amount > 999999999.99m) throw new ArgumentOutOfRangeException("amount", "Exchange price is outside the supported range.");
            var minor = checked((long)Decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero));
            if (minor <= 0) throw new ArgumentOutOfRangeException("amount", "Exchange price must be at least one minor currency unit.");
            return minor;
        }

        private sealed class PreparedReturnLine
        {
            internal long SaleLineId;
            internal long VariantId;
            internal int Quantity;
            internal ReturnedItemCondition Condition;
            internal long UnitRefundMinor;
            internal long LineRefundMinor;
            internal long? UnitCostMinor;
            internal string Barcode;
            internal string ProductName;
            internal string Size;
            internal string Colour;
            internal string Category;
        }

        private sealed class PreparedExchangeLine
        {
            internal long VariantId;
            internal string Barcode;
            internal string ProductName;
            internal string Size;
            internal string Colour;
            internal string Category;
            internal int Quantity;
            internal long UnitPriceMinor;
            internal long? UnitCostMinor;
            internal long LineTotalMinor;
        }

        private sealed class ReversalMovement
        {
            internal long LineId;
            internal long VariantId;
            internal int Quantity;
            internal long? UnitCostMinor;
            internal bool Resalable;
            internal bool RequireAvailable = true;
        }
    }
}
