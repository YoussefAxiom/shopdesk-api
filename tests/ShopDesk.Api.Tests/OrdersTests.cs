using System.Net;
using System.Net.Http.Json;
using ShopDesk.Api.Contracts;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Tests;

public class OrdersTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public OrdersTests(ApiFactory factory) => _factory = factory;

    private static CreateOrderRequest NewOrder(params (Guid productId, int quantity)[] lines) => new()
    {
        CustomerName = "Mona Hassan",
        CustomerPhone = "01012345678",
        Notes = "Deliver after 6pm",
        Items = lines.Select(l => new CreateOrderItem { ProductId = l.productId, Quantity = l.quantity }).ToList()
    };

    [Fact]
    public async Task Create_order_computes_the_total_and_decrements_stock()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 25.50m, stock: 10);

        var response = await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 3)));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var order = await response.Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);
        Assert.NotNull(order);
        Assert.Equal(76.50m, order!.Total);
        Assert.Equal(OrderStatus.Pending, order.Status);
        Assert.StartsWith("ORD-", order.OrderNumber);
        Assert.Single(order.Items);
        Assert.Equal(25.50m, order.Items[0].UnitPrice);

        var refreshed = await client.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}", TestSupport.Json);
        Assert.Equal(7, refreshed!.StockQuantity);
    }

    [Fact]
    public async Task Create_order_merges_duplicate_lines_before_checking_stock()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 10m, stock: 5);

        var request = NewOrder((product.Id, 2), (product.Id, 3));
        var response = await client.PostAsJsonAsync("/api/orders", request);

        response.EnsureSuccessStatusCode();
        var order = await response.Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);

        Assert.Single(order!.Items);
        Assert.Equal(5, order.Items[0].Quantity);
        Assert.Equal(50m, order.Total);
    }

    [Fact]
    public async Task Create_order_beyond_available_stock_returns_400_and_leaves_stock_untouched()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 10m, stock: 2);

        var response = await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 5)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);

        var refreshed = await client.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}", TestSupport.Json);
        Assert.Equal(2, refreshed!.StockQuantity);
    }

    [Fact]
    public async Task Create_order_for_an_unknown_product_returns_400()
    {
        var client = await _factory.AsStaffAsync();

        var response = await client.PostAsJsonAsync("/api/orders", NewOrder((Guid.NewGuid(), 1)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Cancelling_an_order_puts_the_stock_back()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 10m, stock: 4);

        var created = await (await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 3))))
            .Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);

        var response = await client.PatchAsJsonAsync($"/api/orders/{created!.Id}/status",
            new ChangeOrderStatusRequest { Status = "Cancelled" });

        response.EnsureSuccessStatusCode();
        var cancelled = await response.Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);
        Assert.Equal(OrderStatus.Cancelled, cancelled!.Status);

        var refreshed = await client.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}", TestSupport.Json);
        Assert.Equal(4, refreshed!.StockQuantity);
    }

    [Fact]
    public async Task Concurrent_cancellations_return_the_stock_to_the_shelf_once()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 10m, stock: 10);

        var created = await (await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 4))))
            .Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);

        var attempts = Enumerable.Range(0, 4).Select(_ => client.PatchAsJsonAsync(
            $"/api/orders/{created!.Id}/status", new ChangeOrderStatusRequest { Status = "Cancelled" })).ToArray();

        var responses = await Task.WhenAll(attempts);

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var refreshed = await client.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}", TestSupport.Json);
        Assert.Equal(10, refreshed!.StockQuantity);
    }

    [Fact]
    public async Task An_order_can_move_pending_to_paid_to_shipped()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync();
        var created = await (await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 1))))
            .Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);

        var paid = await client.PatchAsJsonAsync($"/api/orders/{created!.Id}/status", new ChangeOrderStatusRequest { Status = "Paid" });
        paid.EnsureSuccessStatusCode();
        var paidOrder = await paid.Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);
        Assert.Equal(OrderStatus.Paid, paidOrder!.Status);
        Assert.Contains(OrderStatus.Shipped, paidOrder.NextAllowedStatuses);

        var shipped = await client.PatchAsJsonAsync($"/api/orders/{created.Id}/status", new ChangeOrderStatusRequest { Status = "Shipped" });
        shipped.EnsureSuccessStatusCode();
        var shippedOrder = await shipped.Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);
        Assert.Equal(OrderStatus.Shipped, shippedOrder!.Status);
        Assert.Empty(shippedOrder.NextAllowedStatuses);
    }

    [Fact]
    public async Task Skipping_a_state_returns_409()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync();
        var created = await (await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 1))))
            .Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);

        var response = await client.PatchAsJsonAsync($"/api/orders/{created!.Id}/status",
            new ChangeOrderStatusRequest { Status = "Shipped" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task An_unknown_status_string_returns_400()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync();
        var created = await (await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 1))))
            .Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);

        var response = await client.PatchAsJsonAsync($"/api/orders/{created!.Id}/status",
            new ChangeOrderStatusRequest { Status = "Delivered" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task List_filters_by_status()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync();
        var created = await (await client.PostAsJsonAsync("/api/orders", NewOrder((product.Id, 1))))
            .Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);
        await client.PatchAsJsonAsync($"/api/orders/{created!.Id}/status", new ChangeOrderStatusRequest { Status = "Paid" });

        var paidPage = await client.GetFromJsonAsync<PagedResult<OrderResponse>>("/api/orders?status=Paid", TestSupport.Json);
        var cancelledPage = await client.GetFromJsonAsync<PagedResult<OrderResponse>>("/api/orders?status=Cancelled", TestSupport.Json);

        Assert.Contains(paidPage!.Items, o => o.Id == created.Id);
        Assert.DoesNotContain(cancelledPage!.Items, o => o.Id == created.Id);
    }
}
