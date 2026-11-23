using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SampleNetCoreApp.Data;
using SampleNetCoreApp.Models;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("Connection string 'DefaultConnection' not found in appsettings.json.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString, sqlOptions =>
        sqlOptions.EnableRetryOnFailure(maxRetryCount: 3, maxRetryDelay: TimeSpan.FromSeconds(5), errorNumbersToAdd: null)));

var app = builder.Build();

// Ensure database & schema exist and seed sample records on startup (non-fatal if DB is not yet configured)
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    try
    {
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (db.Database.EnsureCreated() || !db.Products.Any())
        {
            if (!db.Products.Any())
            {
                db.Products.AddRange(
                    new Product { Name = "Enterprise License", Description = "Annual server license", Price = 499.00m, StockQuantity = 50 },
                    new Product { Name = "Support Package", Description = "24/7 priority engineering support", Price = 199.00m, StockQuantity = 100 },
                    new Product { Name = "Cloud Backup Add-on", Description = "Automated daily SQL snapshots", Price = 49.99m, StockQuantity = 250 }
                );
                db.SaveChanges();
            }
        }
        logger.LogInformation("Database initialized successfully.");
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Could not initialize database on startup. Check ConnectionStrings:DefaultConnection in appsettings.json.");
    }
}

app.UseDefaultFiles();
app.UseStaticFiles();

// Database connectivity status endpoint
app.MapGet("/api/db-status", async (AppDbContext db, IConfiguration config) =>
{
    var rawConnStr = config.GetConnectionString("DefaultConnection") ?? string.Empty;
    string dataSource = "Unknown";
    string initialCatalog = "Unknown";

    try
    {
        var csb = new SqlConnectionStringBuilder(rawConnStr);
        dataSource = csb.DataSource;
        initialCatalog = csb.InitialCatalog;
    }
    catch
    {
        // Ignore malformed connection string parsing errors; CanConnectAsync will report details
    }

    try
    {
        await db.Database.EnsureCreatedAsync();
        bool canConnect = await db.Database.CanConnectAsync();
        int productCount = canConnect ? await db.Products.CountAsync() : 0;

        return Results.Ok(new
        {
            connected = canConnect,
            server = dataSource,
            database = initialCatalog,
            productCount,
            checkedAtUtc = DateTime.UtcNow,
            error = (string?)null
        });
    }
    catch (Exception ex)
    {
        return Results.Ok(new
        {
            connected = false,
            server = dataSource,
            database = initialCatalog,
            productCount = 0,
            checkedAtUtc = DateTime.UtcNow,
            error = ex.Message
        });
    }
});

// CRUD endpoints for Products
var productsApi = app.MapGroup("/api/products");

productsApi.MapGet("/", async (AppDbContext db) =>
{
    var products = await db.Products
        .OrderByDescending(p => p.Id)
        .ToListAsync();
    return Results.Ok(products);
});

productsApi.MapGet("/{id:int}", async (int id, AppDbContext db) =>
{
    var product = await db.Products.FindAsync(id);
    return product is not null ? Results.Ok(product) : Results.NotFound();
});

productsApi.MapPost("/", async (ProductRequest request, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(request.Name))
    {
        return Results.BadRequest(new { error = "Product name is required." });
    }

    var product = new Product
    {
        Name = request.Name.Trim(),
        Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
        Price = request.Price,
        StockQuantity = request.StockQuantity,
        CreatedAtUtc = DateTime.UtcNow
    };

    db.Products.Add(product);
    await db.SaveChangesAsync();

    return Results.Created($"/api/products/{product.Id}", product);
});

productsApi.MapPut("/{id:int}", async (int id, ProductRequest request, AppDbContext db) =>
{
    if (string.IsNullOrWhiteSpace(request.Name))
    {
        return Results.BadRequest(new { error = "Product name is required." });
    }

    var product = await db.Products.FindAsync(id);
    if (product is null)
    {
        return Results.NotFound();
    }

    product.Name = request.Name.Trim();
    product.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
    product.Price = request.Price;
    product.StockQuantity = request.StockQuantity;

    await db.SaveChangesAsync();
    return Results.Ok(product);
});

productsApi.MapDelete("/{id:int}", async (int id, AppDbContext db) =>
{
    var product = await db.Products.FindAsync(id);
    if (product is null)
    {
        return Results.NotFound();
    }

    db.Products.Remove(product);
    await db.SaveChangesAsync();
    return Results.NoContent();
});

app.Run();

public record ProductRequest(string Name, string? Description, decimal Price, int StockQuantity);
