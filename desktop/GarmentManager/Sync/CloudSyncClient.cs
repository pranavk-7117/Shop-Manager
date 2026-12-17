using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Web.Script.Serialization;
using GarmentManager.Inventory;

namespace GarmentManager.Sync
{
    internal interface ICloudSyncTransport
    {
        IList<string> Send(Uri endpoint, string bearerToken, IList<CloudSyncEnvelope> events);
    }

    internal sealed class MobileStockCommand
    {
        internal string EventId { get; set; }
        internal string EntityType { get; set; }
        internal string Barcode { get; set; }
        internal int QuantityDelta { get; set; }
        internal string Reason { get; set; }
        internal ProductDraft Product { get; set; }
        internal IList<VariantDraft> Variants { get; set; }
    }

    internal interface ICloudCommandTransport
    {
        IList<MobileStockCommand> GetMobileStockCommands(Uri server, string bearerToken, int limit);
        void AcknowledgeMobileStockCommand(Uri server, string bearerToken, string eventId, string result, string reason);
    }

    internal sealed class CloudSyncEnvelope
    {
        internal string EventId { get; set; }
        internal string EntityType { get; set; }
        internal object Payload { get; set; }
    }

    internal sealed class CloudSyncResult
    {
        internal int Sent { get; set; }
        internal int Acknowledged { get; set; }
        internal string Status { get; set; }
    }

    internal sealed class CloudSyncClient
    {
        private readonly OutboxService _outbox;
        private readonly ICloudSyncTransport _transport;
        private readonly ICloudCommandTransport _commandTransport;

        internal CloudSyncClient(OutboxService outbox, ICloudSyncTransport transport)
        {
            if (outbox == null) throw new ArgumentNullException("outbox");
            if (transport == null) throw new ArgumentNullException("transport");
            _outbox = outbox;
            _transport = transport;
            _commandTransport = transport as ICloudCommandTransport;
        }

        internal int ApplyIncomingStockCommands(string serverAddress, string bearerToken, ProductService products, string localAdminToken, int limit)
        {
            if (_commandTransport == null) throw new InvalidOperationException("The configured transport cannot receive cloud commands.");
            if (products == null) throw new ArgumentNullException("products");
            if (String.IsNullOrWhiteSpace(localAdminToken)) throw new ArgumentException("A local administrator session is required.", "localAdminToken");
            var server = ValidateServerAddress(serverAddress);
            var commands = _commandTransport.GetMobileStockCommands(server, bearerToken, limit);
            var acknowledged = 0;
            foreach (var command in commands)
            {
                MobileStockCommandResult applied;
                if (command.EntityType == "mobile_stock_adjustment")
                    applied = products.ApplyMobileStockCommand(localAdminToken, command.EventId, command.Barcode, command.QuantityDelta, command.Reason);
                else if (command.EntityType == "mobile_product_creation")
                    applied = products.ApplyMobileProductCommand(localAdminToken, command.EventId, command.Product, command.Variants);
                else
                    throw new InvalidDataException("The cloud returned an unsupported command type.");
                _commandTransport.AcknowledgeMobileStockCommand(server, bearerToken, command.EventId, applied.Applied ? "applied" : "rejected", applied.Reason ?? String.Empty);
                acknowledged++;
            }
            return acknowledged;
        }

