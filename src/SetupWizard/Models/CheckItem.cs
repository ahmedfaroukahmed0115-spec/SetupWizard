namespace SetupWizard.Models
{
    public enum CheckStatus
    {
        Pending,
        Passed,
        Warning,
        Failed,
        Installed,
        MissingWillInstall
    }

    public class CheckItem
    {
        public string Key { get; set; }
        public string Category { get; set; }
        public string Name { get; set; }
        public CheckStatus Status { get; set; }
        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case CheckStatus.Passed: return "Passed";
                    case CheckStatus.Warning: return "Warning";
                    case CheckStatus.Failed: return "Failed";
                    case CheckStatus.Installed: return "Installed";
                    case CheckStatus.MissingWillInstall: return "Missing (Will Install)";
                    default: return "Checking...";
                }
            }
        }
        public string Details { get; set; }
        public bool IsBlocking { get; set; }
    }
}
