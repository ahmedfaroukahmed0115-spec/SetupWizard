using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public class ConfigUpdater
    {
        public static Dictionary<string, string> BuildTokenMap(InstallState state)
        {
            string authSegment = state.DbUseWindowsAuth
                ? "Integrated Security=True;"
                : $"User ID={state.DbUsername};Password={state.DbPassword};";

            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["TO_BE_REPLACED_SERVER"] = state.DbServer ?? string.Empty,
                ["TO_BE_REPLACED_PORT"] = state.DbPort.ToString(),
                ["TO_BE_REPLACED_DB"] = state.DbName ?? string.Empty,
                ["TO_BE_REPLACED_USER"] = state.DbUseWindowsAuth ? string.Empty : (state.DbUsername ?? string.Empty),
                ["TO_BE_REPLACED_PASSWORD"] = state.DbUseWindowsAuth ? string.Empty : (state.DbPassword ?? string.Empty),
                ["TO_BE_REPLACED_AUTH"] = authSegment,
                ["TO_BE_REPLACED_LOGS_PATH"] = state.LogsFolderPath ?? string.Empty,
                ["TO_BE_REPLACED_UPGRADE_PATH"] = state.UpgradeFolderPath ?? string.Empty,
                ["TO_BE_REPLACED_AtharAdminPortal_PORT"] = state.Config.AtharAdminPortal.Port.ToString(),
                ["TO_BE_REPLACED_AtharAPI_PORT"] = state.Config.AtharAPI.Port.ToString()
            };
        }

        public static string ReplaceTokensInText(
            string text,
            IDictionary<string, string> tokens,
            out int replacementCount,
            bool escapeForJson = false)
        {
            replacementCount = 0;
            if (string.IsNullOrEmpty(text) || tokens == null || tokens.Count == 0)
                return text;

            string result = text;
            foreach (var kvp in tokens)
            {
                if (string.IsNullOrEmpty(kvp.Key))
                    continue;

                if (result.IndexOf(kvp.Key, StringComparison.Ordinal) >= 0)
                {
                    string value = kvp.Value ?? string.Empty;
                    if (escapeForJson)
                    {
                        value = value.Replace("\\", "\\\\").Replace("\"", "\\\"");
                    }

                    result = result.Replace(kvp.Key, value);
                    replacementCount++;
                }
            }

            return result;
        }

        public bool ReplaceTokensInFile(
            string filePath,
            IDictionary<string, string> tokens,
            bool escapeForJson = false,
            Action<string> log = null)
        {
            if (!File.Exists(filePath))
                return false;

            string original = File.ReadAllText(filePath);
            string updated = ReplaceTokensInText(original, tokens, out int count, escapeForJson);

            if (count > 0)
            {
                CreateBackup(filePath);
                File.WriteAllText(filePath, updated);
                log?.Invoke($"Replaced {count} placeholder token type(s) in {filePath}.");
                return true;
            }

            return false;
        }

        public void UpdateConfigFileHybrid(
            string filePath,
            bool isJson,
            string connectionString,
            IEnumerable<string> connectionStringNames,
            IDictionary<string, string> tokens,
            Action<string> log = null)
        {
            if (!File.Exists(filePath))
                return;

            string original = File.ReadAllText(filePath);
            bool hasDbTokens =
                original.IndexOf("TO_BE_REPLACED_DB", StringComparison.Ordinal) >= 0 ||
                original.IndexOf("TO_BE_REPLACED_SERVER", StringComparison.Ordinal) >= 0 ||
                original.IndexOf("TO_BE_REPLACED_PORT", StringComparison.Ordinal) >= 0 ||
                original.IndexOf("TO_BE_REPLACED_AUTH", StringComparison.Ordinal) >= 0;

            ReplaceTokensInFile(filePath, tokens, escapeForJson: isJson, log: log);

            // If no DB placeholder tokens were used in this file, fall back to structured patching
            if (!hasDbTokens)
            {
                if (isJson)
                {
                    UpdateAppSettings(filePath, connectionString, connectionStringNames, log);
                }
                else
                {
                    UpdateWebConfig(filePath, connectionString, connectionStringNames, log);
                }
            }
        }

        public void UpdateWebConfig(
            string webConfigPath,
            string connectionString,
            IEnumerable<string> connectionStringNames = null,
            Action<string> log = null)
        {
            if (!File.Exists(webConfigPath))
            {
                throw new FileNotFoundException($"Config file not found at {webConfigPath}");
            }

            CreateBackup(webConfigPath);

            var doc = XDocument.Load(webConfigPath, LoadOptions.PreserveWhitespace);
            var root = doc.Root ?? throw new InvalidOperationException("Invalid XML config: missing root element.");

            var connStringsEl = root.Element("connectionStrings");
            if (connStringsEl == null)
            {
                connStringsEl = new XElement("connectionStrings");
                root.Add(connStringsEl);
            }

            var targetNames = (connectionStringNames ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();

            var addElements = connStringsEl.Elements("add").ToList();
            int updatedCount = 0;

            if (targetNames.Count > 0)
            {
                foreach (string targetName in targetNames)
                {
                    var match = addElements.FirstOrDefault(e =>
                        string.Equals((string)e.Attribute("name"), targetName, StringComparison.OrdinalIgnoreCase));

                    if (match != null)
                    {
                        match.SetAttributeValue("connectionString", connectionString);
                        if (match.Attribute("providerName") == null)
                        {
                            match.SetAttributeValue("providerName", "System.Data.SqlClient");
                        }
                        updatedCount++;
                    }
                    else
                    {
                        connStringsEl.Add(new XElement("add",
                            new XAttribute("name", targetName),
                            new XAttribute("connectionString", connectionString),
                            new XAttribute("providerName", "System.Data.SqlClient")));
                        updatedCount++;
                    }
                }
            }
            else if (addElements.Count > 0)
            {
                foreach (var el in addElements)
                {
                    el.SetAttributeValue("connectionString", connectionString);
                    updatedCount++;
                }
            }
            else
            {
                connStringsEl.Add(new XElement("add",
                    new XAttribute("name", "DefaultConnection"),
                    new XAttribute("connectionString", connectionString),
                    new XAttribute("providerName", "System.Data.SqlClient")));
                updatedCount++;
            }

            doc.Save(webConfigPath);
            log?.Invoke($"Updated {updatedCount} connection string(s) in {webConfigPath}.");
        }

        public void UpdateAppSettings(
            string appSettingsPath,
            string connectionString,
            IEnumerable<string> connectionStringNames = null,
            Action<string> log = null)
        {
            if (!File.Exists(appSettingsPath))
            {
                throw new FileNotFoundException($"appsettings.json not found at {appSettingsPath}");
            }

            CreateBackup(appSettingsPath);

            string rawJson = File.ReadAllText(appSettingsPath);
            var rootObj = JObject.Parse(rawJson);

            var connStringsObj = rootObj["ConnectionStrings"] as JObject;
            if (connStringsObj == null)
            {
                connStringsObj = new JObject();
                rootObj["ConnectionStrings"] = connStringsObj;
            }

            var targetNames = (connectionStringNames ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .ToList();

            int updatedCount = 0;

            if (targetNames.Count > 0)
            {
                foreach (string targetName in targetNames)
                {
                    var existingProp = connStringsObj.Properties()
                        .FirstOrDefault(p => string.Equals(p.Name, targetName, StringComparison.OrdinalIgnoreCase));

                    if (existingProp != null)
                    {
                        existingProp.Value = connectionString;
                    }
                    else
                    {
                        connStringsObj[targetName] = connectionString;
                    }
                    updatedCount++;
                }
            }
            else if (connStringsObj.Properties().Any())
            {
                foreach (var prop in connStringsObj.Properties().ToList())
                {
                    prop.Value = connectionString;
                    updatedCount++;
                }
            }
            else
            {
                connStringsObj["DefaultConnection"] = connectionString;
                updatedCount++;
            }

            File.WriteAllText(appSettingsPath, rootObj.ToString(Formatting.Indented));
            log?.Invoke($"Updated {updatedCount} connection string(s) in {appSettingsPath}.");
        }

        private static void CreateBackup(string filePath)
        {
            string backupPath = filePath + ".bak";
            if (!File.Exists(backupPath))
            {
                File.Copy(filePath, backupPath, overwrite: false);
            }
        }
    }
}
