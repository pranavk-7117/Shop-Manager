using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.Text;
using System.Web.Script.Serialization;
using GarmentManager.Billing;
using GarmentManager.Data;
using GarmentManager.Inventory;

namespace GarmentManager.Sync
{
    internal sealed class OutboxService
    {
        private readonly string _databasePath;

        internal OutboxService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath))
                throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
        }

        internal long GetPendingCount()
        {
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT COUNT(*) FROM sync_outbox WHERE synced_utc IS NULL";
                    return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                }
            }
        }

        internal IList<SyncOutboxEvent> GetPendingEvents(int limit)
        {
            if (limit < 1 || limit > 500) throw new ArgumentOutOfRangeException("limit");
            var events = new List<SyncOutboxEvent>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT event_id, entity_type, entity_id, payload_json, attempts
FROM sync_outbox WHERE synced_utc IS NULL ORDER BY created_utc, event_id LIMIT @limit";
                    command.Parameters.AddWithValue("@limit", limit);
                    using (var reader = command.ExecuteReader())
                    {
                        while (reader.Read())
                            events.Add(new SyncOutboxEvent
                            {
                                EventId = reader.GetString(0),
                                EntityType = reader.GetString(1),
                                EntityId = reader.GetString(2),
                                PayloadJson = reader.GetString(3),
                                Attempts = reader.GetInt32(4)
                            });
                    }
                }
            }
            return events;
        }

        internal void MarkAttemptFailed(string eventId, string error)
        {
            if (String.IsNullOrWhiteSpace(eventId)) throw new ArgumentException("An event ID is required.", "eventId");
            var safeError = error ?? "Unknown synchronization error.";
            if (safeError.Length > 1000) safeError = safeError.Substring(0, 1000);
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"UPDATE sync_outbox SET attempts = attempts + 1, last_attempt_utc = @attempted,
last_error = @error WHERE event_id = @event AND synced_utc IS NULL";
                    command.Parameters.AddWithValue("@attempted", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                    command.Parameters.AddWithValue("@error", safeError);
                    command.Parameters.AddWithValue("@event", eventId);
                    if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("Pending sync event was not found.");
                }
            }
        }

        internal void MarkSynced(string eventId)
        {
            if (String.IsNullOrWhiteSpace(eventId)) throw new ArgumentException("An event ID is required.", "eventId");
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"UPDATE sync_outbox SET synced_utc = @synced, last_attempt_utc = @attempted,
last_error = NULL, attempts = attempts + 1 WHERE event_id = @event AND synced_utc IS NULL";
                    var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                    command.Parameters.AddWithValue("@synced", now);
                    command.Parameters.AddWithValue("@attempted", now);
                    command.Parameters.AddWithValue("@event", eventId);
                    if (command.ExecuteNonQuery() != 1)
                        throw new InvalidOperationException("Pending sync event was not found or was already acknowledged.");
                    transaction.Commit();
                }
            }
        }

        internal static void AddSaleEvent(SQLiteConnection connection, SQLiteTransaction transaction,
            string eventId, long saleId, string billNumber, string paymentMethod, long totalMinor,
            string createdUtc, IList<SaleLineRecord> lines)
        {
            var payload = "{\"eventId\":\"" + Escape(eventId) + "\",\"entityType\":\"sale\",\"saleId\":" +
                saleId.ToString(CultureInfo.InvariantCulture) + ",\"billNumber\":\"" + Escape(billNumber) +
                "\",\"paymentMethod\":\"" + Escape(paymentMethod) + "\",\"totalMinor\":" +
                totalMinor.ToString(CultureInfo.InvariantCulture) + ",\"createdUtc\":\"" + Escape(createdUtc) + "\",\"lines\":[";
            for (var index = 0; index < lines.Count; index++)
            {
                var line = lines[index];
                if (index > 0) payload += ",";
                payload += "{\"barcode\":\"" + Escape(line.Barcode) + "\",\"productName\":\"" + Escape(line.ProductName) +
                    "\",\"size\":\"" + Escape(line.Size) + "\",\"colour\":\"" + Escape(line.Colour) + "\",\"category\":\"" + Escape(line.Category) +
                    "\",\"quantity\":" + line.Quantity.ToString(CultureInfo.InvariantCulture) +
                    ",\"unitSellingMinor\":" + MoneyMinor(line.UnitSellingPrice).ToString(CultureInfo.InvariantCulture) +
                    ",\"unitCostMinor\":" + (line.UnitCost.HasValue ? MoneyMinor(line.UnitCost.Value).ToString(CultureInfo.InvariantCulture) : "null") +
                    ",\"lineTotalMinor\":" + MoneyMinor(line.LineTotal).ToString(CultureInfo.InvariantCulture) + "}";
            }
            payload += "]}";
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO sync_outbox(event_id, entity_type, entity_id, payload_json, created_utc)
VALUES (@event, 'sale', @entity, @payload, @created)";
                command.Parameters.AddWithValue("@event", eventId);
                command.Parameters.AddWithValue("@entity", saleId.ToString(CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@payload", payload);
                command.Parameters.AddWithValue("@created", createdUtc);
                command.ExecuteNonQuery();
            }
        }

        internal static void AddProductSnapshot(SQLiteConnection connection, SQLiteTransaction transaction, InventoryItem item, string createdUtc, bool archived)
        {
            if (item == null) throw new ArgumentNullException("item");
            var eventId = Guid.NewGuid().ToString("N");
            var payload = "{\"eventId\":\"" + Escape(eventId) + "\",\"schemaVersion\":1,\"createdUtc\":\"" + Escape(createdUtc) +
                "\",\"productId\":" + item.ProductId.ToString(CultureInfo.InvariantCulture) +
                ",\"variantId\":" + item.VariantId.ToString(CultureInfo.InvariantCulture) +
                ",\"barcode\":\"" + Escape(item.Barcode) + "\",\"productName\":\"" + Escape(item.Name) +
                "\",\"description\":\"" + Escape(item.Description) + "\",\"category\":\"" + Escape(item.Category) +
                "\",\"size\":\"" + Escape(item.Size) + "\",\"colour\":\"" + Escape(item.Colour) +
                "\",\"unitCostMinor\":" + (item.CostPrice.HasValue ? MoneyMinor(item.CostPrice.Value).ToString(CultureInfo.InvariantCulture) : "null") +
                ",\"unitSellingMinor\":" + MoneyMinor(item.SellingPrice).ToString(CultureInfo.InvariantCulture) +
                ",\"onHand\":" + item.Quantity.ToString(CultureInfo.InvariantCulture) +
                ",\"lowStockThreshold\":" + item.LowStockThreshold.ToString(CultureInfo.InvariantCulture) +
                ",\"isArchived\":" + (archived ? "true" : "false") + "}";
            AddEvent(connection, transaction, eventId, "product_snapshot", item.VariantId.ToString(CultureInfo.InvariantCulture), payload, createdUtc);
        }

        internal static void AddStockAdjustmentEvent(SQLiteConnection connection, SQLiteTransaction transaction, InventoryItem item,
            int quantityDelta, string reason, string occurredUtc)
        {
            if (item == null) throw new ArgumentNullException("item");
            var eventId = Guid.NewGuid().ToString("N");
            var payload = "{\"eventId\":\"" + Escape(eventId) + "\",\"schemaVersion\":1,\"occurredUtc\":\"" + Escape(occurredUtc) +
                "\",\"variantId\":" + item.VariantId.ToString(CultureInfo.InvariantCulture) +
                ",\"barcode\":\"" + Escape(item.Barcode) + "\",\"quantityDelta\":" + quantityDelta.ToString(CultureInfo.InvariantCulture) +
                ",\"onHandAfter\":" + item.Quantity.ToString(CultureInfo.InvariantCulture) +
                ",\"reason\":\"" + Escape(reason) + "\"}";
            AddEvent(connection, transaction, eventId, "stock_adjustment", item.VariantId.ToString(CultureInfo.InvariantCulture), payload, occurredUtc);
        }

        internal static void AddProductSnapshotForVariant(SQLiteConnection connection, SQLiteTransaction transaction, long variantId, string createdUtc)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"SELECT p.id,v.id,p.name,p.description,p.category,v.size,v.colour,v.barcode,v.cost_price_minor,
v.selling_price_minor,v.on_hand,p.low_stock_threshold,p.is_archived
FROM product_variants v JOIN products p ON p.id=v.product_id WHERE v.id=@id";
                command.Parameters.AddWithValue("@id", variantId);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) throw new InvalidOperationException("Could not build the synchronized inventory snapshot.");
                    var item = new InventoryItem
                    {
                        ProductId = reader.GetInt64(0), VariantId = reader.GetInt64(1), Name = reader.GetString(2), Description = reader.GetString(3), Category = reader.GetString(4),
                        Size = reader.GetString(5), Colour = reader.GetString(6), Barcode = reader.GetString(7),
                        CostPrice = reader.IsDBNull(8) ? (decimal?)null : reader.GetInt64(8) / 100m,
                        SellingPrice = reader.GetInt64(9) / 100m, Quantity = reader.GetInt32(10), LowStockThreshold = reader.GetInt32(11), IsArchived = reader.GetInt32(12) == 1
                    };
                    reader.Close();
                    AddProductSnapshot(connection, transaction, item, createdUtc, item.IsArchived);
                }
            }
        }

        internal static void AddPayloadEvent(SQLiteConnection connection, SQLiteTransaction transaction, string eventId,
            string entityType, string entityId, IDictionary<string, object> payload, string createdUtc)
        {
            if (payload == null) throw new ArgumentNullException("payload");
            var json = new JavaScriptSerializer { MaxJsonLength = 1000000, RecursionLimit = 32 }.Serialize(payload);
            AddEvent(connection, transaction, eventId, entityType, entityId, json, createdUtc);
        }

        private static void AddEvent(SQLiteConnection connection, SQLiteTransaction transaction, string eventId, string entityType, string entityId, string payload, string createdUtc)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO sync_outbox(event_id, entity_type, entity_id, payload_json, created_utc)