        internal CloudSyncResult SendPending(string serverAddress, string bearerToken, int limit)
        {
            var endpoint = ValidateEndpoint(serverAddress);
            if (String.IsNullOrWhiteSpace(bearerToken) || bearerToken.Length > 512)
                throw new ArgumentException("A valid cloud access token is required.", "bearerToken");
            if (limit < 1 || limit > 100) throw new ArgumentOutOfRangeException("limit");

            var pending = _outbox.GetPendingEvents(limit);
            if (pending.Count == 0) return new CloudSyncResult { Status = "No pending events." };

            var serializer = new JavaScriptSerializer { MaxJsonLength = 1000000, RecursionLimit = 32 };
            var envelopes = new List<CloudSyncEnvelope>();
            foreach (var item in pending)
            {
                Guid parsed;
                if (!Guid.TryParse(item.EventId, out parsed))
                    throw new InvalidDataException("A queued synchronization event has an invalid ID.");
                object payload;
                try { payload = serializer.DeserializeObject(item.PayloadJson); }
                catch (ArgumentException error) { throw new InvalidDataException("A queued synchronization event contains invalid JSON.", error); }
                if (!(payload is Dictionary<string, object>))
                    throw new InvalidDataException("A queued synchronization event payload must be a JSON object.");
                envelopes.Add(new CloudSyncEnvelope { EventId = parsed.ToString("D"), EntityType = item.EntityType, Payload = payload });
            }

            IList<string> acknowledgements;
            try
            {
                acknowledgements = _transport.Send(endpoint, bearerToken, envelopes);
                ValidateAcknowledgements(envelopes, acknowledgements);
            }
            catch (Exception error)
            {
                foreach (var item in pending)
                    _outbox.MarkAttemptFailed(item.EventId, SafeError(error));
                return new CloudSyncResult { Sent = pending.Count, Acknowledged = 0, Status = "Sync failed; events remain queued. " + SafeError(error) };
            }

            foreach (var item in pending) _outbox.MarkSynced(item.EventId);
            return new CloudSyncResult { Sent = pending.Count, Acknowledged = pending.Count, Status = "Cloud acknowledged " + pending.Count.ToString(CultureInfo.InvariantCulture) + " event(s)." };
        }

        internal static Uri ValidateEndpoint(string serverAddress)
        {
            return new Uri(ValidateServerAddress(serverAddress), "sync/events");
        }

        internal static Uri ValidateServerAddress(string serverAddress)
        {
            Uri server;
            var value = (serverAddress ?? String.Empty).Trim();
            if (!Uri.TryCreate(value.TrimEnd('/') + "/", UriKind.Absolute, out server) ||
                !String.Equals(server.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                !String.IsNullOrEmpty(server.UserInfo) || !String.IsNullOrEmpty(server.Query) || !String.IsNullOrEmpty(server.Fragment))
                throw new ArgumentException("Cloud synchronization requires a valid HTTPS server address.", "serverAddress");
            return server;
        }

        private static void ValidateAcknowledgements(IList<CloudSyncEnvelope> sent, IList<string> acknowledged)
        {
            if (acknowledged == null || acknowledged.Count != sent.Count)
                throw new InvalidDataException("The cloud did not acknowledge the complete batch.");
            var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in sent) expected.Add(item.EventId);
            foreach (var id in acknowledged)
                if (String.IsNullOrWhiteSpace(id) || !expected.Remove(id))
                    throw new InvalidDataException("The cloud acknowledgement did not match the sent batch.");
            if (expected.Count != 0) throw new InvalidDataException("The cloud acknowledgement omitted one or more events.");
        }

        private static string SafeError(Exception error)
        {
            var message = error == null ? "Unknown transport error." : error.Message;
            if (message.Length > 500) message = message.Substring(0, 500);
            return message;
        }
    }

    internal sealed class HttpCloudSyncTransport : ICloudSyncTransport, ICloudCommandTransport
    {
        internal HttpCloudSyncTransport()
        {
            // Do not negotiate obsolete protocols on the Windows 7 shop PC.
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
        }

