using System.ComponentModel.DataAnnotations;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Contracts;

public class CreateProductRequest
{
    [Required, MinLength(2), MaxLength(64)]
    [RegularExpression(@"^[A-Za-z0-9\-_]+$", ErrorMessage = "SKU may only contain letters, digits, dashes and underscores.")]
    public string Sku { get; set; } = string.Empty;

    [Required, MinLength(2), MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(80)]
    public string? Category { get; set; }

    [Range(0.01, 1_000_000, ErrorMessage = "Price must be greater than zero.")]
    public decimal Price { get; set; }

    [Range(0, 1_000_000)]
    public int StockQuantity { get; set; }

    [Range(0, 100_000)]
    public int LowStockThreshold { get; set; } = 5;
}

public class UpdateProductRequest
{
    [Required, MinLength(2), MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(80)]
    public string? Category { get; set; }

    [Range(0.01, 1_000_000, ErrorMessage = "Price must be greater than zero.")]
    public decimal Price { get; set; }

    [Range(0, 1_000_000)]
    public int StockQuantity { get; set; }

    [Range(0, 100_000)]
    public int LowStockThreshold { get; set; } = 5;

    // Activation is deliberately not part of a normal update: taking a product off the
    // shelf is an admin decision with its own endpoints (POST /activate, /deactivate),
    // not a field any editor can flip while renaming a product.
}

public record ProductResponse(
    Guid Id,
    string Sku,
    string Name,
    string? Category,
    decimal Price,
    int StockQuantity,
    int LowStockThreshold,
    bool IsActive,
    bool IsLowStock,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static ProductResponse From(Product product) => new(
        product.Id,
        product.Sku,
        product.Name,
        product.Category,
        product.Price,
        product.StockQuantity,
        product.LowStockThreshold,
        product.IsActive,
        product.StockQuantity <= product.LowStockThreshold,
        product.CreatedAt,
        product.UpdatedAt);
}

public record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int TotalCount)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
}
