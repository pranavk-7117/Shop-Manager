using System;
using System.IO;

namespace GarmentManager.Data
{
    internal static class AppLogger
    {
        internal static string ResolveLogDirectory()
        {
#if DEBUG || GARMENT_MANAGER_TEST
            var testDirectory = Environment.GetEnvironmentVariable("GARMENT_MANAGER_TEST_DATA_DIR");
            if (String.IsNullOrWhiteSpace(testDirectory))
            {
#if DEBUG
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "debug-data", "logs");
#else
                return null;
#endif
            }
            return Path.Combine(Path.GetFullPath(testDirectory), "logs");
#else
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "GarmentManager", "logs");
#endif
        }

        internal static void Write(string message, Exception exception)
        {
            try
            {
                var directory = ResolveLogDirectory();
                if (String.IsNullOrWhiteSpace(directory)) return;
                Directory.CreateDirectory(directory);
                var details = DateTime.UtcNow.ToString("o") + " " + message;
                if (exception != null)
                    details += Environment.NewLine + exception.ToString();
                File.AppendAllText(Path.Combine(directory, "garment-manager.log"), details + Environment.NewLine, System.Text.Encoding.UTF8);
            }
            catch
            {
                // Logging must not prevent the application from starting or closing.
            }
        }
    }
}
