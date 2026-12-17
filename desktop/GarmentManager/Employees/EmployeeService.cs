using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SQLite;
using System.Globalization;
using GarmentManager.Data;
using GarmentManager.Security;
using GarmentManager.Sync;

namespace GarmentManager.Employees
{
    internal sealed class EmployeeService
    {
        private readonly string _databasePath;
        private readonly AuthenticationService _authentication;

        internal EmployeeService(string databasePath)
        {
            if (String.IsNullOrWhiteSpace(databasePath)) throw new ArgumentException("A database path is required.", "databasePath");
            _databasePath = databasePath;
            _authentication = new AuthenticationService(databasePath);
        }

        internal EmployeeProfile Create(string token, string code, string name, string phone, string jobTitle, decimal monthlySalary)
        {
            var actor = RequireAdmin(token);
            ValidateProfile(code, name, phone, jobTitle);
            var salary = ToMinor(monthlySalary, true);
            var now = UtcNow();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = @"INSERT INTO employees(employee_code, full_name, phone, job_title, monthly_salary_minor, created_utc, updated_utc)
VALUES (@code, @name, @phone, @title, @salary, @now, @now)";
                    command.Parameters.AddWithValue("@code", code.Trim());
                    command.Parameters.AddWithValue("@name", name.Trim());
                    command.Parameters.AddWithValue("@phone", (phone ?? String.Empty).Trim());
                    command.Parameters.AddWithValue("@title", (jobTitle ?? String.Empty).Trim());
                    command.Parameters.AddWithValue("@salary", salary);
                    command.Parameters.AddWithValue("@now", now);
                    command.ExecuteNonQuery();
                    var id = connection.LastInsertRowId;
                    var profile = new EmployeeProfile { Id = id, EmployeeCode = code.Trim(), FullName = name.Trim(), Phone = (phone ?? String.Empty).Trim(), JobTitle = (jobTitle ?? String.Empty).Trim(), MonthlySalary = monthlySalary, IsActive = true };
                    AddProfileEvent(connection, transaction, profile, now);
                    AuditWriter.Write(connection, transaction, actor.UserId, "employee_created", "employee", id.ToString(CultureInfo.InvariantCulture), "{}");
                    transaction.Commit();
                    return profile;
                }
            }
        }

        internal IList<EmployeeProfile> GetEmployees(string token, bool includeInactive)
        {
            RequireAdmin(token);
            var result = new List<EmployeeProfile>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT id, employee_code, full_name, phone, job_title, monthly_salary_minor, is_active
FROM employees WHERE @include = 1 OR is_active = 1 ORDER BY is_active DESC, full_name COLLATE NOCASE LIMIT 500";
                    command.Parameters.AddWithValue("@include", includeInactive ? 1 : 0);
                    using (var reader = command.ExecuteReader()) while (reader.Read()) result.Add(ReadEmployee(reader));
                }
            }
            return result;
        }

        internal void SetActive(string token, long employeeId, bool isActive)
        {
            var actor = RequireAdmin(token);
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                using (var command = connection.CreateCommand())
                {
                    command.Transaction = transaction;
                    command.CommandText = "UPDATE employees SET is_active = @active, updated_utc = @now WHERE id = @id";
                    command.Parameters.AddWithValue("@active", isActive ? 1 : 0);
                    command.Parameters.AddWithValue("@now", UtcNow());
                    command.Parameters.AddWithValue("@id", employeeId);
                    if (command.ExecuteNonQuery() != 1) throw new InvalidOperationException("Employee was not found.");
                }
                AddProfileEvent(connection, transaction, ReadEmployeeById(connection, employeeId, transaction), UtcNow());
                AuditWriter.Write(connection, transaction, actor.UserId, isActive ? "employee_activated" : "employee_deactivated", "employee", employeeId.ToString(CultureInfo.InvariantCulture), "{}");
                transaction.Commit();
                }
            }
        }

        internal void RecordAttendance(string token, long employeeId, DateTime workDate, string status, string note)
        {
            var actor = RequireAdmin(token);
            var day = workDate.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (workDate.Date > DateTime.Today) throw new ArgumentOutOfRangeException("workDate", "Attendance cannot be recorded for a future date.");
            if (status != "Present" && status != "Absent" && status != "HalfDay" && status != "Leave") throw new ArgumentException("Choose Present, Absent, HalfDay or Leave.", "status");
            if (note != null && note.Length > 300) throw new ArgumentException("Attendance note cannot exceed 300 characters.", "note");
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    EnsureEmployee(connection, transaction, employeeId);
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = @"INSERT OR IGNORE INTO attendance(employee_id, work_date, status, note, recorded_by, recorded_utc)
VALUES (@employee, @date, @status, @note, @actor, @now)";
                        command.Parameters.AddWithValue("@employee", employeeId);
                        command.Parameters.AddWithValue("@date", day);
                        command.Parameters.AddWithValue("@status", status);
                        command.Parameters.AddWithValue("@note", (note ?? String.Empty).Trim());
                        command.Parameters.AddWithValue("@actor", actor.UserId);
                        command.Parameters.AddWithValue("@now", UtcNow());
                        var inserted = command.ExecuteNonQuery();
                        if (inserted == 0)
                        {
                            command.CommandText = "UPDATE attendance SET status = @status, note = @note, recorded_by = @actor, recorded_utc = @now WHERE employee_id = @employee AND work_date = @date";
                            command.ExecuteNonQuery();
                        }
                    }
                    var employee = ReadEmployeeById(connection, employeeId, transaction);
                    var attendanceEventId = Guid.NewGuid().ToString("N");
                    var attendanceUtc = UtcNow();
                    OutboxService.AddPayloadEvent(connection, transaction, attendanceEventId, "attendance", employeeId.ToString(CultureInfo.InvariantCulture),
                        new Dictionary<string, object>
                        {
                            { "eventId", attendanceEventId }, { "schemaVersion", 1 }, { "employeeId", employeeId },
                            { "employeeCode", employee.EmployeeCode }, { "employeeName", employee.FullName }, { "workDate", day },
                            { "status", status }, { "note", (note ?? String.Empty).Trim() }, { "occurredUtc", attendanceUtc }
                        }, attendanceUtc);
                    AuditWriter.Write(connection, transaction, actor.UserId, "attendance_recorded", "employee", employeeId.ToString(CultureInfo.InvariantCulture), "{\"date\":\"" + day + "\",\"status\":\"" + status + "\"}");
                    transaction.Commit();
                }
            }
        }

        internal IList<AttendanceRecord> GetAttendance(string token, DateTime from, DateTime to)
        {
            RequireAdmin(token);
            if (from.Date > to.Date || (to.Date - from.Date).TotalDays > 366) throw new ArgumentOutOfRangeException("from", "Choose a range up to one year.");
            var records = new List<AttendanceRecord>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = @"SELECT a.employee_id, e.full_name, a.work_date, a.status, a.note
FROM attendance a JOIN employees e ON e.id = a.employee_id WHERE a.work_date >= @from AND a.work_date <= @to ORDER BY a.work_date DESC, e.full_name COLLATE NOCASE LIMIT 1000";
                    command.Parameters.AddWithValue("@from", from.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    command.Parameters.AddWithValue("@to", to.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                    using (var reader = command.ExecuteReader()) while (reader.Read()) records.Add(new AttendanceRecord { EmployeeId = reader.GetInt64(0), EmployeeName = reader.GetString(1), WorkDate = reader.GetString(2), Status = reader.GetString(3), Note = reader.GetString(4) });
                }
            }
            return records;
        }

        internal EmployeeBalances GetBalances(string token, long employeeId, DateTime month)
        {
            RequireAdmin(token);
            var monthKey = month.ToString("yyyy-MM", CultureInfo.InvariantCulture);
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                var employee = ReadEmployeeById(connection, employeeId);
                long periodId;
                long due;
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT id, salary_due_minor FROM payroll_periods WHERE employee_id = @employee AND period_month = @month";
                    command.Parameters.AddWithValue("@employee", employeeId);
                    command.Parameters.AddWithValue("@month", monthKey);
                    using (var reader = command.ExecuteReader())
                    {
                        if (reader.Read()) { periodId = reader.GetInt64(0); due = reader.GetInt64(1); }
                        else { periodId = 0; due = ToMinor(employee.MonthlySalary, true); }
                    }
                }
                var paid = periodId == 0 ? 0 : Sum(connection, "SELECT COALESCE(SUM(amount_minor),0) FROM employee_transactions WHERE payroll_period_id = @period AND transaction_type = 'SalaryPayment'", "@period", periodId);
                var advance = SumEmployeeTransactions(connection, employeeId, "Advance", "AdvanceRepayment");
                var loan = SumEmployeeTransactions(connection, employeeId, "LoanDisbursement", "LoanRepayment");
                return new EmployeeBalances { SalaryDue = FromMinor(due), SalaryPaid = FromMinor(paid), SalaryPending = FromMinor(Math.Max(0, due - paid)), AdvanceOutstanding = FromMinor(advance), LoanOutstanding = FromMinor(loan) };
            }
        }

        internal long RecordSalaryPayment(string token, long employeeId, string requestId, decimal amount, string note, DateTime occurredLocal)
        {
            var actor = RequireAdmin(token);
            var eventId = NormalizeRequest(requestId);
            var minor = ToMinor(amount, false);
            ValidateNote(note);
            var eventTime = occurredLocal.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(occurredLocal, DateTimeKind.Local) : occurredLocal;
            var month = eventTime.ToLocalTime().ToString("yyyy-MM", CultureInfo.InvariantCulture);
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    var existing = FindMatchingTransaction(connection, transaction, eventId, employeeId, "SalaryPayment", minor);
                    if (existing.HasValue) { transaction.Commit(); return existing.Value; }
                    var employee = ReadEmployeeById(connection, employeeId, transaction);
                    if (!employee.IsActive) throw new InvalidOperationException("Cannot pay salary to an inactive employee.");
                    long periodId;
                    long due;
                    using (var command = connection.CreateCommand())
                    {
                        command.Transaction = transaction;
                        command.CommandText = "INSERT OR IGNORE INTO payroll_periods(employee_id, period_month, salary_due_minor, created_utc) VALUES (@employee, @month, @due, @now)";
                        command.Parameters.AddWithValue("@employee", employeeId);
                        command.Parameters.AddWithValue("@month", month);
                        command.Parameters.AddWithValue("@due", ToMinor(employee.MonthlySalary, true));
                        command.Parameters.AddWithValue("@now", UtcNow());
                        command.ExecuteNonQuery();
                        command.CommandText = "SELECT id, salary_due_minor FROM payroll_periods WHERE employee_id = @employee AND period_month = @month";
                        using (var reader = command.ExecuteReader()) { reader.Read(); periodId = reader.GetInt64(0); due = reader.GetInt64(1); }
                    }
                    var paid = Sum(connection, transaction, "SELECT COALESCE(SUM(amount_minor),0) FROM employee_transactions WHERE payroll_period_id = @period AND transaction_type = 'SalaryPayment'", "@period", periodId, null, null, null, null);
                    if (minor > due - paid) throw new InvalidOperationException("Salary payment exceeds the remaining monthly salary balance of " + FromMinor(Math.Max(0, due - paid)).ToString("0.00", CultureInfo.CurrentCulture) + ".");
                    var id = InsertTransaction(connection, transaction, eventId, employeeId, periodId, "SalaryPayment", minor, note, actor.UserId, eventTime);
                    AddSalaryExpense(connection, transaction, eventId, minor, note, actor.UserId, eventTime);
                    AuditWriter.Write(connection, transaction, actor.UserId, "salary_paid", "employee", employeeId.ToString(CultureInfo.InvariantCulture), "{\"period\":\"" + month + "\"}");
                    transaction.Commit();
                    return id;
                }
            }
        }

        internal long RecordAdvance(string token, long employeeId, string requestId, decimal amount, string note, DateTime occurredLocal)
        { return RecordBalanceTransaction(token, employeeId, requestId, amount, note, occurredLocal, "Advance", "Advance", "AdvanceRepayment"); }

        internal long RepayAdvance(string token, long employeeId, string requestId, decimal amount, string note, DateTime occurredLocal)
        { return RecordBalanceTransaction(token, employeeId, requestId, amount, note, occurredLocal, "AdvanceRepayment", "Advance", "AdvanceRepayment"); }

        internal long DisburseLoan(string token, long employeeId, string requestId, decimal amount, string note, DateTime occurredLocal)
        { return RecordBalanceTransaction(token, employeeId, requestId, amount, note, occurredLocal, "LoanDisbursement", "LoanDisbursement", "LoanRepayment"); }

        internal long RepayLoan(string token, long employeeId, string requestId, decimal amount, string note, DateTime occurredLocal)
        { return RecordBalanceTransaction(token, employeeId, requestId, amount, note, occurredLocal, "LoanRepayment", "LoanDisbursement", "LoanRepayment"); }

        internal IList<EmployeeLedgerEntry> GetLedger(string token, long employeeId, int limit)
        {
            RequireAdmin(token);
            if (limit < 1 || limit > 500) throw new ArgumentOutOfRangeException("limit");
            var result = new List<EmployeeLedgerEntry>();
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var command = connection.CreateCommand())
                {
                    command.CommandText = "SELECT occurred_utc, transaction_type, amount_minor, note FROM employee_transactions WHERE employee_id = @employee ORDER BY occurred_utc DESC, id DESC LIMIT @limit";
                    command.Parameters.AddWithValue("@employee", employeeId);
                    command.Parameters.AddWithValue("@limit", limit);
                    using (var reader = command.ExecuteReader()) while (reader.Read()) result.Add(new EmployeeLedgerEntry { Date = reader.GetString(0), Type = reader.GetString(1), Amount = FromMinor(reader.GetInt64(2)), Note = reader.GetString(3) });
                }
            }
            return result;
        }

        private long RecordBalanceTransaction(string token, long employeeId, string requestId, decimal amount, string note, DateTime occurredLocal, string type, string positiveType, string repaymentType)
        {
            var actor = RequireAdmin(token);
            var eventId = NormalizeRequest(requestId);
            var minor = ToMinor(amount, false);
            ValidateNote(note);
            var eventTime = occurredLocal.Kind == DateTimeKind.Unspecified ? DateTime.SpecifyKind(occurredLocal, DateTimeKind.Local) : occurredLocal;
            using (var connection = DatabaseInitializer.CreateConnection(_databasePath))
            {
                connection.Open();
                using (var transaction = connection.BeginTransaction(IsolationLevel.Serializable))
                {
                    var existing = FindMatchingTransaction(connection, transaction, eventId, employeeId, type, minor);
                    if (existing.HasValue) { transaction.Commit(); return existing.Value; }
                    var employee = ReadEmployeeById(connection, employeeId, transaction);
                    if (!employee.IsActive) throw new InvalidOperationException("Cannot record a financial transaction for an inactive employee.");
                    if (type == repaymentType)
                    {
                        var balance = Sum(connection, transaction, "SELECT COALESCE(SUM(CASE WHEN transaction_type = @positive THEN amount_minor ELSE -amount_minor END),0) FROM employee_transactions WHERE employee_id = @employee AND transaction_type IN (@positive, @repayment)", "@employee", employeeId, "@positive", positiveType, "@repayment", repaymentType);
                        if (minor > balance) throw new InvalidOperationException("Repayment exceeds the outstanding balance of " + FromMinor(Math.Max(0, balance)).ToString("0.00", CultureInfo.CurrentCulture) + ".");
                    }
                    var id = InsertTransaction(connection, transaction, eventId, employeeId, null, type, minor, note, actor.UserId, eventTime);
                    AuditWriter.Write(connection, transaction, actor.UserId, "employee_" + type.ToLowerInvariant(), "employee", employeeId.ToString(CultureInfo.InvariantCulture), "{}");
                    transaction.Commit();
                    return id;
                }
            }
        }

        private static long InsertTransaction(SQLiteConnection connection, SQLiteTransaction transaction, string eventId, long employeeId, long? payrollPeriodId, string type, long amount, string note, long actorUserId, DateTime occurredLocal)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO employee_transactions(event_id, employee_id, payroll_period_id, transaction_type, amount_minor, note, actor_user_id, occurred_utc, created_utc)
