using System.Windows;
using System.Windows.Threading;

namespace HelixViewportDriftRepro;

public partial class App : Application
{
    public App()
    {
        // Make startup failures visible (otherwise WPF can just exit and users see "no window").
        DispatcherUnhandledException += (_, e) =>
        {
            try
            {
                MessageBox.Show(e.Exception.ToString(), "HelixViewportDriftRepro - Unhandled exception", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // ignore
            }

            e.Handled = true;
            Shutdown(-1);
        };

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                MessageBox.Show(e.ExceptionObject?.ToString() ?? "<null>", "HelixViewportDriftRepro - Fatal exception", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // ignore
            }
        };
    }
}


