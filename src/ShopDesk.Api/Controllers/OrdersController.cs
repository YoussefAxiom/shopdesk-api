using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Api.Contracts;
using ShopDesk.Api.Data;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Controllers;

[ApiController]
[Route("api/orders")]
[Authorize]
public class OrdersController : ControllerBase
{
    private readonly AppDbContext _db;

    public OrdersController(AppDbContext db) => _db = db;

    /// <summary>Lists orders, newest first, with an optional status filter.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<OrderResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PagedResult<OrderResponse>>> List(
        [FromQuery] string? status,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 100);

        var query = _db.Orders.AsNoTracking().Include(o => o.Items).AsQueryable();

        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<OrderStatus>(status, ignoreCase: true, out var parsed))
            {
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown order status",
                    detail: $"Status must be one of: {string.Join(", ", Enum.GetNames<OrderStatus>())}.");
            }

            query = query.Where(o => o.Status == parsed);
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(o => o.CreatedAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        return Ok(new PagedResult<OrderResponse>(
            items.Select(OrderResponse.From).ToList(), page, pageSize, total));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OrderResponse>> GetById(Guid id, CancellationToken ct)
    {
        var order = await _db.Orders.AsNoTracking().Include(o => o.Items)
            .SingleOrDefaultAsync(o => o.Id == id, ct);

        return order is null ? NotFound() : Ok(OrderResponse.From(order));
    }

    /// <summary>
    /// Creates an order: validates stock, snapshots the price of every line,
    /// decrements inventory and stores the computed total.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = "WriteAccess")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<OrderResponse>> Create(CreateOrderRequest request, CancellationToken ct)
    {
        // Duplicate lines for the same product are merged so stock is checked once.
        var requested = request.Items
            .GroupBy(i => i.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(x => x.Quantity) })
            .ToList();

        var productIds = requested.Select(r => r.ProductId).ToList();
        var products = await _db.Products.Where(p => productIds.Contains(p.Id)).ToListAsync(ct);

        var missing = productIds.Except(products.Select(p => p.Id)).ToList();
        if (missing.Count > 0)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown product",
                detail: $"These product ids do not exist: {string.Join(", ", missing)}.");
        }

        foreach (var line in requested)
        {
            var product = products.Single(p => p.Id == line.ProductId);
            if (!product.IsActive)
            {
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Inactive product",
                    detail: $"Product {product.Sku} is no longer available.");
            }

            if (product.StockQuantity < line.Quantity)
            {
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Insufficient stock",
                    detail: $"Only {product.StockQuantity} unit(s) of {product.Sku} are in stock, {line.Quantity} requested.");
            }
        }

        // Stock is decremented with a single conditional UPDATE inside a transaction,
        // so two cashiers selling the last unit cannot both succeed.
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        foreach (var line in requested)
        {
            var affected = await _db.Products
                .Where(p => p.Id == line.ProductId && p.IsActive && p.StockQuantity >= line.Quantity)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(p => p.StockQuantity, p => p.StockQuantity - line.Quantity), ct);

            if (affected == 0)
            {
                await transaction.RollbackAsync(ct);
                return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Insufficient stock",
                    detail: $"Stock for product {line.ProductId} changed while the order was being created. Refresh and try again.");
            }
        }

        var now = DateTimeOffset.UtcNow;
        var order = new Order
        {
            OrderNumber = await NextOrderNumberAsync(now, ct),
            CustomerName = request.CustomerName.Trim(),
            CustomerPhone = request.CustomerPhone.Trim(),
            Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
            Status = OrderStatus.Pending,
            CreatedAt = now,
            UpdatedAt = now
        };

        foreach (var line in requested)
        {
            var product = products.Single(p => p.Id == line.ProductId);

            order.Items.Add(new OrderItem
            {
                ProductId = product.Id,
                ProductName = product.Name,
                UnitPrice = product.Price,
                Quantity = line.Quantity
            });
        }

        order.Total = order.Items.Sum(i => i.LineTotal);

        _db.Orders.Add(order);
        await _db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return CreatedAtAction(nameof(GetById), new { id = order.Id }, OrderResponse.From(order));
    }

    /// <summary>
    /// Moves an order through its lifecycle. Only the transitions in
    /// <see cref="OrderStatusTransitions"/> are accepted; cancelling puts the stock back.
    /// </summary>
    [HttpPatch("{id:guid}/status")]
    [Authorize(Policy = "WriteAccess")]
    [ProducesResponseType(typeof(OrderResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OrderResponse>> ChangeStatus(Guid id, ChangeOrderStatusRequest request, CancellationToken ct)
    {
        if (!Enum.TryParse<OrderStatus>(request.Status, ignoreCase: true, out var target))
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unknown order status",
                detail: $"Status must be one of: {string.Join(", ", Enum.GetNames<OrderStatus>())}.");
        }

        var order = await _db.Orders.AsNoTracking().Include(o => o.Items).SingleOrDefaultAsync(o => o.Id == id, ct);
        if (order is null)
        {
            return NotFound();
        }

        if (!OrderStatusTransitions.CanTransition(order.Status, target))
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Invalid status transition",
                detail: $"An order cannot move from {order.Status} to {target}. Allowed next states: {(OrderStatusTransitions.NextStates(order.Status).Count == 0 ? "none" : string.Join(", ", OrderStatusTransitions.NextStates(order.Status)))}.");
        }

        var from = order.Status;
        var now = DateTimeOffset.UtcNow;

        // Same shape as order creation: the move is a single conditional UPDATE, so the
        // request that finds the order in the status it just read is the only one that
        // wins. Two concurrent cancellations therefore return the stock to the shelf
        // once, and the loser gets 409 instead of a second refund.
        await using var transaction = await _db.Database.BeginTransactionAsync(ct);

        var moved = await _db.Orders
            .Where(o => o.Id == id && o.Status == from)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(o => o.Status, target)
                .SetProperty(o => o.UpdatedAt, now), ct);

        if (moved == 0)
        {
            await transaction.RollbackAsync(ct);
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "Order changed",
                detail: $"Order {order.OrderNumber} was updated by another request. Refresh and try again.");
        }

        if (target == OrderStatus.Cancelled)
        {
            foreach (var item in order.Items)
            {
                await _db.Products
                    .Where(p => p.Id == item.ProductId)
                    .ExecuteUpdateAsync(setters => setters
                        .SetProperty(p => p.StockQuantity, p => p.StockQuantity + item.Quantity)
                        .SetProperty(p => p.UpdatedAt, now), ct);
            }
        }

        await transaction.CommitAsync(ct);

        var updated = await _db.Orders.AsNoTracking().Include(o => o.Items).SingleAsync(o => o.Id == id, ct);
        return Ok(OrderResponse.From(updated));
    }

    private Task<string> NextOrderNumberAsync(DateTimeOffset now, CancellationToken ct)
    {
        // Counting rows raced with concurrent inserts and could collide on the unique
        // index. A random suffix is collision-safe without a sequence table.
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        return Task.FromResult($"ORD-{now:yyyyMMdd}-{suffix}");
    }
}