        public IList<string> Send(Uri endpoint, string bearerToken, IList<CloudSyncEnvelope> events)
        {
            var serializer = new JavaScriptSerializer { MaxJsonLength = 1000000, RecursionLimit = 32 };
            var wireEvents = new List<Dictionary<string, object>>();
            foreach (var item in events)
                wireEvents.Add(new Dictionary<string, object> { { "event_id", item.EventId }, { "entity_type", item.EntityType }, { "payload", item.Payload } });
            var bytes = Encoding.UTF8.GetBytes(serializer.Serialize(new Dictionary<string, object> { { "events", wireEvents } }));
            var request = (HttpWebRequest)WebRequest.Create(endpoint);
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.Accept = "application/json";
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearerToken;
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            request.Proxy = WebRequest.DefaultWebProxy;
            request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                var result = serializer.DeserializeObject(reader.ReadToEnd()) as Dictionary<string, object>;
                var ids = result == null ? null : result["acknowledged_event_ids"] as object[];
                if (ids == null) throw new InvalidDataException("The cloud response did not contain acknowledged event IDs.");
                var output = new List<string>();
                foreach (var id in ids) output.Add(Convert.ToString(id, CultureInfo.InvariantCulture));
                return output;
            }
        }

        public IList<MobileStockCommand> GetMobileStockCommands(Uri server, string bearerToken, int limit)
        {
            if (limit < 1 || limit > 100) throw new ArgumentOutOfRangeException("limit");
            var request = (HttpWebRequest)WebRequest.Create(new Uri(server, "sync/mobile-stock-commands?limit=" + limit.ToString(CultureInfo.InvariantCulture)));
            request.Method = "GET";
            request.Accept = "application/json";
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearerToken;
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                var serializer = new JavaScriptSerializer { MaxJsonLength = 1000000, RecursionLimit = 32 };
                var body = serializer.DeserializeObject(reader.ReadToEnd()) as Dictionary<string, object>;
                var items = body == null ? null : body["items"] as object[];
                if (items == null) throw new InvalidDataException("The cloud command response is invalid.");
                var commands = new List<MobileStockCommand>();
                foreach (var raw in items)
                {
                    var row = raw as Dictionary<string, object>;
                    var payload = row == null ? null : row["payload"] as Dictionary<string, object>;
                    if (row == null || payload == null) throw new InvalidDataException("The cloud command payload is invalid.");
                    var eventId = Convert.ToString(row["eventId"], CultureInfo.InvariantCulture);
                    var entityType = Convert.ToString(row.ContainsKey("entityType") ? row["entityType"] : null, CultureInfo.InvariantCulture);
                    Guid parsed;
                    var embedded = Convert.ToString(payload.ContainsKey("eventId") ? payload["eventId"] : null, CultureInfo.InvariantCulture);
                    if (!Guid.TryParse(eventId, out parsed) || !String.Equals(parsed.ToString("N"), (embedded ?? String.Empty).Replace("-", String.Empty), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The cloud command event ID is invalid.");
                    var command = new MobileStockCommand { EventId = parsed.ToString("D"), EntityType = entityType };
                    if (entityType == "mobile_stock_adjustment")
                    {
                        var deltaValue = payload.ContainsKey("quantityDelta") ? payload["quantityDelta"] : null;
                        if (!(deltaValue is int) && !(deltaValue is long)) throw new InvalidDataException("The cloud stock quantity is invalid.");
                        var delta = Convert.ToInt32(deltaValue, CultureInfo.InvariantCulture);
                        var barcode = Convert.ToString(payload.ContainsKey("barcode") ? payload["barcode"] : null, CultureInfo.InvariantCulture);
                        var reason = Convert.ToString(payload.ContainsKey("reason") ? payload["reason"] : null, CultureInfo.InvariantCulture);
                        if (String.IsNullOrWhiteSpace(barcode) || String.IsNullOrWhiteSpace(reason) || delta == 0 || Math.Abs((long)delta) > 1000000)
                            throw new InvalidDataException("The cloud stock command fields are invalid.");
                        command.Barcode = barcode;
                        command.QuantityDelta = delta;
                        command.Reason = reason;
                    }
                    else if (entityType == "mobile_product_creation")
                    {
                        var variants = payload.ContainsKey("variants") ? payload["variants"] as object[] : null;
                        var reviewed = payload.ContainsKey("reviewedByAdmin") && payload["reviewedByAdmin"] is bool && (bool)payload["reviewedByAdmin"];
                        if (!reviewed || variants == null || variants.Length == 0 || variants.Length > 100)
                            throw new InvalidDataException("The cloud product command has not been reviewed or has invalid variants.");
                        command.Product = new ProductDraft
                        {
                            Name = Convert.ToString(payload.ContainsKey("productName") ? payload["productName"] : null, CultureInfo.InvariantCulture),
                            Description = Convert.ToString(payload.ContainsKey("description") ? payload["description"] : null, CultureInfo.InvariantCulture),
                            Category = Convert.ToString(payload.ContainsKey("category") ? payload["category"] : null, CultureInfo.InvariantCulture),
                            LowStockThreshold = ReadInt(payload, "lowStockThreshold")
                        };
                        command.Variants = new List<VariantDraft>();
                        foreach (var rawVariant in variants)
                        {
                            var variant = rawVariant as Dictionary<string, object>;
                            if (variant == null) throw new InvalidDataException("A cloud product variant is invalid.");
                            command.Variants.Add(new VariantDraft
                            {
                                Size = Convert.ToString(variant.ContainsKey("size") ? variant["size"] : null, CultureInfo.InvariantCulture),
                                Colour = Convert.ToString(variant.ContainsKey("colour") ? variant["colour"] : null, CultureInfo.InvariantCulture),
                                InitialQuantity = ReadInt(variant, "initialQuantity"),
                                CostPrice = ReadMoney(variant, "costMinor", true),
                                SellingPrice = ReadMoney(variant, "sellingMinor", false).Value
                            });
                        }
                    }
                    else throw new InvalidDataException("The cloud command type is unsupported.");
                    commands.Add(command);
                }
                return commands;
            }
        }

        public void AcknowledgeMobileStockCommand(Uri server, string bearerToken, string eventId, string result, string reason)
        {
            if (result != "applied" && result != "rejected") throw new ArgumentException("Command result is invalid.", "result");
            reason = reason ?? String.Empty;
            if (reason.Length > 240) reason = reason.Substring(0, 240);
            Guid parsed;
            if (!Guid.TryParse(eventId, out parsed)) throw new ArgumentException("Command ID is invalid.", "eventId");
            var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(new Dictionary<string, object> { { "result", result }, { "reason", reason } }));
            var request = (HttpWebRequest)WebRequest.Create(new Uri(server, "sync/mobile-stock-commands/" + parsed.ToString("D") + "/ack"));
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.Accept = "application/json";
            request.Headers[HttpRequestHeader.Authorization] = "Bearer " + bearerToken;
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            {
                var body = new JavaScriptSerializer().DeserializeObject(reader.ReadToEnd()) as Dictionary<string, object>;
                if (body == null || Convert.ToString(body["status"], CultureInfo.InvariantCulture) != result || Convert.ToString(body["reason"], CultureInfo.InvariantCulture) != reason)
                    throw new InvalidDataException("The cloud did not confirm the stock command result.");
            }
        }

        private static int ReadInt(Dictionary<string, object> data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value) || (!(value is int) && !(value is long)))
                throw new InvalidDataException("The cloud product command contains an invalid integer field.");
            var converted = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            if (converted < Int32.MinValue || converted > Int32.MaxValue) throw new InvalidDataException("The cloud product command integer is outside the supported range.");
            return (int)converted;
        }

        private static decimal? ReadMoney(Dictionary<string, object> data, string key, bool allowNull)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null)
            {
                if (allowNull) return null;
                throw new InvalidDataException("The cloud product command is missing a price.");
            }
            if (!(value is int) && !(value is long)) throw new InvalidDataException("The cloud product command price is invalid.");
            var minor = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            if (minor < (allowNull ? 0 : 1) || minor > 9000000000000000L) throw new InvalidDataException("The cloud product command price is outside the supported range.");
            return minor / 100m;
        }
    }
}
