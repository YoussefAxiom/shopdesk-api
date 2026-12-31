using System.Net;
using System.Net.Http.Json;
using ShopDesk.Api.Contracts;

namespace ShopDesk.Api.Tests;

public class ProductsTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public ProductsTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Create_returns_201_and_the_product_is_listed()
    {
        var client = await _factory.AsStaffAsync();
        var sku = TestSupport.NewSku();

        var response = await client.PostAsJsonAsync("/api/products", new CreateProductRequest
        {
            Sku = sku,
            Name = "Olive Oil 500ml",
            Category = "Groceries",
            Price = 189.99m,
            StockQuantity = 7,
            LowStockThreshold = 3
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var created = await response.Content.ReadFromJsonAsync<ProductResponse>(TestSupport.Json);
        Assert.NotNull(created);
        Assert.Equal(sku, created!.Sku);
        Assert.Equal(189.99m, created.Price);
        Assert.False(created.IsLowStock);

        var page = await client.GetFromJsonAsync<PagedResult<ProductResponse>>($"/api/products?search={sku}", TestSupport.Json);
        Assert.Single(page!.Items);
        Assert.Equal(created.Id, page.Items[0].Id);
    }

    [Fact]
    public async Task Create_with_a_negative_price_returns_400()
    {
        var client = await _factory.AsStaffAsync();

        var response = await client.PostAsJsonAsync("/api/products", new CreateProductRequest
        {
            Sku = TestSupport.NewSku(),
            Name = "Broken product",
            Price = -5m,
            StockQuantity = 1
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Create_with_a_duplicate_sku_returns_409()
    {
        var client = await _factory.AsStaffAsync();
        var sku = TestSupport.NewSku();

        var request = new CreateProductRequest
        {
            Sku = sku,
            Name = "First",
            Price = 10m,
            StockQuantity = 1
        };

        var first = await client.PostAsJsonAsync("/api/products", request);
        var second = await client.PostAsJsonAsync("/api/products", request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Update_changes_the_editable_fields()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 10m, stock: 5);

        var response = await client.PutAsJsonAsync($"/api/products/{product.Id}", new UpdateProductRequest
        {
            Name = "Renamed product",
            Category = "Household",
            Price = 12.75m,
            StockQuantity = 2,
            LowStockThreshold = 3
        });

        response.EnsureSuccessStatusCode();
        var updated = await response.Content.ReadFromJsonAsync<ProductResponse>(TestSupport.Json);

        Assert.Equal("Renamed product", updated!.Name);
        Assert.Equal("Household", updated.Category);
        Assert.Equal(12.75m, updated.Price);
        Assert.True(updated.IsLowStock);
    }

    [Fact]
    public async Task Low_stock_endpoint_returns_only_products_at_or_below_threshold()
    {
        var client = await _factory.AsStaffAsync();
        var low = await client.CreateProductAsync(price: 5m, stock: 1, lowStockThreshold: 4);
        var healthy = await client.CreateProductAsync(price: 5m, stock: 90, lowStockThreshold: 4);

        var items = await client.GetFromJsonAsync<List<ProductResponse>>("/api/products/low-stock", TestSupport.Json);

        Assert.Contains(items!, p => p.Id == low.Id);
        Assert.DoesNotContain(items!, p => p.Id == healthy.Id);
    }

    [Fact]
    public async Task Update_cannot_change_the_activation_state()
    {
        var staff = await _factory.AsStaffAsync();
        var product = await staff.CreateProductAsync();

        // A stale or hand-written client may still send IsActive; it must be ignored.
        var response = await staff.PutAsJsonAsync($"/api/products/{product.Id}", new
        {
            Name = "Renamed while active",
            Category = "Test",
            Price = 11m,
            StockQuantity = 4,
            LowStockThreshold = 2,
            IsActive = false
        });

        response.EnsureSuccessStatusCode();
        var updated = await response.Content.ReadFromJsonAsync<ProductResponse>(TestSupport.Json);
        Assert.True(updated!.IsActive);
    }

    [Fact]
    public async Task Admin_can_reactivate_a_deactivated_product()
    {
        var admin = await _factory.AsAdminAsync();
        var product = await admin.CreateProductAsync();

        var deactivated = await admin.PostAsync($"/api/products/{product.Id}/deactivate", null);
        deactivated.EnsureSuccessStatusCode();
        var afterDeactivate = await deactivated.Content.ReadFromJsonAsync<ProductResponse>(TestSupport.Json);
        Assert.False(afterDeactivate!.IsActive);

        var reactivated = await admin.PostAsync($"/api/products/{product.Id}/activate", null);
        reactivated.EnsureSuccessStatusCode();
        var afterActivate = await reactivated.Content.ReadFromJsonAsync<ProductResponse>(TestSupport.Json);
        Assert.True(afterActivate!.IsActive);
    }

    [Fact]
    public async Task Staff_cannot_change_the_activation_state_through_the_admin_endpoints()
    {
        var staff = await _factory.AsStaffAsync();
        var product = await staff.CreateProductAsync();

        var response = await staff.PostAsync($"/api/products/{product.Id}/deactivate", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_read_only_viewer_can_read_but_cannot_write()
    {
        var admin = await _factory.AsAdminAsync();
        var product = await admin.CreateProductAsync(price: 15m, stock: 6);

        var viewer = await _factory.AsViewerAsync();

        var list = await viewer.GetAsync("/api/products");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);

        var create = await viewer.PostAsJsonAsync("/api/products", new CreateProductRequest
        {
            Sku = TestSupport.NewSku(),
            Name = "Viewer product",
            Price = 5m,
            StockQuantity = 1
        });
        Assert.Equal(HttpStatusCode.Forbidden, create.StatusCode);

        var update = await viewer.PutAsJsonAsync($"/api/products/{product.Id}", new UpdateProductRequest
        {
            Name = "Viewer renamed",
            Price = 16m,
            StockQuantity = 6
        });
        Assert.Equal(HttpStatusCode.Forbidden, update.StatusCode);

        var deactivate = await viewer.DeleteAsync($"/api/products/{product.Id}");
        Assert.Equal(HttpStatusCode.Forbidden, deactivate.StatusCode);

        var order = await viewer.PostAsJsonAsync("/api/orders", new CreateOrderRequest
        {
            CustomerName = "Viewer",
            CustomerPhone = "01000000000",
            Items = new List<CreateOrderItem> { new() { ProductId = product.Id, Quantity = 1 } }
        });
        Assert.Equal(HttpStatusCode.Forbidden, order.StatusCode);

        // The stock is untouched by every refused call above.
        var refreshed = await admin.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}", TestSupport.Json);
        Assert.Equal(6, refreshed!.StockQuantity);
    }

    [Fact]
    public async Task Staff_cannot_delete_a_product()
    {
        var client = await _factory.AsStaffAsync();
        var product = await client.CreateProductAsync();

        var response = await client.DeleteAsync($"/api/products/{product.Id}");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Admin_can_deactivate_a_product_and_it_disappears_from_the_default_list()
    {
        var admin = await _factory.AsAdminAsync();
        var product = await admin.CreateProductAsync();

        var response = await admin.DeleteAsync($"/api/products/{product.Id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var page = await admin.GetFromJsonAsync<PagedResult<ProductResponse>>($"/api/products?search={product.Sku}", TestSupport.Json);
        Assert.Empty(page!.Items);

        var withInactive = await admin.GetFromJsonAsync<PagedResult<ProductResponse>>(
            $"/api/products?search={product.Sku}&includeInactive=true", TestSupport.Json);
        Assert.False(withInactive!.Items.Single().IsActive);
    }
}
