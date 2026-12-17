using System;
using System.Data.SQLite;
using System.IO;

namespace GarmentManager.Data
{
    internal sealed class DatabaseRestoreResult
    {
        internal string SafetyBackupPath { get; private set; }

        internal DatabaseRestoreResult(string safetyBackupPath)
        {
            SafetyBackupPath = safetyBackupPath;
        }
    }

    internal sealed class DatabaseBackupService
    {
        private const int BusyRetryMilliseconds = 5000;

        internal string CreateBackup(string sourcePath, string destinationPath)
        {
            var source = Path.GetFullPath(sourcePath);
            var destination = Path.GetFullPath(destinationPath);
            if (String.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Backup destination must be different from the live database.", "destinationPath");
            if (!File.Exists(source))
                throw new FileNotFoundException("The live database was not found.", source);
            if (File.Exists(destination))
                throw new IOException("A backup already exists at the selected path. Choose a new filename.");

            var directory = Path.GetDirectoryName(destination);
            if (String.IsNullOrWhiteSpace(directory))
                throw new ArgumentException("A backup folder is required.", "destinationPath");
            Directory.CreateDirectory(directory);

            try
            {
                using (var sourceConnection = DatabaseInitializer.CreateConnection(source))
                using (var destinationConnection = DatabaseInitializer.CreateConnection(destination))
                {
                    sourceConnection.Open();
                    AssertIntegrity(sourceConnection);
                    destinationConnection.Open();
                    sourceConnection.BackupDatabase(destinationConnection, "main", "main", -1, null, BusyRetryMilliseconds);
                    AssertIntegrity(destinationConnection);
                }
                return destination;
            }
            catch
            {
                TryDelete(destination);
                throw;
            }
        }

        internal DatabaseRestoreResult RestoreBackup(string backupPath, string liveDatabasePath, string safetyBackupDirectory)
        {
            var backup = Path.GetFullPath(backupPath);
            var live = Path.GetFullPath(liveDatabasePath);
            if (String.Equals(backup, live, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("The selected backup must not be the live database.", "backupPath");
            if (!File.Exists(backup))
                throw new FileNotFoundException("The selected backup file was not found.", backup);
            if (!File.Exists(live))
                throw new FileNotFoundException("The live database was not found.", live);

            var safetyDirectory = Path.GetFullPath(safetyBackupDirectory);
            Directory.CreateDirectory(safetyDirectory);
            var safetyPath = Path.Combine(safetyDirectory, "garment-manager-before-restore-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + ".sqlite");
            CreateBackup(live, safetyPath);

            using (var backupConnection = DatabaseInitializer.CreateConnection(backup))
            using (var liveConnection = DatabaseInitializer.CreateConnection(live))
            {
                backupConnection.Open();
                AssertIntegrity(backupConnection);
                liveConnection.Open();
                try
                {
                    backupConnection.BackupDatabase(liveConnection, "main", "main", -1, null, BusyRetryMilliseconds);
                    AssertIntegrity(liveConnection);
                }
                catch (Exception restoreError)
                {
                    try
                    {
                        using (var safetyConnection = DatabaseInitializer.CreateConnection(safetyPath))
                        {
                            safetyConnection.Open();
                            AssertIntegrity(safetyConnection);
                            safetyConnection.BackupDatabase(liveConnection, "main", "main", -1, null, BusyRetryMilliseconds);
                            AssertIntegrity(liveConnection);
                        }
                    }
                    catch (Exception recoveryError)
                    {
                        throw new InvalidOperationException("Restore failed and automatic recovery also failed. Preserve the safety backup at " + safetyPath + ".", new AggregateException(restoreError, recoveryError));
                    }
                    throw new InvalidOperationException("Restore failed. The original database was recovered from the safety backup at " + safetyPath + ".", restoreError);
                }
            }
            return new DatabaseRestoreResult(safetyPath);
        }

        internal static string DefaultBackupDirectory
        {
            get
            {
                var commonData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
                return Path.Combine(commonData, "GarmentManager", "Backups");
            }
        }

        private static void AssertIntegrity(SQLiteConnection connection)
        {
            using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA integrity_check";
                var result = Convert.ToString(command.ExecuteScalar());
                if (!String.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("SQLite integrity check failed: " + (result ?? "no result"));
            }
        }

        private static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }
    }
}
