using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Api.Data;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Tests;

/// <summary>
/// What a deployment is allowed to seed is a security boundary, so it is tested
/// directly rather than trusted: a public demo may never hold a write account.
/// </summary>
public class SeedingTests
{
    private static async Task<AppDbContext> NewDatabaseAsync()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options;
        var db = new AppDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }

    [Fact]
    public async Task Development_seeding_creates_write_accounts_and_the_catalogue()
    {
        await using var db = await NewDatabaseAsync();

        await DbSeeder.SeedAsync(db, SeedMode.Development);

        Assert.True(await db.Users.AnyAsync(u => u.Role == Roles.Admin));
        Assert.True(await db.Users.AnyAsync(u => u.Role == Roles.Staff));
        Assert.True(await db.Users.AnyAsync(u => u.Role == Roles.Viewer));
        Assert.True(await db.Products.AnyAsync());
    }

    [Fact]
    public async Task Public_demo_seeding_removes_every_write_account()
    {
        await using var db = await NewDatabaseAsync();

        // An instance that ran an older build already holds the documented demo admin.
        await DbSeeder.SeedAsync(db, SeedMode.Development);
        Assert.True(await db.Users.AnyAsync(u => u.Email == DbSeeder.AdminEmail));

        await DbSeeder.SeedAsync(db, SeedMode.PublicDemo);

        var users = await db.Users.ToListAsync();
        Assert.DoesNotContain(users, u => u.Role == Roles.Admin);
        Assert.DoesNotContain(users, u => u.Role == Roles.Staff);
        Assert.DoesNotContain(users, u => u.Email == DbSeeder.AdminEmail);
        var viewer = Assert.Single(users);
        Assert.Equal(Roles.Viewer, viewer.Role);
        Assert.Equal(DbSeeder.ViewerEmail, viewer.Email);
        Assert.True(await db.Products.AnyAsync());
    }

    [Fact]
    public async Task No_seeding_writes_nothing()
    {
        await using var db = await NewDatabaseAsync();

        await DbSeeder.SeedAsync(db, SeedMode.None);

        Assert.False(await db.Users.AnyAsync());
        Assert.False(await db.Products.AnyAsync());
    }
}
