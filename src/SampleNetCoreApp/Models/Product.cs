using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace SampleNetCoreApp.Models;

public class Product
{
    public int Id { get; set; }

    [Required]
    [MaxLength(150)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    [Column(TypeName = "decimal(18,2)")]
    [Range(0, 9999999.99)]
    public decimal Price { get; set; }

    public int StockQuantity { get; set; }

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
