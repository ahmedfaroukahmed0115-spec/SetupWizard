using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using SetupWizard.Models;

namespace SetupWizard.Services
{
    public class SqlScriptRunner
    {
        private static readonly Regex GoBatchRegex = new Regex(
            @"^\s*GO(?:\s+\d+)?\s*(?:--.*)?$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static List<string> SplitBatches(string scriptContent)
        {
            if (string.IsNullOrWhiteSpace(scriptContent))
                return new List<string>();

            return GoBatchRegex.Split(scriptContent)
                .Select(b => b.Trim())
                .Where(b => !string.IsNullOrWhiteSpace(b))
                .ToList();
        }

        public async Task RunDatabaseScriptsAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken = default)
        {
            if (!state.RunDatabaseScripts)
            {
                log("Database script execution is disabled by user. Skipping.");
                return;
            }

            string scriptsDir = Path.Combine(
                state.BaseDirectory,
                state.Config.PayloadsFolderName,
                state.Config.DatabaseScripts.FolderName);

            if (!Directory.Exists(scriptsDir))
            {
                log($"[WARN] Database scripts folder not found at {scriptsDir}. Skipping SQL scripts.");
                return;
            }

            List<string> scriptFiles = ResolveScriptFiles(scriptsDir, state.Config.DatabaseScripts.Scripts);
            if (scriptFiles.Count == 0)
            {
                log($"[WARN] No .sql scripts found in {scriptsDir}. Skipping.");
                return;
            }

            if (state.Config.DatabaseScripts.CreateDatabaseIfMissing)
            {
                await EnsureDatabaseExistsAsync(state, log, cancellationToken).ConfigureAwait(false);
            }

            string connStr = SqlConnectionTester.BuildConnectionString(
                state.DbServer,
                state.DbPort,
                state.DbName,
                state.DbUseWindowsAuth,
                state.DbUsername,
                state.DbPassword,
                state.DbTrustServerCertificate,
                connectTimeoutSeconds: 30);

            var tokens = ConfigUpdater.BuildTokenMap(state);

            using (var connection = new SqlConnection(connStr))
            {
                log($"Connecting to SQL Server '{state.DbServer},{state.DbPort}' / database '{state.DbName}'...");
                await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

                foreach (string scriptPath in scriptFiles)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    string fileName = Path.GetFileName(scriptPath);
                    string rawContent = File.ReadAllText(scriptPath);
                    string content = ConfigUpdater.ReplaceTokensInText(rawContent, tokens, out int replacedTokens, escapeForJson: false);
                    if (replacedTokens > 0)
                    {
                        log($"Replaced {replacedTokens} placeholder token type(s) in SQL script '{fileName}'.");
                    }

                    List<string> batches = SplitBatches(content);

                    log($"Executing SQL script '{fileName}' ({batches.Count} batch(es))...");
                    for (int i = 0; i < batches.Count; i++)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        using (var cmd = new SqlCommand(batches[i], connection))
                        {
                            cmd.CommandTimeout = 300;
                            await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                        }
                    }
                    log($"SQL script '{fileName}' completed successfully.");
                }
            }
        }

        private static async Task EnsureDatabaseExistsAsync(
            InstallState state,
            Action<string> log,
            CancellationToken cancellationToken)
        {
            string masterConnStr = SqlConnectionTester.BuildConnectionString(
                state.DbServer,
                state.DbPort,
                "master",
                state.DbUseWindowsAuth,
                state.DbUsername,
                state.DbPassword,
                state.DbTrustServerCertificate,
                connectTimeoutSeconds: 30);

            string safeDbBracket = state.DbName.Replace("]", "]]");
            string sql = $@"
IF DB_ID(@dbName) IS NULL
BEGIN
    CREATE DATABASE [{safeDbBracket}];
END";

            using (var conn = new SqlConnection(masterConnStr))
            {
                await conn.OpenAsync(cancellationToken).ConfigureAwait(false);
                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.AddWithValue("@dbName", state.DbName);
                    cmd.CommandTimeout = 60;
                    await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            log($"Verified database '{state.DbName}' exists on '{state.DbServer},{state.DbPort}'.");
        }

        private static List<string> ResolveScriptFiles(string scriptsDir, List<string> configuredScripts)
        {
            if (configuredScripts != null && configuredScripts.Count > 0)
            {
                return configuredScripts
                    .Select(s => Path.Combine(scriptsDir, s))
                    .Where(File.Exists)
                    .ToList();
            }

            return Directory.GetFiles(scriptsDir, "*.sql")
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
    }
}
