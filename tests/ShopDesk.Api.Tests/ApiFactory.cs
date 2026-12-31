using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ShopDesk.Api.Contracts;
using ShopDesk.Api.Data;

namespace ShopDesk.Api.Tests;

/// <summary>
/// Boots the real API pipeline against a private in-memory SQLite database, so every
/// test exercises the same middleware, auth and EF configuration as production.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<AppDbContext>();

            if (_connection.State != System.Data.ConnectionState.Open)
            {
                _connection.Open();
            }

            services.AddDbContext<AppDbContext>(options => options.UseSqlite(_connection));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }
}

internal static class TestSupport
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    internal static string NewSku() => "T" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();

    internal static async Task<HttpClient> AsAdminAsync(this ApiFactory factory) =>
        await factory.AuthenticatedAsync(DbSeeder.AdminEmail, DbSeeder.AdminPassword);

    internal static async Task<HttpClient> AsStaffAsync(this ApiFactory factory) =>
        await factory.AuthenticatedAsync(DbSeeder.StaffEmail, DbSeeder.StaffPassword);

    internal static async Task<HttpClient> AsViewerAsync(this ApiFactory factory) =>
        await factory.AuthenticatedAsync(DbSeeder.ViewerEmail, DbSeeder.ViewerPassword);

    internal static async Task<HttpClient> AuthenticatedAsync(this ApiFactory factory, string email, string password)
    {
        var client = factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest { Email = email, Password = password });
        response.EnsureSuccessStatusCode();

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(Json);
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", auth!.Token);
        return client;
    }

    internal static async Task<ProductResponse> CreateProductAsync(
        this HttpClient client,
        decimal price = 25.50m,
        int stock = 10,
        int lowStockThreshold = 2,
        string? category = "Test")
    {
        var response = await client.PostAsJsonAsync("/api/products", new CreateProductRequest
        {
            Sku = NewSku(),
            Name = "Test product",
            Category = category,
            Price = price,
            StockQuantity = stock,
            LowStockThreshold = lowStockThreshold
        });

        response.EnsureSuccessStatusCode();
        var product = await response.Content.ReadFromJsonAsync<ProductResponse>(Json);
        return product!;
    }
}
