using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Data;

/// <summary>
/// Development seed data: one admin, one staff account and a small product
/// catalogue. Every password here is a demo credential, never a production one.
/// </summary>
public static class DbSeeder
{
    public const string AdminEmail = "admin@shopdesk.local";
    public const string AdminPassword = "Admin#12345";
    public const string StaffEmail = "staff@shopdesk.local";
    public const string StaffPassword = "Staff#12345";

    public static async Task SeedAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        if (!await db.Users.AnyAsync(cancellationToken))
        {
            var hasher = new PasswordHasher<AppUser>();
            var admin = new AppUser { Email = AdminEmail, FullName = "Shop Owner", Role = Roles.Admin };
            admin.PasswordHash = hasher.HashPassword(admin, AdminPassword);

            var staff = new AppUser { Email = StaffEmail, FullName = "Shop Assistant", Role = Roles.Staff };
            staff.PasswordHash = hasher.HashPassword(staff, StaffPassword);

            db.Users.AddRange(admin, staff);
        }

        if (!await db.Products.AnyAsync(cancellationToken))
        {
            db.Products.AddRange(
                new Product { Sku = "TEA-001", Name = "Black Tea 250g", Category = "Groceries", Price = 74.50m, StockQuantity = 40 },
                new Product { Sku = "OIL-002", Name = "Sunflower Oil 1L", Category = "Groceries", Price = 96.00m, StockQuantity = 25 },
                new Product { Sku = "DET-003", Name = "Laundry Detergent 3kg", Category = "Household", Price = 210.00m, StockQuantity = 12 },
                new Product { Sku = "RICE-004", Name = "Egyptian Rice 1kg", Category = "Groceries", Price = 42.75m, StockQuantity = 60 },
                new Product { Sku = "SOAP-005", Name = "Bar Soap (pack of 4)", Category = "Household", Price = 58.00m, StockQuantity = 3, LowStockThreshold = 6 },
                new Product { Sku = "MILK-006", Name = "Powdered Milk 400g", Category = "Groceries", Price = 132.25m, StockQuantity = 4, LowStockThreshold = 6 });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
