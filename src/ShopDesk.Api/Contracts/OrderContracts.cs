using System.ComponentModel.DataAnnotations;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Contracts;

public class CreateOrderRequest
{
    [Required, MinLength(2), MaxLength(200)]
    public string CustomerName { get; set; } = string.Empty;

    [Required, MinLength(6), MaxLength(32)]
    public string CustomerPhone { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Notes { get; set; }

    [Required, MinLength(1, ErrorMessage = "An order needs at least one item.")]
    public List<CreateOrderItem> Items { get; set; } = new();
}

public class CreateOrderItem
{
    [Required]
    public Guid ProductId { get; set; }

    [Range(1, 10_000)]
    public int Quantity { get; set; }
}

public class ChangeOrderStatusRequest
{
    [Required]
    public string Status { get; set; } = string.Empty;
}

public record OrderItemResponse(Guid ProductId, string ProductName, decimal UnitPrice, int Quantity, decimal LineTotal)
{
    public static OrderItemResponse From(OrderItem item) =>
        new(item.ProductId, item.ProductName, item.UnitPrice, item.Quantity, item.LineTotal);
}

public record OrderResponse(
    Guid Id,
    string OrderNumber,
    string CustomerName,
    string CustomerPhone,
    string? Notes,
    OrderStatus Status,
    decimal Total,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<OrderItemResponse> Items,
    IReadOnlyList<OrderStatus> NextAllowedStatuses)
{
    public static OrderResponse From(Order order) => new(
        order.Id,
        order.OrderNumber,
        order.CustomerName,
        order.CustomerPhone,
        order.Notes,
        order.Status,
        order.Total,
        order.CreatedAt,
        order.UpdatedAt,
        order.Items.Select(OrderItemResponse.From).ToList(),
        OrderStatusTransitions.NextStates(order.Status));
}
