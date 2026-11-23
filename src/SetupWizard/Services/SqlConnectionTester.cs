using System;
using System.Data.SqlClient;
using System.Threading.Tasks;

namespace SetupWizard.Services
{
    public class SqlConnectionTester
    {
        public static string BuildConnectionString(
            string server,
            int port,
            string database,
            bool useWindowsAuth,
            string username,
            string password,
            bool trustServerCertificate = true,
            int connectTimeoutSeconds = 15)
        {
            if (string.IsNullOrWhiteSpace(server))
                throw new ArgumentException("Database server is required.", nameof(server));
            if (string.IsNullOrWhiteSpace(database))
                throw new ArgumentException("Database name is required.", nameof(database));

            string dataSource = server.Trim();
            if (port > 0 && !dataSource.Contains(","))
            {
                dataSource = $"{dataSource},{port}";
            }

            var builder = new SqlConnectionStringBuilder
            {
                DataSource = dataSource,
                InitialCatalog = database.Trim(),
                IntegratedSecurity = useWindowsAuth,
                TrustServerCertificate = trustServerCertificate,
                ConnectTimeout = connectTimeoutSeconds,
                MultipleActiveResultSets = true
            };

            if (!useWindowsAuth)
            {
                builder.UserID = username ?? string.Empty;
                builder.Password = password ?? string.Empty;
            }

            return builder.ConnectionString;
        }

        public static async Task<(bool Success, string Message)> TestConnectionAsync(
            string server,
            int port,
            string database,
            bool useWindowsAuth,
            string username,
            string password,
            bool trustServerCertificate = true)
        {
            try
            {
                string connStr = BuildConnectionString(
                    server,
                    port,
                    database,
                    useWindowsAuth,
                    username,
                    password,
                    trustServerCertificate,
                    connectTimeoutSeconds: 5);

                using (var conn = new SqlConnection(connStr))
                {
                    await conn.OpenAsync().ConfigureAwait(false);
                    string version = conn.ServerVersion;
                    return (true, $"Connection succeeded! SQL Server version: {version}");
                }
            }
            catch (Exception ex)
            {
                return (false, $"Connection failed: {ex.Message}");
            }
        }
    }
}