VALUES (@event, @type, @entity, @payload, @created)";
                command.Parameters.AddWithValue("@event", eventId);
                command.Parameters.AddWithValue("@type", entityType);
                command.Parameters.AddWithValue("@entity", entityId);
                command.Parameters.AddWithValue("@payload", payload);
                command.Parameters.AddWithValue("@created", createdUtc);
                command.ExecuteNonQuery();
            }
        }

        private static long MoneyMinor(decimal value)
        {
            return checked((long)Decimal.Round(value * 100m, 0, MidpointRounding.AwayFromZero));
        }

        private static string Escape(string value)
        {
            if (value == null) return String.Empty;
            var escaped = new StringBuilder(value.Length + 8);
            foreach (var character in value)
            {
                switch (character)
                {
                    case '\\': escaped.Append("\\\\"); break;
                    case '"': escaped.Append("\\\""); break;
                    case '\b': escaped.Append("\\b"); break;
                    case '\f': escaped.Append("\\f"); break;
                    case '\n': escaped.Append("\\n"); break;
                    case '\r': escaped.Append("\\r"); break;
                    case '\t': escaped.Append("\\t"); break;
                    default:
                        if (character < 0x20)
                            escaped.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
                        else
                            escaped.Append(character);
                        break;
                }
            }
            return escaped.ToString();
        }
    }

    internal sealed class SyncOutboxEvent
    {
        internal string EventId { get; set; }
        internal string EntityType { get; set; }
        internal string EntityId { get; set; }
        internal string PayloadJson { get; set; }
        internal int Attempts { get; set; }
    }
}
