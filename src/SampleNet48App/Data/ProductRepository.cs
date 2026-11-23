using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using SampleNet48App.Models;

namespace SampleNet48App.Data
{
    public class ProductRepository
    {
        private readonly string _connectionString;

        public ProductRepository(string connectionString)
        {
            if (string.IsNullOrWhiteSpace(connectionString))
                throw new ArgumentException("Connection string cannot be empty.", nameof(connectionString));

            _connectionString = connectionString;
        }

        public string GetServerAndDatabaseInfo()
        {
            var builder = new SqlConnectionStringBuilder(_connectionString);
            return $"Server={builder.DataSource}, Database={builder.InitialCatalog}";
        }

        /// <summary>
        /// Ensures the target database and Products table exist on the local SQL Server instance.
        /// </summary>
        public void EnsureDatabaseAndSchema()
        {
            var targetBuilder = new SqlConnectionStringBuilder(_connectionString);
            string databaseName = targetBuilder.InitialCatalog;

            if (string.IsNullOrWhiteSpace(databaseName))
                throw new InvalidOperationException("Connection string must specify a Database / Initial Catalog.");

            // Connect to master to create the database if it does not exist yet.
            var masterBuilder = new SqlConnectionStringBuilder(_connectionString)
            {
                InitialCatalog = "master"
            };

            using (var masterConn = new SqlConnection(masterBuilder.ConnectionString))
            {
                masterConn.Open();
                using (var cmd = masterConn.CreateCommand())
                {
                    cmd.CommandText = @"
IF DB_ID(@dbName) IS NULL
BEGIN
    DECLARE @sql NVARCHAR(MAX) = N'CREATE DATABASE ' + QUOTENAME(@dbName);
    EXEC sp_executesql @sql;
END";
                    cmd.Parameters.Add("@dbName", SqlDbType.NVarChar, 128).Value = databaseName;
                    cmd.ExecuteNonQuery();
                }
            }

            // Connect to the target database and ensure the Products table exists.
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
IF OBJECT_ID(N'dbo.Products', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Products
    (
        Id        INT IDENTITY(1,1) NOT NULL PRIMARY KEY,
        Name      NVARCHAR(100)     NOT NULL,
        Category  NVARCHAR(50)      NOT NULL,
        Price     DECIMAL(18, 2)    NOT NULL,
        CreatedAt DATETIME2         NOT NULL CONSTRAINT DF_Products_CreatedAt DEFAULT (SYSUTCDATETIME())
    );
END";
                    cmd.ExecuteNonQuery();
                }
            }
        }

        public string TestConnection()
        {
            using (var conn = new SqlConnection(_connectionString))
            {
                conn.Open();
                using (var cmd = new SqlCommand("SELECT @@SERVERNAME + ' | ' + DB_NAME() + ' | ' + CAST(SERVERPROPERTY('ProductVersion') AS NVARCHAR(50))", conn))
                {
                    return Convert.ToString(cmd.ExecuteScalar());
                }
            }
        }

        public List<Product> GetAll()
        {
            var results = new List<Product>();

            using (var conn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand("SELECT Id, Name, Category, Price, CreatedAt FROM dbo.Products ORDER BY Id", conn))
            {
                conn.Open();
                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        results.Add(MapProduct(reader));
                    }
                }
            }

            return results;
        }

        public Product GetById(int id)
        {
            using (var conn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand("SELECT Id, Name, Category, Price, CreatedAt FROM dbo.Products WHERE Id = @Id", conn))
            {
                cmd.Parameters.Add("@Id", SqlDbType.Int).Value = id;
                conn.Open();

                using (var reader = cmd.ExecuteReader())
                {
                    return reader.Read() ? MapProduct(reader) : null;
                }
            }
        }

        public int Create(Product product)
        {
            using (var conn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(@"
INSERT INTO dbo.Products (Name, Category, Price)
OUTPUT INSERTED.Id
VALUES (@Name, @Category, @Price);", conn))
            {
                cmd.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = product.Name;
                cmd.Parameters.Add("@Category", SqlDbType.NVarChar, 50).Value = product.Category;
                var priceParam = cmd.Parameters.Add("@Price", SqlDbType.Decimal);
                priceParam.Precision = 18;
                priceParam.Scale = 2;
                priceParam.Value = product.Price;

                conn.Open();
                int newId = Convert.ToInt32(cmd.ExecuteScalar());
                product.Id = newId;
                return newId;
            }
        }

        public bool Update(Product product)
        {
            using (var conn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand(@"
UPDATE dbo.Products
SET Name = @Name,
    Category = @Category,
    Price = @Price
WHERE Id = @Id;", conn))
            {
                cmd.Parameters.Add("@Id", SqlDbType.Int).Value = product.Id;
                cmd.Parameters.Add("@Name", SqlDbType.NVarChar, 100).Value = product.Name;
                cmd.Parameters.Add("@Category", SqlDbType.NVarChar, 50).Value = product.Category;
                var priceParam = cmd.Parameters.Add("@Price", SqlDbType.Decimal);
                priceParam.Precision = 18;
                priceParam.Scale = 2;
                priceParam.Value = product.Price;

                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        public bool Delete(int id)
        {
            using (var conn = new SqlConnection(_connectionString))
            using (var cmd = new SqlCommand("DELETE FROM dbo.Products WHERE Id = @Id;", conn))
            {
                cmd.Parameters.Add("@Id", SqlDbType.Int).Value = id;
                conn.Open();
                return cmd.ExecuteNonQuery() > 0;
            }
        }

        private static Product MapProduct(SqlDataReader reader)
        {
            return new Product
            {
                Id = reader.GetInt32(0),
                Name = reader.GetString(1),
                Category = reader.GetString(2),
                Price = reader.GetDecimal(3),
                CreatedAt = reader.GetDateTime(4)
            };
        }
    }
}
