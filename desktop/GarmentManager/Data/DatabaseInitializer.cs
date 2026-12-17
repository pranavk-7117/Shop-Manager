using System;
using System.IO;
using System.Data.SQLite;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace GarmentManager.Data
{
    internal static class DatabaseInitializer
    {
        internal static string DefaultDatabasePath
        {
            get
            {
#if DEBUG || GARMENT_MANAGER_TEST
                var testDataDirectory = Environment.GetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR");
                if (!String.IsNullOrWhiteSpace(testDataDirectory))
                    return Path.Combine(Path.GetFullPath(testDataDirectory), "garment-manager.sqlite");
#if DEBUG
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug-data", "garment-manager.sqlite");
#else
                throw new InvalidOperationException("The database smoke test requires GARMENT_MANAGER_TEST_DATA_DIR so it cannot access shop data.");
#endif
#else
                var commonData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                return Path.Combine(commonData, "GarmentManager", "garment-manager.sqlite");
#endif
            }
        }

        internal static void Initialize()
        {
            InitializeAt(DefaultDatabasePath);
        }

        internal static SQLiteConnection CreateConnection(string filePath)
        {
            var builder = new SQLiteConnectionStringBuilder { DataSource = Path.GetFullPath(filePath), ForeignKeys = true, Pooling = true };
            return new SQLiteConnection(builder.ConnectionString);
        }

        internal static void InitializeAt(string filePath)
        {
            if (String.IsNullOrWhiteSpace(filePath))
                throw new ArgumentException("A database file path is required.", "filePath");

            var fullPath = Path.GetFullPath(filePath);
            var directory = Path.GetDirectoryName(fullPath);
            Directory.CreateDirectory(directory);
            using (var connection = CreateConnection(fullPath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000; PRAGMA journal_mode = WAL;";
                    command.ExecuteNonQuery();
                }

                ApplyMigrations(connection);
            }
        }

        private static void ApplyMigrations(SQLiteConnection connection)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = @"CREATE TABLE IF NOT EXISTS schema_migrations (
    version INTEGER PRIMARY KEY,
    name TEXT NOT NULL,
    checksum TEXT NOT NULL,
    applied_utc TEXT NOT NULL
);";
                command.ExecuteNonQuery();
            }

            var migrations = new[]
            {
                new Migration(1, "authentication_and_audit", @"
CREATE TABLE app_settings (
    setting_key TEXT PRIMARY KEY,
    setting_value TEXT NOT NULL
);
CREATE TABLE users (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    username TEXT NOT NULL COLLATE NOCASE UNIQUE,
    display_name TEXT NOT NULL,
    role TEXT NOT NULL CHECK (role IN ('admin', 'cashier')),
    password_hash TEXT NOT NULL,
    pin_hash TEXT NULL,
    is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0, 1)),
    created_utc TEXT NOT NULL,
    updated_utc TEXT NOT NULL,
    last_login_utc TEXT NULL
);
CREATE TABLE auth_sessions (
    token_hash BLOB PRIMARY KEY,
    user_id INTEGER NOT NULL REFERENCES users(id) ON DELETE CASCADE,
    issued_utc TEXT NOT NULL,
    expires_utc TEXT NOT NULL,
    revoked_utc TEXT NULL,
    last_seen_utc TEXT NOT NULL
);
CREATE INDEX ix_auth_sessions_user ON auth_sessions(user_id, expires_utc);
CREATE TABLE audit_events (
    event_id TEXT PRIMARY KEY,
    actor_user_id INTEGER NULL REFERENCES users(id) ON DELETE SET NULL,
    action TEXT NOT NULL,
    entity TEXT NOT NULL,
    entity_id TEXT NULL,
    occurred_utc TEXT NOT NULL,
    details TEXT NOT NULL DEFAULT '{}'
);
CREATE INDEX ix_audit_events_occurred ON audit_events(occurred_utc);
CREATE TABLE login_throttles (
    username_key TEXT PRIMARY KEY COLLATE NOCASE,
    failure_count INTEGER NOT NULL CHECK (failure_count >= 0),
    window_started_utc TEXT NOT NULL,
    locked_until_utc TEXT NULL
);
") ,
                new Migration(2, "products_variants_and_stock_ledger", @"
CREATE TABLE products (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    description TEXT NOT NULL DEFAULT '',
    category TEXT NOT NULL,
    low_stock_threshold INTEGER NOT NULL DEFAULT 2 CHECK (low_stock_threshold >= 0),
    is_archived INTEGER NOT NULL DEFAULT 0 CHECK (is_archived IN (0, 1)),
    created_utc TEXT NOT NULL,
    updated_utc TEXT NOT NULL
);
CREATE INDEX ix_products_name ON products(name COLLATE NOCASE);
CREATE INDEX ix_products_category ON products(category COLLATE NOCASE);
CREATE TABLE product_variants (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    product_id INTEGER NOT NULL REFERENCES products(id),
    size TEXT NOT NULL,
    colour TEXT NOT NULL,
    barcode TEXT NOT NULL COLLATE NOCASE UNIQUE,
    cost_price_minor INTEGER NULL CHECK (cost_price_minor IS NULL OR cost_price_minor >= 0),
    selling_price_minor INTEGER NOT NULL CHECK (selling_price_minor > 0),
    on_hand INTEGER NOT NULL DEFAULT 0 CHECK (on_hand >= 0),
    created_utc TEXT NOT NULL,
    updated_utc TEXT NOT NULL,
    UNIQUE(product_id, size COLLATE NOCASE, colour COLLATE NOCASE)
);
CREATE INDEX ix_product_variants_product ON product_variants(product_id);
CREATE INDEX ix_product_variants_barcode ON product_variants(barcode);
CREATE TABLE stock_movements (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    event_id TEXT NOT NULL UNIQUE,
    variant_id INTEGER NOT NULL REFERENCES product_variants(id),
    movement_type TEXT NOT NULL CHECK (movement_type IN ('opening', 'receipt', 'adjustment', 'sale', 'return')),
    quantity_delta INTEGER NOT NULL CHECK (quantity_delta <> 0),
    unit_cost_minor INTEGER NULL CHECK (unit_cost_minor IS NULL OR unit_cost_minor >= 0),
    reason TEXT NOT NULL,
    actor_user_id INTEGER NULL REFERENCES users(id) ON DELETE SET NULL,
    created_utc TEXT NOT NULL
);
CREATE INDEX ix_stock_movements_variant_date ON stock_movements(variant_id, created_utc);
CREATE TABLE product_templates (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    description TEXT NOT NULL DEFAULT '',
    category TEXT NOT NULL,
    created_by INTEGER NULL REFERENCES users(id) ON DELETE SET NULL,
    created_utc TEXT NOT NULL
);
CREATE INDEX ix_product_templates_name ON product_templates(name COLLATE NOCASE);
"),
                new Migration(3, "sales_and_bill_sequences", @"
CREATE TABLE bill_sequences (
    business_date TEXT PRIMARY KEY,
    next_number INTEGER NOT NULL CHECK (next_number > 0)
);
CREATE TABLE sales (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    bill_number TEXT NOT NULL UNIQUE,
    request_id TEXT NOT NULL UNIQUE,
    cashier_user_id INTEGER NOT NULL REFERENCES users(id),
    payment_method TEXT NOT NULL CHECK (payment_method IN ('Cash', 'UPI')),
    total_minor INTEGER NOT NULL CHECK (total_minor > 0),
    created_utc TEXT NOT NULL
);
CREATE INDEX ix_sales_created ON sales(created_utc DESC, id DESC);
CREATE INDEX ix_sales_cashier ON sales(cashier_user_id, created_utc DESC);
CREATE TABLE sale_lines (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    sale_id INTEGER NOT NULL REFERENCES sales(id) ON DELETE CASCADE,
    variant_id INTEGER NOT NULL REFERENCES product_variants(id),
    barcode_snapshot TEXT NOT NULL,
    product_name_snapshot TEXT NOT NULL,
    size_snapshot TEXT NOT NULL,
    colour_snapshot TEXT NOT NULL,
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    unit_selling_minor INTEGER NOT NULL CHECK (unit_selling_minor > 0),
    unit_cost_minor INTEGER NULL CHECK (unit_cost_minor IS NULL OR unit_cost_minor >= 0),
    line_total_minor INTEGER NOT NULL CHECK (line_total_minor > 0)
);
CREATE INDEX ix_sale_lines_sale ON sale_lines(sale_id, id);
") ,
                new Migration(4, "durable_sync_outbox", @"
CREATE TABLE sync_outbox (
    event_id TEXT PRIMARY KEY,
    entity_type TEXT NOT NULL,
    entity_id TEXT NOT NULL,
    payload_json TEXT NOT NULL,
    created_utc TEXT NOT NULL,
    attempts INTEGER NOT NULL DEFAULT 0 CHECK (attempts >= 0),
    last_attempt_utc TEXT NULL,
    last_error TEXT NULL,
    synced_utc TEXT NULL
);
CREATE INDEX ix_sync_outbox_pending ON sync_outbox(synced_utc, created_utc);
") ,
                new Migration(5, "returns_and_exchanges", @"
CREATE TABLE return_sequences (
    business_date TEXT PRIMARY KEY,
    next_number INTEGER NOT NULL CHECK (next_number > 0)
);
CREATE TABLE returns (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    return_number TEXT NOT NULL UNIQUE,
    request_id TEXT NOT NULL UNIQUE,
    original_sale_id INTEGER NOT NULL REFERENCES sales(id),
    cashier_user_id INTEGER NOT NULL REFERENCES users(id),
    return_type TEXT NOT NULL CHECK (return_type IN ('Return', 'Exchange')),
    settlement_method TEXT NOT NULL CHECK (settlement_method IN ('Cash', 'UPI')),
    refund_minor INTEGER NOT NULL DEFAULT 0 CHECK (refund_minor >= 0),
    collected_minor INTEGER NOT NULL DEFAULT 0 CHECK (collected_minor >= 0),
    reason TEXT NOT NULL,
    created_utc TEXT NOT NULL
);
CREATE INDEX ix_returns_created ON returns(created_utc DESC, id DESC);
CREATE INDEX ix_returns_original_sale ON returns(original_sale_id, id);
CREATE TABLE return_lines (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    return_id INTEGER NOT NULL REFERENCES returns(id) ON DELETE CASCADE,
    original_sale_line_id INTEGER NOT NULL REFERENCES sale_lines(id),
    variant_id INTEGER NOT NULL REFERENCES product_variants(id),
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    item_condition TEXT NOT NULL CHECK (item_condition IN ('Resalable', 'Damaged')),
    unit_refund_minor INTEGER NOT NULL CHECK (unit_refund_minor > 0),
    line_refund_minor INTEGER NOT NULL CHECK (line_refund_minor > 0),
    UNIQUE(return_id, original_sale_line_id)
);
CREATE INDEX ix_return_lines_original_sale_line ON return_lines(original_sale_line_id, return_id);
CREATE TABLE exchange_lines (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    return_id INTEGER NOT NULL REFERENCES returns(id) ON DELETE CASCADE,
    variant_id INTEGER NOT NULL REFERENCES product_variants(id),
    barcode_snapshot TEXT NOT NULL,
    product_name_snapshot TEXT NOT NULL,
    size_snapshot TEXT NOT NULL,
    colour_snapshot TEXT NOT NULL,
    quantity INTEGER NOT NULL CHECK (quantity > 0),
    unit_selling_minor INTEGER NOT NULL CHECK (unit_selling_minor > 0),
    unit_cost_minor INTEGER NULL CHECK (unit_cost_minor IS NULL OR unit_cost_minor >= 0),
    line_total_minor INTEGER NOT NULL CHECK (line_total_minor > 0)
);
CREATE INDEX ix_exchange_lines_return ON exchange_lines(return_id, id);
") ,
                new Migration(6, "return_reversal_records", @"
CREATE TABLE return_reversals (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    return_id INTEGER NOT NULL UNIQUE REFERENCES returns(id),
    reversed_by INTEGER NOT NULL REFERENCES users(id),
    reason TEXT NOT NULL,
    reversed_refund_minor INTEGER NOT NULL CHECK (reversed_refund_minor >= 0),
    reversed_collected_minor INTEGER NOT NULL CHECK (reversed_collected_minor >= 0),
    created_utc TEXT NOT NULL
);
CREATE INDEX ix_return_reversals_created ON return_reversals(created_utc DESC, id DESC);
") ,
                new Migration(7, "business_expenses", @"
CREATE TABLE business_expenses (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    event_id TEXT NOT NULL UNIQUE,
    category TEXT NOT NULL,
    amount_minor INTEGER NOT NULL CHECK (amount_minor > 0),
    description TEXT NOT NULL DEFAULT '',
    actor_user_id INTEGER NULL REFERENCES users(id) ON DELETE SET NULL,
    occurred_utc TEXT NOT NULL,
    created_utc TEXT NOT NULL
);
CREATE INDEX ix_business_expenses_occurred ON business_expenses(occurred_utc DESC, id DESC);
") ,
                new Migration(8, "employees_attendance_and_payroll", @"
CREATE TABLE employees (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    employee_code TEXT NOT NULL UNIQUE COLLATE NOCASE,
    full_name TEXT NOT NULL,
    phone TEXT NOT NULL DEFAULT '',
    job_title TEXT NOT NULL DEFAULT '',
    monthly_salary_minor INTEGER NOT NULL CHECK (monthly_salary_minor >= 0),
    is_active INTEGER NOT NULL DEFAULT 1 CHECK (is_active IN (0,1)),
    created_utc TEXT NOT NULL,
    updated_utc TEXT NOT NULL
);
CREATE INDEX ix_employees_active_name ON employees(is_active, full_name COLLATE NOCASE);
CREATE TABLE attendance (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    employee_id INTEGER NOT NULL REFERENCES employees(id),
    work_date TEXT NOT NULL,
    status TEXT NOT NULL CHECK (status IN ('Present', 'Absent', 'HalfDay', 'Leave')),
    note TEXT NOT NULL DEFAULT '',
    recorded_by INTEGER NOT NULL REFERENCES users(id),
    recorded_utc TEXT NOT NULL,
    UNIQUE(employee_id, work_date)
);
CREATE INDEX ix_attendance_date ON attendance(work_date, employee_id);
CREATE TABLE payroll_periods (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    employee_id INTEGER NOT NULL REFERENCES employees(id),
    period_month TEXT NOT NULL,
    salary_due_minor INTEGER NOT NULL CHECK (salary_due_minor >= 0),
    created_utc TEXT NOT NULL,
    UNIQUE(employee_id, period_month)
);
CREATE TABLE employee_transactions (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    event_id TEXT NOT NULL UNIQUE,
    employee_id INTEGER NOT NULL REFERENCES employees(id),
    payroll_period_id INTEGER NULL REFERENCES payroll_periods(id),
    transaction_type TEXT NOT NULL CHECK (transaction_type IN ('SalaryPayment', 'Advance', 'AdvanceRepayment', 'LoanDisbursement', 'LoanRepayment')),
    amount_minor INTEGER NOT NULL CHECK (amount_minor > 0),
    note TEXT NOT NULL DEFAULT '',
    actor_user_id INTEGER NOT NULL REFERENCES users(id),
    occurred_utc TEXT NOT NULL,
    created_utc TEXT NOT NULL
);
CREATE INDEX ix_employee_transactions_employee_date ON employee_transactions(employee_id, occurred_utc DESC, id DESC);
CREATE INDEX ix_employee_transactions_payroll ON employee_transactions(payroll_period_id, transaction_type);
") ,
                new Migration(9, "mobile_stock_command_receipts", @"
CREATE TABLE sync_command_receipts (
    event_id TEXT PRIMARY KEY,
    result TEXT NOT NULL CHECK (result IN ('applied','rejected')),
    reason TEXT NOT NULL DEFAULT '',
    processed_utc TEXT NOT NULL,
    variant_id INTEGER NULL REFERENCES product_variants(id)
);
CREATE INDEX ix_sync_command_receipts_processed ON sync_command_receipts(processed_utc DESC);
")
            };

            using (var transaction = connection.BeginTransaction())
            {
                var currentVersion = 0;
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations";
                    currentVersion = Convert.ToInt32(command.ExecuteScalar());
                }

                if (currentVersion > migrations[migrations.Length - 1].Version)
                    throw new InvalidOperationException("The database was created by a newer application version.");

                foreach (var migration in migrations)
                {
                    if (migration.Version <= currentVersion)
                    {
                        using (var command = connection.CreateCommand())
                        {
                            command.Transaction = transaction;
                            command.CommandText = "SELECT checksum FROM schema_migrations WHERE version = @version";
                            command.Parameters.AddWithValue("@version", migration.Version);
                            var checksum = Convert.ToString(command.ExecuteScalar(), CultureInfo.InvariantCulture);
                            if (!String.Equals(checksum, migration.Checksum, StringComparison.Ordinal))
                                throw new InvalidOperationException("A previously applied database migration has changed.");
                        }
                        continue;
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = migration.Sql;
                        command.ExecuteNonQuery();
                    }

                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "INSERT INTO schema_migrations(version, name, checksum, applied_utc) VALUES (@version, @name, @checksum, @applied)";
                        command.Parameters.AddWithValue("@version", migration.Version);
                        command.Parameters.AddWithValue("@name", migration.Name);
                        command.Parameters.AddWithValue("@checksum", migration.Checksum);
                        command.Parameters.AddWithValue("@applied", DateTime.UtcNow.ToString("o"));
                        command.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
        }

        private sealed class Migration
        {
            internal Migration(int version, string name, string sql)
            {
                Version = version;
                Name = name;
                Sql = sql;
                using (var sha = SHA256.Create())
                    Checksum = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(sql))).Replace("-", "").ToLowerInvariant();
            }

            internal int Version { get; private set; }
            internal string Name { get; private set; }
            internal string Sql { get; private set; }
            internal string Checksum { get; private set; }
        }
    }
}