VALUES (@event, @employee, @period, @type, @amount, @note, @actor, @occurred, @created)";
                command.Parameters.AddWithValue("@event", eventId);
                command.Parameters.AddWithValue("@employee", employeeId);
                command.Parameters.AddWithValue("@period", (object)payrollPeriodId ?? DBNull.Value);
                command.Parameters.AddWithValue("@type", type);
                command.Parameters.AddWithValue("@amount", amount);
                command.Parameters.AddWithValue("@note", (note ?? String.Empty).Trim());
                command.Parameters.AddWithValue("@actor", actorUserId);
                command.Parameters.AddWithValue("@occurred", occurredLocal.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@created", UtcNow());
                command.ExecuteNonQuery();
            }
            var transactionId = connection.LastInsertRowId;
            var employee = ReadEmployeeById(connection, employeeId, transaction);
            var occurredUtc = occurredLocal.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
            OutboxService.AddPayloadEvent(connection, transaction, eventId, "employee_transaction", employeeId.ToString(CultureInfo.InvariantCulture),
                new Dictionary<string, object>
                {
                    { "eventId", eventId }, { "schemaVersion", 1 }, { "employeeId", employeeId }, { "employeeCode", employee.EmployeeCode },
                    { "employeeName", employee.FullName }, { "transactionType", type }, { "amountMinor", amount },
                    { "note", (note ?? String.Empty).Trim() }, { "payrollPeriodId", (object)payrollPeriodId ?? null }, { "occurredUtc", occurredUtc }
                }, occurredUtc);
            return transactionId;
        }

        private static void AddSalaryExpense(SQLiteConnection connection, SQLiteTransaction transaction, string eventId, long amount, string note, long actorUserId, DateTime occurredLocal)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = @"INSERT INTO business_expenses(event_id, category, amount_minor, description, actor_user_id, occurred_utc, created_utc)
