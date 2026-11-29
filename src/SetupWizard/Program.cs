using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using DevExpress.LookAndFeel;
using DevExpress.UserSkins;
using DevExpress.XtraEditors;
using SetupWizard.Services;
using SetupWizard.UI;

namespace SetupWizard
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            string overrideLogDir = ParseArgValue(args, "--log-dir");
            bool launchUninstall = HasFlag(args, "--uninstall");
            var logger = new SetupLogger(AppDomain.CurrentDomain.BaseDirectory, overrideLogDir);

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (s, e) =>
            {
                logger.Error("Unhandled UI thread exception.", e.Exception);
                string failedLog = logger.Finalize(SetupOutcome.Failed, fatalException: e.Exception);
                XtraMessageBox.Show(
                    $"An unexpected error occurred during setup:\n\n{e.Exception.Message}\n\nFailure log saved to:\n{failedLog}",
                    "Setup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            };

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var ex = e.ExceptionObject as Exception ?? new Exception(e.ExceptionObject?.ToString() ?? "Unknown fatal error");
                logger.Error("Unhandled AppDomain exception.", ex);
                logger.Finalize(SetupOutcome.Failed, fatalException: ex);
            };

            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                logger.Error("Unobserved task exception.", e.Exception);
                e.SetObserved();
            };

            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                BonusSkins.Register();
                WindowsFormsSettings.SetPerMonitorDpiAware();
                WindowsFormsSettings.LoadApplicationSettings();
                UserLookAndFeel.Default.SetSkinStyle(SkinStyle.WXICompact);
                WindowsFormsSettings.SetAccentColor(System.Drawing.Color.FromArgb(124, 58, 237));

                Application.Run(new MainWizardForm(logger, launchUninstall));
            }
            catch (Exception ex)
            {
                logger.Error("Fatal startup exception.", ex);
                string failedLog = logger.Finalize(SetupOutcome.Failed, fatalException: ex);
                MessageBox.Show(
                    $"Setup failed to start:\n\n{ex.Message}\n\nFailure log saved to:\n{failedLog}",
                    "Setup Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
            }
        }

        private static string ParseArgValue(string[] args, string flag)
        {
            if (args == null) return null;
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], flag, StringComparison.OrdinalIgnoreCase))
                {
                    return args[i + 1];
                }
            }
            return null;
        }

        private static bool HasFlag(string[] args, string flag)
        {
            if (args == null) return false;
            foreach (string a in args)
            {
                if (string.Equals(a, flag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
