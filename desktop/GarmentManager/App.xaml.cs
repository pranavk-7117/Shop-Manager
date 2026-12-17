using System;
using System.Windows;
using GarmentManager.Data;

namespace GarmentManager
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            DispatcherUnhandledException += OnDispatcherUnhandledException;
            AppLogger.Write("Application startup.", null);
            base.OnStartup(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            AppLogger.Write("Application exit code " + e.ApplicationExitCode.ToString() + ".", null);
            base.OnExit(e);
        }

        private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
        {
            AppLogger.Write("Unhandled UI exception.", e.Exception);
            MessageBox.Show("An unexpected error occurred. Details were written to the Garment Manager log.", "Garment Manager", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
