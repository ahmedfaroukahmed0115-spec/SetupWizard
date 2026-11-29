using System;
using System.Text.RegularExpressions;

namespace SetupWizard.Services
{
    /// <summary>
    /// Semantic version parsing and comparison helper supporting 2-, 3-, or 4-part versions
    /// (e.g. "1.0", "1.2.3", "8.0.34", "1.2.0-rc1").
    /// </summary>
    public static class VersionComparer
    {
        private static readonly Regex NumericPrefixRegex = new Regex(
            @"^\s*v?(\d+(?:\.\d+){0,3})",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static Version ParseOrDefault(string versionText)
        {
            if (string.IsNullOrWhiteSpace(versionText))
                return new Version(0, 0, 0, 0);

            var match = NumericPrefixRegex.Match(versionText);
            if (!match.Success)
                return new Version(0, 0, 0, 0);

            string numeric = match.Groups[1].Value;
            string[] parts = numeric.Split('.');

            int major = parts.Length > 0 && int.TryParse(parts[0], out int m0) ? m0 : 0;
            int minor = parts.Length > 1 && int.TryParse(parts[1], out int m1) ? m1 : 0;
            int build = parts.Length > 2 && int.TryParse(parts[2], out int m2) ? m2 : 0;
            int rev = parts.Length > 3 && int.TryParse(parts[3], out int m3) ? m3 : 0;

            return new Version(major, minor, build, rev);
        }

        /// <summary>
        /// Returns &lt; 0 if left &lt; right, 0 if equal, &gt; 0 if left &gt; right.
        /// </summary>
        public static int Compare(string left, string right)
        {
            return ParseOrDefault(left).CompareTo(ParseOrDefault(right));
        }

        /// <summary>
        /// True when <paramref name="packageVersion"/> is strictly greater than <paramref name="installedVersion"/>
        /// (or when <paramref name="installedVersion"/> is empty/unknown).
        /// </summary>
        public static bool IsUpgradeAvailable(string installedVersion, string packageVersion)
        {
            if (string.IsNullOrWhiteSpace(packageVersion))
                return false;
            if (string.IsNullOrWhiteSpace(installedVersion))
                return true;

            return Compare(packageVersion, installedVersion) > 0;
        }

        /// <summary>
        /// True when <paramref name="installedVersion"/> meets or exceeds <paramref name="minimumRequiredVersion"/>.
        /// </summary>
        public static bool IsVersionSatisfied(string installedVersion, string minimumRequiredVersion)
        {
            if (string.IsNullOrWhiteSpace(installedVersion))
                return false;
            if (string.IsNullOrWhiteSpace(minimumRequiredVersion))
                return true;

            return Compare(installedVersion, minimumRequiredVersion) >= 0;
        }
    }
}
