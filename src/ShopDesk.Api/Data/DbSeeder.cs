using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Data;

/// <summary>What a deployment is allowed to seed.</summary>
public enum SeedMode
{
    /// <summary>Nothing is written.</summary>
    None = 0,

    /// <summary>Local development: write accounts and the sample catalogue.</summary>
    Development = 1,

    /// <summary>
    /// A deliberately public demo: one read-only viewer and the sample catalogue.
    /// No account created here can change data, and any demo write account left in
    /// the database by an older build is removed.
    /// </summary>
    PublicDemo = 2
}

/// <summary>
/// Seed data. Development gets a demo admin and staff account; a public demo gets a
/// read-only viewer only. Every password here is a demo credential and the accounts
/// it creates in a public demo cannot write.
/// </summary>
public static class DbSeeder
{
    public const string AdminEmail = "admin@shopdesk.local";
    public const string AdminPassword = "Admin#12345";
    public const string StaffEmail = "staff@shopdesk.local";
    public const string StaffPassword = "Staff#12345";
    public const string ViewerEmail = "viewer@shopdesk.local";
    public const string ViewerPassword = "Viewer#12345";

    public static async Task SeedAsync(AppDbContext db, SeedMode mode, CancellationToken cancellationToken = default)
    {
        if (mode == SeedMode.None)
        {
            return;
        }

        if (mode == SeedMode.PublicDemo)
        {
            await SeedPublicDemoAccountAsync(db, cancellationToken);
        }
        else
        {
            await SeedDevelopmentAccountsAsync(db, cancellationToken);
        }

        await SeedCatalogueAsync(db, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task SeedDevelopmentAccountsAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var hasher = new PasswordHasher<AppUser>();

        await EnsureAccountAsync(db, AdminEmail, "Shop Owner", Roles.Admin, AdminPassword, hasher, cancellationToken);
        await EnsureAccountAsync(db, StaffEmail, "Shop Assistant", Roles.Staff, StaffPassword, hasher, cancellationToken);
        await EnsureAccountAsync(db, ViewerEmail, "Demo Viewer (read-only)", Roles.Viewer, ViewerPassword, hasher, cancellationToken);
    }

    private static async Task SeedPublicDemoAccountAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        // A public deployment must never hold a write account, including one seeded by
        // an earlier build of this app. Removing them is what makes the old README
        // credentials useless on an instance that has already been running.
        var legacy = await db.Users
            .Where(u => u.Email == AdminEmail || u.Email == StaffEmail || u.Role == Roles.Admin || u.Role == Roles.Staff)
            .ToListAsync(cancellationToken);
        if (legacy.Count > 0)
        {
            db.Users.RemoveRange(legacy);
        }

        var hasher = new PasswordHasher<AppUser>();
        var viewer = await EnsureAccountAsync(db, ViewerEmail, "Demo Viewer (read-only)", Roles.Viewer, ViewerPassword, hasher, cancellationToken);
        viewer.Role = Roles.Viewer;
    }

    private static async Task<AppUser> EnsureAccountAsync(AppDbContext db, string email, string fullName,
        string role, string password, IPasswordHasher<AppUser> hasher, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, cancellationToken);
        if (user is not null)
        {
            return user;
        }

        user = new AppUser { Email = email, FullName = fullName, Role = role };
        user.PasswordHash = hasher.HashPassword(user, password);
        db.Users.Add(user);
        return user;
    }

    private static async Task SeedCatalogueAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        if (await db.Products.AnyAsync(cancellationToken))
        {
            return;
        }

        db.Products.AddRange(
            new Product { Sku = "TEA-001", Name = "Black Tea 250g", Category = "Groceries", Price = 74.50m, StockQuantity = 40 },
            new Product { Sku = "OIL-002", Name = "Sunflower Oil 1L", Category = "Groceries", Price = 96.00m, StockQuantity = 25 },
            new Product { Sku = "DET-003", Name = "Laundry Detergent 3kg", Category = "Household", Price = 210.00m, StockQuantity = 12 },
            new Product { Sku = "RICE-004", Name = "Egyptian Rice 1kg", Category = "Groceries", Price = 42.75m, StockQuantity = 60 },
            new Product { Sku = "SOAP-005", Name = "Bar Soap (pack of 4)", Category = "Household", Price = 58.00m, StockQuantity = 3, LowStockThreshold = 6 },
            new Product { Sku = "MILK-006", Name = "Powdered Milk 400g", Category = "Groceries", Price = 132.25m, StockQuantity = 4, LowStockThreshold = 6 });
    }
}
