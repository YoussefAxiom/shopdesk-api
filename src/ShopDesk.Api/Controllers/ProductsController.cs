using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Api.Contracts;
using ShopDesk.Api.Data;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Controllers;

[ApiController]
[Route("api/products")]
[Authorize]
public class ProductsController : ControllerBase
{
    private readonly AppDbContext _db;

    public ProductsController(AppDbContext db) => _db = db;

    /// <summary>Lists products with optional search, category, low-stock filter and paging.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<ProductResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<ProductResponse>>> List(
        [FromQuery] string? search,
        [FromQuery] string? category,
        [FromQuery] bool? lowStock,
        [FromQuery] bool includeInactive = false,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.Products.AsNoTracking().AsQueryable();

        if (!includeInactive)
        {
            query = query.Where(p => p.IsActive);
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLowerInvariant();
            query = query.Where(p => p.Name.ToLower().Contains(term) || p.Sku.ToLower().Contains(term));
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var wanted = category.Trim().ToLowerInvariant();
            query = query.Where(p => p.Category != null && p.Category.ToLower() == wanted);
        }

        if (lowStock == true)
        {
            query = query.Where(p => p.StockQuantity <= p.LowStockThreshold);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderBy(p => p.Name)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Ok(new PagedResult<ProductResponse>(
            items.Select(ProductResponse.From).ToList(), page, pageSize, total));
    }

    /// <summary>Returns every active product at or below its low-stock threshold.</summary>
    [HttpGet("low-stock")]
    [ProducesResponseType(typeof(IReadOnlyList<ProductResponse>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ProductResponse>>> LowStock(CancellationToken ct)
    {
        var products = await _db.Products.AsNoTracking()
            .Where(p => p.IsActive && p.StockQuantity <= p.LowStockThreshold)
            .OrderBy(p => p.StockQuantity)
            .ToListAsync(ct);

        return Ok(products.Select(ProductResponse.From).ToList());
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ProductResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductResponse>> GetById(Guid id, CancellationToken ct)
    {
        var product = await _db.Products.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct);
        return product is null ? NotFound() : Ok(ProductResponse.From(product));
    }

    /// <summary>Creates a product. SKUs are unique across the catalogue.</summary>
    [HttpPost]
    [Authorize(Policy = "WriteAccess")]
    [ProducesResponseType(typeof(ProductResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ProductResponse>> Create(CreateProductRequest request, CancellationToken ct)
    {
        var sku = request.Sku.Trim().ToUpperInvariant();

        if (await _db.Products.AnyAsync(p => p.Sku == sku, ct))
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Duplicate SKU",
                detail: $"A product with SKU {sku} already exists.");
        }

        var product = new Product
        {
            Sku = sku,
            Name = request.Name.Trim(),
            Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim(),
            Price = decimal.Round(request.Price, 2),
            StockQuantity = request.StockQuantity,
            LowStockThreshold = request.LowStockThreshold
        };

        _db.Products.Add(product);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two requests can pass the AnyAsync check at the same instant. The unique
            // index on Sku is what really decides, so the loser answers 409 as well
            // instead of leaking a 500 to the caller.
            _db.Entry(product).State = EntityState.Detached;
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Duplicate SKU",
                detail: $"A product with SKU {sku} already exists.");
        }

        return CreatedAtAction(nameof(GetById), new { id = product.Id }, ProductResponse.From(product));
    }

    /// <summary>
    /// Replaces the editable fields of a product. The SKU cannot change, and neither
    /// can the activation state: that has its own admin-only endpoints.
    /// </summary>
    [HttpPut("{id:guid}")]
    [Authorize(Policy = "WriteAccess")]
    [ProducesResponseType(typeof(ProductResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProductResponse>> Update(Guid id, UpdateProductRequest request, CancellationToken ct)
    {
        var product = await _db.Products.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return NotFound();
        }

        product.Name = request.Name.Trim();
        product.Category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        product.Price = decimal.Round(request.Price, 2);
        product.StockQuantity = request.StockQuantity;
        product.LowStockThreshold = request.LowStockThreshold;
        product.UpdatedAt = DateTimeOffset.UtcNow;

        await _db.SaveChangesAsync(ct);
        return Ok(ProductResponse.From(product));
    }

    /// <summary>
    /// Deactivates a product (soft delete). Order history keeps its snapshot of the
    /// product name and price, so deleting rows would only damage past invoices.
    /// </summary>
    [HttpDelete("{id:guid}")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken ct)
    {
        var product = await _db.Products.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return NotFound();
        }

        product.IsActive = false;
        product.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);

        return NoContent();
    }

    /// <summary>Puts a deactivated product back on the shelf. Admin only.</summary>
    [HttpPost("{id:guid}/activate")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProductResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<ProductResponse>> Activate(Guid id, CancellationToken ct) =>
        SetActiveAsync(id, isActive: true, ct);

    /// <summary>Takes a product off the shelf without deleting it. Admin only.</summary>
    [HttpPost("{id:guid}/deactivate")]
    [Authorize(Policy = "AdminOnly")]
    [ProducesResponseType(typeof(ProductResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<ActionResult<ProductResponse>> Deactivate(Guid id, CancellationToken ct) =>
        SetActiveAsync(id, isActive: false, ct);

    private async Task<ActionResult<ProductResponse>> SetActiveAsync(Guid id, bool isActive, CancellationToken ct)
    {
        var product = await _db.Products.SingleOrDefaultAsync(p => p.Id == id, ct);
        if (product is null)
        {
            return NotFound();
        }

        if (product.IsActive != isActive)
        {
            product.IsActive = isActive;
            product.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return Ok(ProductResponse.From(product));
    }
}
