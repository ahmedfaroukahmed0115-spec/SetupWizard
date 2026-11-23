using System;
using System.Collections.Generic;
using System.Configuration;
using System.Globalization;
using System.Linq;
using SampleNet48App.Data;
using SampleNet48App.Models;

namespace SampleNet48App
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            Console.WriteLine("==============================================");
            Console.WriteLine("  .NET Framework 4.8 + Local SQL Server App   ");
            Console.WriteLine("==============================================");

            string connectionString = ConfigurationManager.ConnectionStrings["DefaultConnection"]?.ConnectionString;
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                Console.Error.WriteLine("ERROR: Missing 'DefaultConnection' in App.config.");
                return 1;
            }

            var repo = new ProductRepository(connectionString);
            Console.WriteLine($"Target: {repo.GetServerAndDatabaseInfo()}");

            try
            {
                Console.Write("Initializing local database and schema... ");
                repo.EnsureDatabaseAndSchema();
                Console.WriteLine("OK");

                string serverInfo = repo.TestConnection();
                Console.WriteLine($"Connected: {serverInfo}");
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("FAILED");
                Console.Error.WriteLine($"Database connection error: {ex.Message}");
                return 1;
            }

            bool runDemo = args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
            if (runDemo)
            {
                RunDemo(repo);
                return 0;
            }

            RunInteractiveMenu(repo);
            return 0;
        }

        private static void RunDemo(ProductRepository repo)
        {
            Console.WriteLine("\n--- Running Automated CRUD Demo ---");

            var sample = new Product
            {
                Name = "Sample Mechanical Keyboard",
                Category = "Hardware",
                Price = 89.99m
            };

            int id = repo.Create(sample);
            Console.WriteLine($"[CREATE] Inserted Product Id={id}: {sample.Name} (${sample.Price:F2})");

            var fetched = repo.GetById(id);
            Console.WriteLine($"[READ]   Fetched Id={fetched.Id}: {fetched.Name} | {fetched.Category} | ${fetched.Price:F2} | UTC {fetched.CreatedAt:yyyy-MM-dd HH:mm:ss}");

            fetched.Price = 79.50m;
            fetched.Name = "Sample Mechanical Keyboard (On Sale)";
            bool updated = repo.Update(fetched);
            Console.WriteLine($"[UPDATE] Updated Id={id}: {updated} -> {fetched.Name} (${fetched.Price:F2})");

            PrintProducts(repo.GetAll());

            bool deleted = repo.Delete(id);
            Console.WriteLine($"[DELETE] Deleted Id={id}: {deleted}");
            Console.WriteLine("--- Demo Completed Successfully ---");
        }

        private static void RunInteractiveMenu(ProductRepository repo)
        {
            while (true)
            {
                Console.WriteLine("\nMenu:");
                Console.WriteLine("  1. List all products");
                Console.WriteLine("  2. Add a product");
                Console.WriteLine("  3. Update a product");
                Console.WriteLine("  4. Delete a product");
                Console.WriteLine("  5. Seed sample data");
                Console.WriteLine("  0. Exit");
                Console.Write("Select an option: ");

                string choice = Console.ReadLine()?.Trim();
                switch (choice)
                {
                    case "1":
                        PrintProducts(repo.GetAll());
                        break;
                    case "2":
                        AddProduct(repo);
                        break;
                    case "3":
                        UpdateProduct(repo);
                        break;
                    case "4":
                        DeleteProduct(repo);
                        break;
                    case "5":
                        SeedSampleData(repo);
                        break;
                    case "0":
                        Console.WriteLine("Goodbye!");
                        return;
                    default:
                        Console.WriteLine("Invalid option. Please choose 0-5.");
                        break;
                }
            }
        }

        private static void PrintProducts(List<Product> products)
        {
            Console.WriteLine();
            if (products.Count == 0)
            {
                Console.WriteLine("No products found in dbo.Products.");
                return;
            }

            Console.WriteLine($"{"ID",-5} {"Name",-38} {"Category",-16} {"Price",10} {"Created (UTC)",20}");
            Console.WriteLine(new string('-', 93));
            foreach (var p in products)
            {
                Console.WriteLine($"{p.Id,-5} {p.Name,-38} {p.Category,-16} {p.Price,10:C2} {p.CreatedAt,20:yyyy-MM-dd HH:mm:ss}");
            }
        }

        private static void AddProduct(ProductRepository repo)
        {
            Console.Write("Name: ");
            string name = Console.ReadLine()?.Trim();
            Console.Write("Category: ");
            string category = Console.ReadLine()?.Trim();
            Console.Write("Price: ");
            string priceInput = Console.ReadLine()?.Trim();

            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(category) ||
                !decimal.TryParse(priceInput, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal price))
            {
                Console.WriteLine("Invalid input. Product not added.");
                return;
            }

            int id = repo.Create(new Product { Name = name, Category = category, Price = price });
            Console.WriteLine($"Created product with Id={id}.");
        }

        private static void UpdateProduct(ProductRepository repo)
        {
            Console.Write("Product ID to update: ");
            if (!int.TryParse(Console.ReadLine()?.Trim(), out int id))
            {
                Console.WriteLine("Invalid ID.");
                return;
            }

            var existing = repo.GetById(id);
            if (existing == null)
            {
                Console.WriteLine($"Product with Id={id} not found.");
                return;
            }

            Console.Write($"New Name (leave blank to keep '{existing.Name}'): ");
            string name = Console.ReadLine()?.Trim();
            if (!string.IsNullOrWhiteSpace(name)) existing.Name = name;

            Console.Write($"New Category (leave blank to keep '{existing.Category}'): ");
            string category = Console.ReadLine()?.Trim();
            if (!string.IsNullOrWhiteSpace(category)) existing.Category = category;

            Console.Write($"New Price (leave blank to keep '{existing.Price:F2}'): ");
            string priceInput = Console.ReadLine()?.Trim();
            if (!string.IsNullOrWhiteSpace(priceInput))
            {
                if (!decimal.TryParse(priceInput, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal price))
                {
                    Console.WriteLine("Invalid price.");
                    return;
                }
                existing.Price = price;
            }

            Console.WriteLine(repo.Update(existing) ? "Product updated." : "Update failed.");
        }

        private static void DeleteProduct(ProductRepository repo)
        {
            Console.Write("Product ID to delete: ");
            if (!int.TryParse(Console.ReadLine()?.Trim(), out int id))
            {
                Console.WriteLine("Invalid ID.");
                return;
            }

            Console.WriteLine(repo.Delete(id) ? $"Deleted product Id={id}." : $"Product Id={id} not found.");
        }

        private static void SeedSampleData(ProductRepository repo)
        {
            var items = new[]
            {
                new Product { Name = "Wireless Mouse", Category = "Peripherals", Price = 29.99m },
                new Product { Name = "USB-C Hub", Category = "Accessories", Price = 45.00m },
                new Product { Name = "27-inch Monitor", Category = "Displays", Price = 279.95m }
            };

            foreach (var item in items)
            {
                repo.Create(item);
            }

            Console.WriteLine($"Seeded {items.Length} sample products.");
        }
    }
}
