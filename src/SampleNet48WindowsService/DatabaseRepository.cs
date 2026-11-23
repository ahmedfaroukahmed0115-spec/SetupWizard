using System;
using System.Data;
using System.Data.SqlClient;

namespace SampleNet48WindowsService
{
    public sealed class DatabaseRepository
    {
        private readonly string _connectionString;

        public DatabaseRepository(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("Connection string cannot be empty.", nameof(connectionString));

            _connectionString = connectionString;
        }

        public void EnsureDatabaseAndSchema()
        {
            var builder = new SqlConnectionStringBuilder(_connectionString);
            var targetDatabase = builder.InitialCatalog;

            if (string.IsNullOrWhiteSpace(targetDatabase))
                throw new InvalidOperationException("Connection string must specify a Database / Initial Catalog.");

            var masterBuilder = new SqlConnectionStringBuilder(_connectionString)
            {
                InitialCatalog = "master"
            };

            using (var masterConn = new SqlConnection(masterBuilder.ConnectionString))
            {
                masterConn.Open();

                using (var checkCmd = new SqlCommand(
                    "SELECT CASE WHEN DB_ID(@dbName) IS NOT NULL THEN 1 ELSE 0 END", masterConn))
                {
                    checkCmd.Parameters.Add("@dbName", SqlDbType.NVarChar, 128).Value = targetDatabase;
                    var exists = Convert.ToInt32(checkCmd.ExecuteScalar()) == 1;

                    if (!exists)
                    {
                        var escapedDbName = targetDatabase.Replace("]", "]]");
                        using (var createCmd = new SqlCommand($"CREATE DATABASE [{escapedDbName}]", masterConn))
                        {
                            createCmd.ExecuteNonQuery();
                        }
                    }
                }
            }

            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                const string createTableSql = @"
IF OBJECT_ID(N'dbo.ServiceLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ServiceLogs
    (
        Id INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        LoggedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_ServiceLogs_LoggedAtUtc DEFAULT SYSUTCDATETIME(),
        Level NVARCHAR(20) NOT NULL,
        MachineName NVARCHAR(128) NOT NULL,
        Message NVARCHAR(MAX) NOT NULL
    );
END";
                using (var cmd = new SqlCommand(createTableSql, conn))
                {
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public void InsertLog(string level, string message)
        {
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                const string sql = @"
INSERT INTO dbo.ServiceLogs (LoggedAtUtc, Level, MachineName, Message)
VALUES (@LoggedAtUtc, @Level, @MachineName, @Message);";

                using (var cmd = new SqlCommand(sql, conn))
                {
                    cmd.Parameters.Add("@LoggedAtUtc", SqlDbType.DateTime2).Value = DateTime.UtcNow;
                    cmd.Parameters.Add("@Level", SqlDbType.NVarChar, 20).Value = level ?? "INFO";
                    cmd.Parameters.Add("@MachineName", SqlDbType.NVarChar, 128).Value = Environment.MachineName;
                    cmd.Parameters.Add("@Message", SqlDbType.NVarChar, -1).Value = message ?? string.Empty;
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public int GetLogCount()
        {
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();

                using (var cmd = new SqlCommand("SELECT COUNT(*) FROM dbo.ServiceLogs;", conn))
                {
                    return Convert.ToInt32(cmd.ExecuteScalar());
                }
            }
        }
    }
}
