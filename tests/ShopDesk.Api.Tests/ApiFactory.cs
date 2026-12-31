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
/// Boots the real API pipeline against a private SQLite database, so every test
/// exercises the same middleware, auth and EF configuration as production.
/// </summary>
/// <remarks>
/// The database is a real file in WAL mode rather than a shared in-memory connection.
/// Two requests that write at the same time need to serialise the way a deployed SQLite
/// database does - the second writer waits for the first, then sees its committed row -
/// and a single shared in-memory connection cannot do that: it answers "database is
/// locked" instead, which made the concurrency tests fail for a reason production never
/// has.
/// </remarks>
public class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"shopdesk-tests-{Guid.NewGuid():N}.db");

    private string ConnectionString => $"Data Source={_databasePath};Default Timeout=30";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");

        EnableWal();

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<AppDbContext>();

            services.AddDbContext<AppDbContext>(options => options.UseSqlite(ConnectionString));
        });
    }

    /// <summary>WAL is a property of the file, so it is set once before the app opens it.</summary>
    private void EnableWal()
    {
        using var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA journal_mode=WAL;";
        command.ExecuteNonQuery();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
        {
            return;
        }

        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            try
            {
                File.Delete(_databasePath + suffix);
            }
            catch (IOException)
            {
                // A leftover temp file is not worth failing a test run over.
            }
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
