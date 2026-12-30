using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using ShopDesk.Api.Contracts;

namespace ShopDesk.Api.Tests;

/// <summary>A deployment with self-registration switched off, as production runs.</summary>
public sealed class RegistrationDisabledFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Auth:AllowSelfRegistration"] = "false" }));
    }
}

public class HardeningTests
{
    [Fact]
    public async Task Self_registration_is_refused_when_disabled()
    {
        await using var factory = new RegistrationDisabledFactory();
        var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = $"closed-{Guid.NewGuid():N}@example.com",
            FullName = "Should Not Exist",
            Password = "Passw0rd!"
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Order_numbers_are_unique_across_rapid_creations()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 5m, stock: 50);

        var numbers = new List<string>();
        for (var i = 0; i < 5; i++)
        {
            var response = await client.PostAsJsonAsync("/api/orders", new CreateOrderRequest
            {
                CustomerName = "Race Test",
                CustomerPhone = "01000000000",
                Items = new List<CreateOrderItem> { new() { ProductId = product.Id, Quantity = 1 } }
            });
            response.EnsureSuccessStatusCode();
            var order = await response.Content.ReadFromJsonAsync<OrderResponse>(TestSupport.Json);
            numbers.Add(order!.OrderNumber);
        }

        Assert.Equal(numbers.Count, numbers.Distinct().Count());
    }

    [Fact]
    public async Task Concurrent_orders_for_the_last_unit_do_not_oversell()
    {
        await using var factory = new ApiFactory();
        var client = await factory.AsStaffAsync();
        var product = await client.CreateProductAsync(price: 9m, stock: 1);

        var attempts = Enumerable.Range(0, 4).Select(_ => client.PostAsJsonAsync("/api/orders", new CreateOrderRequest
        {
            CustomerName = "Two Cashiers",
            CustomerPhone = "01000000001",
            Items = new List<CreateOrderItem> { new() { ProductId = product.Id, Quantity = 1 } }
        })).ToArray();

        var responses = await Task.WhenAll(attempts);
        var created = responses.Count(r => r.StatusCode == HttpStatusCode.Created);

        Assert.Equal(1, created);

        var refreshed = await client.GetFromJsonAsync<ProductResponse>($"/api/products/{product.Id}", TestSupport.Json);
        Assert.Equal(0, refreshed!.StockQuantity);
    }
}