VALUES (@event, 'Salaries', @amount, @note, @actor, @occurred, @created)";
                command.Parameters.AddWithValue("@event", "salary:" + eventId);
                command.Parameters.AddWithValue("@amount", amount);
                command.Parameters.AddWithValue("@note", (note ?? String.Empty).Trim());
                command.Parameters.AddWithValue("@actor", actorUserId);
                command.Parameters.AddWithValue("@occurred", occurredLocal.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture));
                command.Parameters.AddWithValue("@created", UtcNow());
                command.ExecuteNonQuery();
            }
            var expenseEventId = Guid.NewGuid().ToString("N");
            var occurredUtc = occurredLocal.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture);
            OutboxService.AddPayloadEvent(connection, transaction, expenseEventId, "expense", "salary:" + eventId,
                new Dictionary<string, object>
                {
                    { "eventId", expenseEventId }, { "schemaVersion", 1 }, { "category", "Salaries" },
                    { "amountMinor", amount }, { "description", (note ?? String.Empty).Trim() }, { "occurredUtc", occurredUtc }
                }, occurredUtc);
        }

        private static void AddProfileEvent(SQLiteConnection connection, SQLiteTransaction transaction, EmployeeProfile employee, string occurredUtc)
        {
            var eventId = Guid.NewGuid().ToString("N");
            OutboxService.AddPayloadEvent(connection, transaction, eventId, "employee_profile", employee.Id.ToString(CultureInfo.InvariantCulture),
                new Dictionary<string, object>
                {
                    { "eventId", eventId }, { "schemaVersion", 1 }, { "employeeId", employee.Id }, { "employeeCode", employee.EmployeeCode },
                    { "employeeName", employee.FullName }, { "phone", employee.Phone }, { "jobTitle", employee.JobTitle },
                    { "monthlySalaryMinor", ToMinor(employee.MonthlySalary, true) }, { "isActive", employee.IsActive }, { "occurredUtc", occurredUtc }
                }, occurredUtc);
        }

        private static long? FindMatchingTransaction(SQLiteConnection connection, SQLiteTransaction transaction, string eventId, long employeeId, string type, long amount)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT id, employee_id, transaction_type, amount_minor FROM employee_transactions WHERE event_id = @event";
                command.Parameters.AddWithValue("@event", eventId);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) return null;
                    if (reader.GetInt64(1) != employeeId || reader.GetString(2) != type || reader.GetInt64(3) != amount)
                        throw new InvalidOperationException("This request ID was already used for a different employee transaction.");
                    return reader.GetInt64(0);
                }
            }
        }

        private static EmployeeProfile ReadEmployee(SQLiteDataReader reader)
        {
            return new EmployeeProfile { Id = reader.GetInt64(0), EmployeeCode = reader.GetString(1), FullName = reader.GetString(2), Phone = reader.GetString(3), JobTitle = reader.GetString(4), MonthlySalary = FromMinor(reader.GetInt64(5)), IsActive = reader.GetInt32(6) == 1 };
        }

        private static EmployeeProfile ReadEmployeeById(SQLiteConnection connection, long employeeId, SQLiteTransaction transaction = null)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "SELECT id, employee_code, full_name, phone, job_title, monthly_salary_minor, is_active FROM employees WHERE id = @id";
                command.Parameters.AddWithValue("@id", employeeId);
                using (var reader = command.ExecuteReader())
                {
                    if (!reader.Read()) throw new InvalidOperationException("Employee was not found.");
                    return ReadEmployee(reader);
                }
            }
        }

        private static void EnsureEmployee(SQLiteConnection connection, SQLiteTransaction transaction, long id)
        { using (var command = connection.CreateCommand()) { command.Transaction = transaction; command.CommandText = "SELECT COUNT(*) FROM employees WHERE id = @id"; command.Parameters.AddWithValue("@id", id); if (Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture) != 1) throw new InvalidOperationException("Employee was not found."); } }

        private static long SumEmployeeTransactions(SQLiteConnection connection, long id, string positive, string negative)
        { return Sum(connection, null, "SELECT COALESCE(SUM(CASE WHEN transaction_type = @positive THEN amount_minor ELSE -amount_minor END),0) FROM employee_transactions WHERE employee_id = @employee AND transaction_type IN (@positive, @negative)", "@employee", id, "@positive", positive, "@negative", negative); }

        private static long Sum(SQLiteConnection connection, string sql, string parameter, object value)
        { return Sum(connection, null, sql, parameter, value, null, null, null, null); }

        private static long Sum(SQLiteConnection connection, SQLiteTransaction transaction, string sql, string p1, object v1, string p2, object v2, string p3, object v3)
        {
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = sql;
                if (p1 != null) command.Parameters.AddWithValue(p1, v1);
                if (p2 != null) command.Parameters.AddWithValue(p2, v2);
                if (p3 != null) command.Parameters.AddWithValue(p3, v3);
                return Convert.ToInt64(command.ExecuteScalar(), CultureInfo.InvariantCulture);
            }
        }

        private static void ValidateProfile(string code, string name, string phone, string title)
        {
            if (String.IsNullOrWhiteSpace(code) || code.Trim().Length > 32) throw new ArgumentException("Employee code must contain 1 to 32 characters.", "code");
            if (String.IsNullOrWhiteSpace(name) || name.Trim().Length > 120) throw new ArgumentException("Employee name must contain 1 to 120 characters.", "name");
            if (phone != null && phone.Length > 40) throw new ArgumentException("Phone cannot exceed 40 characters.", "phone");
            if (title != null && title.Length > 80) throw new ArgumentException("Job title cannot exceed 80 characters.", "jobTitle");
        }

        private static void ValidateNote(string note) { if (note != null && note.Length > 300) throw new ArgumentException("Transaction note cannot exceed 300 characters.", "note"); }
        private static string NormalizeRequest(string value) { Guid id; if (!Guid.TryParse(value, out id)) throw new ArgumentException("A valid idempotency request ID is required.", "requestId"); return id.ToString("N"); }
        private static long ToMinor(decimal amount, bool allowZero) { if (amount < 0 || amount > 999999999.99m || (!allowZero && amount <= 0)) throw new ArgumentOutOfRangeException("amount"); return checked((long)Decimal.Round(amount * 100m, 0, MidpointRounding.AwayFromZero)); }
        private static decimal FromMinor(long amount) { return amount / 100m; }
        private static string UtcNow() { return DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture); }

        private AuthSession RequireAdmin(string token)
        {
            var actor = _authentication.ValidateSession(token);
            if (actor == null) throw new UnauthorizedAccessException("A valid signed-in account is required.");
            PermissionPolicy.Require(actor.Role, Permission.ManageInventory);
            return actor;
        }
    }
}
