using System;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using GarmentManager.Data;

namespace GarmentManager.Security
{
    internal sealed class UserService
    {
        private readonly string _databasePath;
        private readonly AuthenticationService _authentication;

        internal UserService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath))
                throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
            _authentication = new AuthenticationService(databasePath);
        }

        internal System.Collections.Generic.List<string> LoginAccounts()
        {
            var accounts=new System.Collections.Generic.List<string>();
            using(var db=DatabaseInitializer.CreateConnection(_databasePath)){
                db.Open();
                using(var cmd=db.CreateCommand()){
                    cmd.CommandText="SELECT username FROM users WHERE is_active=1 ORDER BY role DESC,username COLLATE NOCASE";
                    using(var rows=cmd.ExecuteReader())while(rows.Read())accounts.Add(rows.GetString(0));
                }
            }
            return accounts;
        }

        internal bool HasAnyUsers()
        {
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT EXISTS(SELECT 1 FROM users LIMIT 1)";
                    return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
                }
            }
        }

        internal UserAccount CreateInitialAdmin(string username, string displayName, string password)
        {
            ValidateUser(username, displayName, password);
            var cleanUsername = username.Trim();
            var cleanDisplayName = displayName.Trim();
            var passwordHash = PasswordHasher.Hash(password);

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "SELECT COUNT(*) FROM users";
                        if (Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 0)
                            throw new InvalidOperationException("Initial administrator setup has already been completed.");
                    }

                    var account = InsertUser(connection, transaction, cleanUsername, cleanDisplayName, UserRole.Admin, passwordHash, null);
                    AuditWriter.Write(connection, transaction, null, "initial_admin_created", "user", account.Id.ToString(CultureInfo.InvariantCulture), "{}");
                    transaction.Commit();
                    return account;
                }
            }
        }

        internal UserAccount CreateCashier(string adminSessionToken, string username, string displayName, string password, string pin)
        {
            var actor = _authentication.ValidateSession(adminSessionToken);
            if (actor == null)
                throw new UnauthorizedAccessException("A valid administrator session is required.");
            PermissionPolicy.Require(actor.Role, Permission.ManageUsers);

            ValidateUser(username, displayName, password, true);
            if(!String.IsNullOrEmpty(pin)) ValidatePin(pin);
            var passwordHash = PasswordHasher.Hash(password);
            var pinHash = String.IsNullOrEmpty(pin) ? null : PasswordHasher.Hash(pin);

            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    var account = InsertUser(connection, transaction, username.Trim(), displayName.Trim(), UserRole.Cashier, passwordHash, pinHash);
                    AuditWriter.Write(connection, transaction, actor.UserId, "cashier_created", "user", account.Id.ToString(CultureInfo.InvariantCulture), "{}");
                    transaction.Commit();
                    return account;
                }
            }
        }

        private static UserAccount InsertUser(SQLiteConnection connection, SQLiteTransaction transaction, string username, string displayName, UserRole role, string passwordHash, string pinHash)
        {
            using (var exists = connection.CreateCommand())
            {
                exists.Transaction = transaction;
                exists.CommandText = "SELECT EXISTS(SELECT 1 FROM users WHERE username = @username)";
                exists.Parameters.AddWithValue("@username", username);
                if (Convert.ToInt32(exists.ExecuteScalar(), CultureInfo.InvariantCulture) == 1)
                    throw new InvalidOperationException("That username is already in use.");
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO users(username, display_name, role, password_hash, pin_hash, is_active, created_utc, updated_utc)
VALUES (@username, @displayName, @role, @password, @pin, 1, @created, @updated)";
                command.Parameters.AddWithValue("@username", username);
                command.Parameters.AddWithValue("@displayName", displayName);
                command.Parameters.AddWithValue("@role", role == UserRole.Admin ? "admin" : "cashier");
                command.Parameters.AddWithValue("@password", passwordHash);
                command.Parameters.AddWithValue("@pin", (object)pinHash ?? DBNull.Value);
                var now = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture);
                command.Parameters.AddWithValue("@created", now);
                command.Parameters.AddWithValue("@updated", now);
                command.ExecuteNonQuery();
            }

            long id;
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT last_insert_rowid()";
                id = Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }

            return new UserAccount { Id = id, Username = username, DisplayName = displayName, Role = role, IsActive = true };
        }

        private static void ValidateUser(string username, string displayName, string password, bool cashier=false)
        {
            var cleanUsername = (username ?? String.Empty).Trim();
            var cleanName = (displayName ?? String.Empty).Trim();
            if (cleanUsername.Length < 3 || cleanUsername.Length > 48)
                throw new ArgumentException("Username must contain 3 to 48 characters.", "username");
            foreach (var character in cleanUsername)
            {
                var asciiLetter = (character >= 'A' && character <= 'Z') || (character >= 'a' && character <= 'z');
                var asciiDigit = character >= '0' && character <= '9';
                if (!(asciiLetter || asciiDigit || character == '.' || character == '_' || character == '-'))
                    throw new ArgumentException("Username may contain letters, numbers, dot, underscore, and hyphen only.", "username");
            }
            if (cleanName.Length < 1 || cleanName.Length > 100)
                throw new ArgumentException("Display name must contain 1 to 100 characters.", "displayName");
            if (String.IsNullOrWhiteSpace(password) || (!cashier && password.Length < 10) || password.Length > 256)
                throw new ArgumentException(cashier ? "Enter a cashier password." : "Password must contain 10 to 256 characters.", "password");
        }

        private static void ValidatePin(string pin)
        {
            if (String.IsNullOrEmpty(pin) || pin.Length < 4 || pin.Length > 8)
                throw new ArgumentException("PIN must contain 4 to 8 digits.", "pin");
            foreach (var character in pin)
                if (character < '0' || character > '9')
                    throw new ArgumentException("PIN must contain digits only.", "pin");
        }
    }
}
