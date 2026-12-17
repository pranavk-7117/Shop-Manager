using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using GarmentManager.Data;

namespace GarmentManager.Sync
{
    internal sealed class CloudAccountSettings
    {
        internal string ServerAddress { get; set; }
        internal string StoreId { get; set; }
        internal string Username { get; set; }
    }

    internal sealed class CloudAccountSession
    {
        internal string ServerAddress { get; set; }
        internal string Token { get; set; }
        internal DateTime ExpiresUtc { get; set; }
    }

    internal sealed class CloudAccountService
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("GarmentManager.CloudToken.v1");
        private readonly string _databasePath;

        internal CloudAccountService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath)) throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
        }

        internal CloudAccountSettings GetSettings()
        {
            return new CloudAccountSettings
            {
                ServerAddress = ReadSetting("cloud_server"),
                StoreId = ReadSetting("cloud_store_id"),
                Username = ReadSetting("cloud_username")
            };
        }

        internal CloudAccountSession GetSession()
        {
            var settings = GetSettings();
            var protectedToken = ReadSetting("cloud_token_dpapi");
            var expiryText = ReadSetting("cloud_token_expires_utc");
            if (String.IsNullOrWhiteSpace(settings.ServerAddress) || String.IsNullOrWhiteSpace(protectedToken) || String.IsNullOrWhiteSpace(expiryText)) return null;
            DateTime expiry;
            if (!DateTime.TryParse(expiryText, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out expiry) || expiry.ToUniversalTime() <= DateTime.UtcNow) return null;
            try
            {
                var protectedBytes = Convert.FromBase64String(protectedToken);
                var clear = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
                return new CloudAccountSession { ServerAddress = settings.ServerAddress, Token = Encoding.UTF8.GetString(clear), ExpiresUtc = expiry.ToUniversalTime() };
            }
            catch (CryptographicException) { return null; }
            catch (FormatException) { return null; }
        }

        internal CloudAccountSession Login(string serverAddress, string storeId, string username, string password)
        {
            var serverUri = CloudSyncClient.ValidateServerAddress(serverAddress);
            Guid storeGuid;
            if (!Guid.TryParse(storeId, out storeGuid)) throw new ArgumentException("Store ID must be the UUID created during cloud setup.", "storeId");
            if (String.IsNullOrWhiteSpace(username) || username.Trim().Length > 48) throw new ArgumentException("Enter the cloud administrator username.", "username");
            if (String.IsNullOrEmpty(password) || password.Length < 10 || password.Length > 256) throw new ArgumentException("Enter the cloud password.", "password");

            CheckStore(ReadSetting("cloud_store_id"), storeGuid);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            var serializer = new JavaScriptSerializer();
            var body = serializer.Serialize(new Dictionary<string, object> { { "store_id", storeGuid.ToString("D") }, { "username", username.Trim() }, { "password", password } });
            var bytes = Encoding.UTF8.GetBytes(body);
            var request = (HttpWebRequest)WebRequest.Create(new Uri(serverUri, "auth/login"));
            request.Method = "POST";
            request.ContentType = "application/json; charset=utf-8";
            request.Accept = "application/json";
            request.Timeout = 10000;
            request.ReadWriteTimeout = 10000;
            request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);

            Dictionary<string, object> response;
            using (var webResponse = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(webResponse.GetResponseStream(), Encoding.UTF8))
                response = serializer.DeserializeObject(reader.ReadToEnd()) as Dictionary<string, object>;
            if (response == null || !response.ContainsKey("access_token") || !response.ContainsKey("expires_at"))
                throw new InvalidDataException("The cloud login response is missing its session details.");
            var token = Convert.ToString(response["access_token"], CultureInfo.InvariantCulture);
            DateTime expires;
            if (String.IsNullOrWhiteSpace(token) || !DateTime.TryParse(Convert.ToString(response["expires_at"], CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out expires) || expires.ToUniversalTime() <= DateTime.UtcNow)
                throw new InvalidDataException("The cloud login response contains an invalid or expired session.");

            SaveSession(serverAddress.Trim().TrimEnd('/'), storeGuid.ToString("D"), username.Trim(), token, expires.ToUniversalTime());
            return new CloudAccountSession { ServerAddress = serverAddress.Trim().TrimEnd('/'), Token = token, ExpiresUtc = expires.ToUniversalTime() };
        }

        private static void CheckStore(string linkedStore, Guid requested)
        {
            Guid existing;
            if (!String.IsNullOrEmpty(linkedStore) && (!Guid.TryParse(linkedStore, out existing) || existing != requested))
                throw new InvalidOperationException("This database is linked to a different cloud store. Use its original Store ID to keep sales and stock separate.");
        }

        internal void ClearSession()
        {
            SaveSetting("cloud_token_dpapi", String.Empty);
            SaveSetting("cloud_token_expires_utc", String.Empty);
        }

        private void SaveSession(string server, string storeId, string username, string token, DateTime expires)
        {
            var encrypted = Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser));
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    // A second login could have completed during the HTTPS request.
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "SELECT setting_value FROM app_settings WHERE setting_key = 'cloud_store_id'";
                        CheckStore(Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture), Guid.Parse(storeId));
                    }
                    SaveSetting(connection, transaction, "cloud_server", server);
                    SaveSetting(connection, transaction, "cloud_store_id", storeId);
                    SaveSetting(connection, transaction, "cloud_username", username);
                    SaveSetting(connection, transaction, "cloud_token_dpapi", encrypted);
                    SaveSetting(connection, transaction, "cloud_token_expires_utc", expires.ToString("o", CultureInfo.InvariantCulture));
                    transaction.Commit();
                }
            }
        }

        private string ReadSetting(string key)
        {
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            using (var command = connection.CreateCommand())
            {
                connection.Open();
                command.CommandText = "SELECT setting_value FROM app_settings WHERE setting_key = @key";
                command.Parameters.AddWithValue("@key", key);
                return Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        private void SaveSetting(string key, string value)
        {
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    SaveSetting(connection, transaction, key, value);
                    transaction.Commit();
                }
            }
        }

        private static void SaveSetting(SQLiteConnection connection, SQLiteTransaction transaction, string key, string value)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO app_settings(setting_key, setting_value) VALUES (@key, @value)
ON CONFLICT(setting_key) DO UPDATE SET setting_value = excluded.setting_value";
                command.Parameters.AddWithValue("@key", key);
                command.Parameters.AddWithValue("@value", value ?? String.Empty);
                command.ExecuteNonQuery();
            }
        }
    }
}
