using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public class MachineKeyData
    {
        public string ValidationKey { get; set; }
        public string DecryptionKey { get; set; }
        public string Validation { get; set; } = "HMACSHA256";
        public string Decryption { get; set; } = "AES";

        public bool IsValid =>
            !string.IsNullOrWhiteSpace(ValidationKey) &&
            !string.IsNullOrWhiteSpace(DecryptionKey) &&
            ValidationKey.IndexOf("AutoGenerate", StringComparison.OrdinalIgnoreCase) < 0 &&
            DecryptionKey.IndexOf("AutoGenerate", StringComparison.OrdinalIgnoreCase) < 0;
    }

    public class ConfigUpdater
    {
        public static Dictionary<string, string> BuildTokenMap(InstallState state)
        {
            string authSegment = state.DbUseWindowsAuth
                ? "Integrated Security=True;"
                : $"User ID={state.DbUsername};Password={state.DbPassword};";

            var apps = state.Config.Apps;
            var apiApp = state.Config.FindApp("AtharAPI") ?? apps.FirstOrDefault(a => a.Runtime == WebAppRuntime.AspNetCore);
            var beApp = state.Config.FindApp("AtharAdminPortal") ?? apps.FirstOrDefault(a => a.Runtime == WebAppRuntime.Net48) ?? apiApp;

            var map = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["TO_BE_REPLACED_SERVER"] = state.DbServer ?? string.Empty,
                ["TO_BE_REPLACED_PORT"] = state.DbPort.ToString(),
                ["TO_BE_REPLACED_DB"] = state.DbName ?? string.Empty,
                ["TO_BE_REPLACED_USER"] = state.DbUseWindowsAuth ? string.Empty : (state.DbUsername ?? string.Empty),
                ["TO_BE_REPLACED_PASSWORD"] = state.DbUseWindowsAuth ? string.Empty : (state.DbPassword ?? string.Empty),
                ["TO_BE_REPLACED_AUTH"] = authSegment,
                ["TO_BE_REPLACED_LOGS_PATH"] = state.LogsFolderPath ?? string.Empty,
                ["TO_BE_REPLACED_UPGRADE_PATH"] = state.UpgradeFolderPath ?? string.Empty,
                ["TO_BE_REPLACED_API_FQDN"] = state.ApiFqdn ?? string.Empty,
                ["TO_BE_REPLACED_BE_FQDN"] = state.BeFqdn ?? string.Empty,
                ["TO_BE_REPLACED_OTHER_SERVER_IP"] = state.IsTwoServerDeployment ? (state.OtherServerIp ?? string.Empty) : string.Empty,
                ["TO_BE_REPLACED_API_URL"] = !string.IsNullOrWhiteSpace(state.ApiFqdn) && apiApp != null
                    ? $"https://{state.ApiFqdn}:{apiApp.Port}"
                    : string.Empty,
                ["TO_BE_REPLACED_BE_URL"] = !string.IsNullOrWhiteSpace(state.BeFqdn) && beApp != null
                    ? $"https://{state.BeFqdn}:{beApp.Port}"
                    : string.Empty
            };

            foreach (var app in apps)
                map[$"TO_BE_REPLACED_{app.Key}_PORT"] = app.Port.ToString();

            return map;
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
            // Longest tokens first, so a token that is a prefix of another never replaces part of it.
            foreach (var kvp in tokens.OrderByDescending(t => t.Key?.Length ?? 0))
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

        /// <summary>
        /// Creates or updates a static &lt;machineKey&gt; (AES + HMACSHA256) under &lt;system.web&gt;
        /// in a .NET Framework web.config so ViewState/FormsAuth/anti-forgery tokens remain valid across recycles.
        /// </summary>
        public (string ValidationKey, string DecryptionKey) EnsureStaticMachineKey(
            string webConfigPath,
            Action<string> log = null,
            bool preserveExisting = false,
            MachineKeyData overrideKey = null)
        {
            if (!File.Exists(webConfigPath))
            {
                throw new FileNotFoundException($"Config file not found at {webConfigPath}");
            }

            CreateBackup(webConfigPath);

            var doc = XDocument.Load(webConfigPath, LoadOptions.PreserveWhitespace);
            var root = doc.Root ?? throw new InvalidOperationException("Invalid XML config: missing root element.");

            var systemWeb = root.Element("system.web");
            if (systemWeb == null)
            {
                systemWeb = new XElement("system.web");
                root.Add(systemWeb);
            }

            var machineKey = systemWeb.Element("machineKey");

            // 1. If user explicitly imported a shared Web Farm machine key, apply it directly
            if (overrideKey != null && overrideKey.IsValid)
            {
                if (machineKey == null)
                {
                    machineKey = new XElement("machineKey");
                    systemWeb.Add(machineKey);
                }

                string valAlg = string.IsNullOrWhiteSpace(overrideKey.Validation) ? "HMACSHA256" : overrideKey.Validation;
                string decAlg = string.IsNullOrWhiteSpace(overrideKey.Decryption) ? "AES" : overrideKey.Decryption;

                machineKey.SetAttributeValue("validationKey", overrideKey.ValidationKey.Trim());
                machineKey.SetAttributeValue("decryptionKey", overrideKey.DecryptionKey.Trim());
                machineKey.SetAttributeValue("validation", valAlg);
                machineKey.SetAttributeValue("decryption", decAlg);

                doc.Save(webConfigPath);
                log?.Invoke($"Applied imported shared <machineKey> ({decAlg} / {valAlg}) in {webConfigPath}.");
                return (overrideKey.ValidationKey.Trim(), overrideKey.DecryptionKey.Trim());
            }

            // 2. Preserve existing static key on Update if requested
            if (preserveExisting && machineKey != null)
            {
                string existingVal = (string)machineKey.Attribute("validationKey");
                string existingDec = (string)machineKey.Attribute("decryptionKey");
                if (!string.IsNullOrWhiteSpace(existingVal) &&
                    !string.IsNullOrWhiteSpace(existingDec) &&
                    existingVal.IndexOf("AutoGenerate", StringComparison.OrdinalIgnoreCase) < 0 &&
                    existingDec.IndexOf("AutoGenerate", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    log?.Invoke($"Preserved existing static <machineKey> in {webConfigPath}.");
                    return (existingVal, existingDec);
                }
            }

            // 3. Generate a new cryptographically secure static machine key
            string validationKey = GenerateHexKey(64); // 128 hex chars (512-bit for HMACSHA256)
            string decryptionKey = GenerateHexKey(32); // 64 hex chars (256-bit for AES)

            if (machineKey == null)
            {
                machineKey = new XElement("machineKey");
                systemWeb.Add(machineKey);
            }

            machineKey.SetAttributeValue("validationKey", validationKey);
            machineKey.SetAttributeValue("decryptionKey", decryptionKey);
            machineKey.SetAttributeValue("validation", "HMACSHA256");
            machineKey.SetAttributeValue("decryption", "AES");

            doc.Save(webConfigPath);
            log?.Invoke($"Configured static <machineKey> (AES / HMACSHA256) in {webConfigPath}.");

            return (validationKey, decryptionKey);
        }

        public static MachineKeyData GenerateStaticMachineKey()
        {
            return new MachineKeyData
            {
                ValidationKey = GenerateHexKey(64),
                DecryptionKey = GenerateHexKey(32),
                Validation = "HMACSHA256",
                Decryption = "AES"
            };
        }

        public static void ExportMachineKeyToFile(string filePath, MachineKeyData key)
        {
            if (key == null || !key.IsValid)
                throw new ArgumentException("Machine key data is missing or invalid.");

            string ext = Path.GetExtension(filePath) ?? string.Empty;
            if (ext.Equals(".xml", StringComparison.OrdinalIgnoreCase) || ext.Equals(".config", StringComparison.OrdinalIgnoreCase))
            {
                var doc = new XDocument(
                    new XElement("machineKey",
                        new XAttribute("validationKey", key.ValidationKey),
                        new XAttribute("decryptionKey", key.DecryptionKey),
                        new XAttribute("validation", string.IsNullOrWhiteSpace(key.Validation) ? "HMACSHA256" : key.Validation),
                        new XAttribute("decryption", string.IsNullOrWhiteSpace(key.Decryption) ? "AES" : key.Decryption)));
                doc.Save(filePath);
            }
            else
            {
                File.WriteAllText(filePath, JsonConvert.SerializeObject(key, Formatting.Indented));
            }
        }

        public static MachineKeyData ImportMachineKeyFromFile(string filePath)
        {
            if (!File.Exists(filePath))
                throw new FileNotFoundException($"Machine key file not found: {filePath}");

            string raw = File.ReadAllText(filePath).Trim();
            if (string.IsNullOrWhiteSpace(raw))
                throw new InvalidDataException("Machine key file is empty.");

            MachineKeyData result;
            if (raw.StartsWith("<", StringComparison.Ordinal))
            {
                // Supports standalone <machineKey .../> XML OR an existing server's web.config!
                var doc = XDocument.Parse(raw);
                var mk = doc.Root?.Name.LocalName == "machineKey"
                    ? doc.Root
                    : doc.Descendants("machineKey").FirstOrDefault();

                if (mk == null)
                    throw new InvalidDataException("No <machineKey> element was found in the selected XML/config file.");

                result = new MachineKeyData
                {
                    ValidationKey = (string)mk.Attribute("validationKey"),
                    DecryptionKey = (string)mk.Attribute("decryptionKey"),
                    Validation = (string)mk.Attribute("validation") ?? "HMACSHA256",
                    Decryption = (string)mk.Attribute("decryption") ?? "AES"
                };
            }
            else
            {
                result = JsonConvert.DeserializeObject<MachineKeyData>(raw);
            }

            if (result == null || !result.IsValid)
                throw new InvalidDataException("The selected file does not contain a valid static validationKey and decryptionKey.");

            return result;
        }

        public static string GenerateHexKey(int byteLength)
        {
            byte[] bytes = new byte[byteLength];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(bytes);
            }

            var sb = new StringBuilder(byteLength * 2);
            foreach (byte b in bytes)
            {
                sb.Append(b.ToString("X2"));
            }
            return sb.ToString();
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

        /// <summary>
        /// Reflects API FQDN, BE FQDN, and optional Two-Server Other Server IP into web.config (&lt;appSettings&gt;)
        /// or appsettings.json ("Endpoints" section) so they are always available even if no placeholder tokens were present.
        /// </summary>
        public void ApplyTopologySettings(
            string filePath,
            bool isJson,
            InstallState state,
            Action<string> log = null)
        {
            if (state == null || string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return;

            if (string.IsNullOrWhiteSpace(state.ApiFqdn) &&
                string.IsNullOrWhiteSpace(state.BeFqdn) &&
                !state.IsTwoServerDeployment)
            {
                return;
            }

            CreateBackup(filePath);
            string otherIp = state.IsTwoServerDeployment ? (state.OtherServerIp ?? string.Empty).Trim() : string.Empty;

            if (isJson)
            {
                var rootObj = JObject.Parse(File.ReadAllText(filePath));
                var endpoints = rootObj["Endpoints"] as JObject;
                if (endpoints == null)
                {
                    endpoints = new JObject();
                    rootObj["Endpoints"] = endpoints;
                }

                if (!string.IsNullOrWhiteSpace(state.ApiFqdn))
                    endpoints["ApiFqdn"] = state.ApiFqdn.Trim();
                if (!string.IsNullOrWhiteSpace(state.BeFqdn))
                    endpoints["BeFqdn"] = state.BeFqdn.Trim();

                endpoints["TwoServerDeployment"] = state.IsTwoServerDeployment;
                endpoints["OtherServerIp"] = otherIp;

                File.WriteAllText(filePath, rootObj.ToString(Formatting.Indented));
                log?.Invoke($"Updated Endpoints (ApiFqdn, BeFqdn, OtherServerIp) in {filePath}.");
            }
            else
            {
                var doc = XDocument.Load(filePath, LoadOptions.PreserveWhitespace);
                var root = doc.Root ?? throw new InvalidOperationException("Invalid XML config: missing root element.");

                var appSettings = root.Element("appSettings");
                if (appSettings == null)
                {
                    appSettings = new XElement("appSettings");
                    root.Add(appSettings);
                }

                if (!string.IsNullOrWhiteSpace(state.ApiFqdn))
                    UpsertAppSetting(appSettings, "ApiFqdn", state.ApiFqdn.Trim());
                if (!string.IsNullOrWhiteSpace(state.BeFqdn))
                    UpsertAppSetting(appSettings, "BeFqdn", state.BeFqdn.Trim());
                UpsertAppSetting(appSettings, "TwoServerDeployment", state.IsTwoServerDeployment.ToString());
                UpsertAppSetting(appSettings, "OtherServerIp", otherIp);

                doc.Save(filePath);
                log?.Invoke($"Updated <appSettings> (ApiFqdn, BeFqdn, OtherServerIp) in {filePath}.");
            }
        }

        private static void UpsertAppSetting(XElement appSettings, string key, string value)
        {
            var existing = appSettings.Elements("add")
                .FirstOrDefault(e => string.Equals((string)e.Attribute("key"), key, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                existing.SetAttributeValue("value", value);
            }
            else
            {
                appSettings.Add(new XElement("add",
                    new XAttribute("key", key),
                    new XAttribute("value", value)));
            }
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
