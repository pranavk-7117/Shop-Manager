using System;
using System.Data.SQLite;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using GarmentManager.Data;

namespace GarmentManager.Security
{
    internal sealed class AuthenticationService
    {
        private static readonly string DummyCredentialHash = PasswordHasher.Hash(Guid.NewGuid().ToString("N"));
        private readonly string _databasePath;

        internal AuthenticationService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath))
                throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
            DatabaseInitializer.InitializeAt(_databasePath);
        }

        internal AuthSession LoginWithPassword(string username, string password)
        {
            return Login(username, password, false);
        }

        internal AuthSession LoginWithPin(string username, string pin)
        {
            return Login(username, pin, true);
        }

        internal AuthSession ValidateSession(string token)
        {
            if (String.IsNullOrWhiteSpace(token))
                return null;

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT u.id, u.username, u.display_name, u.role, s.expires_utc
FROM auth_sessions s JOIN users u ON u.id = s.user_id
WHERE s.token_hash = @tokenHash AND s.revoked_utc IS NULL AND s.expires_utc > @now AND u.is_active = 1";
                    command.Parameters.Add("@tokenHash", System.Data.DbType.Binary).Value = HashToken(token);
                    command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                    using (var reader = command.ExecuteReader())
                    {
                        if (!reader.Read())
                            return null;
                        return new AuthSession
                        {
                            Token = token,
                            UserId = reader.GetInt64(0),
                            Username = reader.GetString(1),
                            DisplayName = reader.GetString(2),
                            Role = ParseRole(reader.GetString(3)),
                            ExpiresUtc = DateTime.Parse(reader.GetString(4), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
                        };
                    }
                }
            }
        }

        internal void Logout(string token)
        {
            if (String.IsNullOrWhiteSpace(token))
                return;

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction())
                {
                    long? actorId = null;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "SELECT user_id FROM auth_sessions WHERE token_hash = @tokenHash AND revoked_utc IS NULL";
                        command.Parameters.Add("@tokenHash", System.Data.DbType.Binary).Value = HashToken(token);
                        var result = command.ExecuteScalar();
                        if (result != null && result != DBNull.Value)
                            actorId = Convert.ToInt64(result, CultureInfo.InvariantCulture);
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "UPDATE auth_sessions SET revoked_utc = @now WHERE token_hash = @tokenHash AND revoked_utc IS NULL";
                        command.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture));
                        command.Parameters.Add("@tokenHash", System.Data.DbType.Binary).Value = HashToken(token);
                        var changed = command.ExecuteNonQuery();
                        if (changed > 0)
                            AuditWriter.Write(connection, transaction, actorId, "logout", "session", null, "{}");
                    }

                    transaction.Commit();
                }
            }
        }

        private AuthSession Login(string username, string credential, bool usePin)
        {
            var normalizedUsername = (username ?? String.Empty).Trim();
            if (String.IsNullOrEmpty(normalizedUsername))
                return null;

            if (normalizedUsername.Length > 48)
                normalizedUsername = normalizedUsername.Substring(0, 48);

            if (String.IsNullOrEmpty(credential) || credential.Length > 256 || (usePin && !IsValidPin(credential)))
            {
                RecordFailedLogin(normalizedUsername);
                return null;
            }

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                var now = DateTime.UtcNow;
                var lockedUntil = ReadLockedUntil(connection, normalizedUsername);
                if (lockedUntil.HasValue && lockedUntil.Value > now)
                {
                    RecordThrottledLogin(connection, normalizedUsername);
                    return null;
                }

                long userId = 0;
                string displayName = null;
                string role = null;
                string passwordHash = null;
                string pinHash = null;
                bool active = false;
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id, display_name, role, password_hash, pin_hash, is_active FROM users WHERE username = @username";
                    command.Parameters.AddWithValue("@username", normalizedUsername);
                    using (var reader = command.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            userId = reader.GetInt64(0);
                            displayName = reader.GetString(1);
                            role = reader.GetString(2);
                            passwordHash = reader.GetString(3);
                            pinHash = reader.IsDBNull(4) ? null : reader.GetString(4);
                            active = reader.GetInt32(5) == 1;
                        }
                    }
                }

                var storedHash = userId == 0 ? DummyCredentialHash : (usePin ? pinHash : passwordHash);
                var credentialValid = PasswordHasher.Verify(credential, storedHash ?? DummyCredentialHash);
                if (userId == 0 || !active || !credentialValid)
                {
                    RecordFailedLogin(connection, normalizedUsername);
                    return null;
                }

                var expires = now.AddHours(12);
                var token = CreateToken();
                using (var transaction = connection.BeginTransaction())
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "DELETE FROM login_throttles WHERE username_key = @username";
                        command.Parameters.AddWithValue("@username", normalizedUsername);
                        command.ExecuteNonQuery();
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "UPDATE users SET last_login_utc = @now WHERE id = @userId";
                        command.Parameters.AddWithValue("@now", now.ToString("o", CultureInfo.InvariantCulture));
                        command.Parameters.AddWithValue("@userId", userId);
                        command.ExecuteNonQuery();
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO auth_sessions(token_hash, user_id, issued_utc, expires_utc, last_seen_utc) VALUES (@tokenHash, @userId, @issued, @expires, @seen)";
                        command.Parameters.Add("@tokenHash", System.Data.DbType.Binary).Value = HashToken(token);
                        command.Parameters.AddWithValue("@userId", userId);
                        command.Parameters.AddWithValue("@issued", now.ToString("o", CultureInfo.InvariantCulture));
                        command.Parameters.AddWithValue("@expires", expires.ToString("o", CultureInfo.InvariantCulture));
                        command.Parameters.AddWithValue("@seen", now.ToString("o", CultureInfo.InvariantCulture));
                        command.ExecuteNonQuery();
                    }

                    AuditWriter.Write(connection, transaction, userId, usePin ? "pin_login" : "password_login", "user", userId.ToString(CultureInfo.InvariantCulture), "{}");
                    transaction.Commit();
                }

                return new AuthSession
                {
                    Token = token,
                    UserId = userId,
                    Username = normalizedUsername,
                    DisplayName = displayName,
                    Role = ParseRole(role),
                    ExpiresUtc = expires
                };
            }
        }

        private void RecordFailedLogin(string username)
        {
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                RecordFailedLogin(connection, username);
            }
        }

        private static void RecordFailedLogin(SQLiteConnection connection, string username)
        {
            var now = DateTime.UtcNow;
            var key = username.ToLowerInvariant();
            using (var transaction = connection.BeginTransaction())
            {
                var failures = 0;
                var windowStarted = now;
                var expiredLock = false;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "SELECT failure_count, window_started_utc, locked_until_utc FROM login_throttles WHERE username_key = @username";
                    command.Parameters.AddWithValue("@username", key);
                    using (var reader = command.ExecuteReader())
                    {
                        if (reader.Read())
                        {
                            failures = reader.GetInt32(0);
                            windowStarted = DateTime.Parse(reader.GetString(1), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
                            if (!reader.IsDBNull(2))
                                expiredLock = DateTime.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind) <= now;
                        }
                    }
                }

                if (expiredLock || windowStarted.AddMinutes(10) <= now)
                    failures = 0;
                failures++;
                var newWindowStart = failures == 1 ? now : windowStarted;
                var lockedUntil = failures >= 5 ? (object)now.AddMinutes(5).ToString("o", CultureInfo.InvariantCulture) : DBNull.Value;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"INSERT OR REPLACE INTO login_throttles(username_key, failure_count, window_started_utc, locked_until_utc)
VALUES (@username, @failures, @window, @lockedUntil)";
                    command.Parameters.AddWithValue("@username", key);
                    command.Parameters.AddWithValue("@failures", failures);
                    command.Parameters.AddWithValue("@window", newWindowStart.ToString("o", CultureInfo.InvariantCulture));
                    command.Parameters.AddWithValue("@lockedUntil", lockedUntil);
                    command.ExecuteNonQuery();
                }

                AuditWriter.Write(connection, transaction, null, "login_failed", "user", key, "{}");
                transaction.Commit();
            }
        }

        private static DateTime? ReadLockedUntil(SQLiteConnection connection, string username)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "SELECT locked_until_utc FROM login_throttles WHERE username_key = @username";
                command.Parameters.AddWithValue("@username", username.ToLowerInvariant());
                var value = command.ExecuteScalar();
                if (value == null || value == DBNull.Value)
                    return null;
                return DateTime.Parse(Convert.ToString(value, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
            }
        }

        private static void RecordThrottledLogin(SQLiteConnection connection, string username)
        {
            using (var transaction = connection.BeginTransaction())
            {
                AuditWriter.Write(connection, transaction, null, "login_throttled", "user", username.ToLowerInvariant(), "{}");
                transaction.Commit();
            }
        }

        private static bool IsValidPin(string pin)
        {
            if (pin.Length < 4 || pin.Length > 8)
                return false;
            foreach (var character in pin)
                if (character < '0' || character > '9')
                    return false;
            return true;
        }

        private static string CreateToken()
        {
            var bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create())
                random.GetBytes(bytes);
            return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static byte[] HashToken(string token)
        {
            using (var sha = SHA256.Create())
                return sha.ComputeHash(Encoding.UTF8.GetBytes(token));
        }

        private static UserRole ParseRole(string role)
        {
            return String.Equals(role, "admin", StringComparison.Ordinal) ? UserRole.Admin : UserRole.Cashier;
        }
    }
}
