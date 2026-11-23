using System;
using System.Windows.Forms;
using DevExpress.LookAndFeel;
using DevExpress.UserSkins;
using DevExpress.XtraEditors;
using SetupWizard.UI;

namespace SetupWizard
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            BonusSkins.Register();
            WindowsFormsSettings.SetPerMonitorDpiAware();
            WindowsFormsSettings.LoadApplicationSettings();
            UserLookAndFeel.Default.SetSkinStyle(SkinStyle.WXICompact);

            Application.Run(new MainWizardForm());
        }
    }
}
