using Microsoft.EntityFrameworkCore;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasIndex(u => u.Email).IsUnique();
            entity.Property(u => u.Email).HasMaxLength(256).IsRequired();
            entity.Property(u => u.FullName).HasMaxLength(200).IsRequired();
            entity.Property(u => u.PasswordHash).IsRequired();
            entity.Property(u => u.Role).HasMaxLength(32).IsRequired();
            entity.Property(u => u.CreatedAt).HasConversion(DateTimeOffsetConverters.UtcTicks);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.HasIndex(p => p.Sku).IsUnique();
            entity.Property(p => p.Sku).HasMaxLength(64).IsRequired();
            entity.Property(p => p.Name).HasMaxLength(200).IsRequired();
            entity.Property(p => p.Category).HasMaxLength(80);
            entity.Property(p => p.CreatedAt).HasConversion(DateTimeOffsetConverters.UtcTicks);
            entity.Property(p => p.UpdatedAt).HasConversion(DateTimeOffsetConverters.UtcTicks);
            // Money is stored as integer minor units (piastres/cents) so SQLite never
            // rounds a price, while the C# model keeps working with decimal.
            entity.Property(p => p.Price)
                .HasConversion(v => (long)Math.Round(v * 100m), v => v / 100m)
                .IsRequired();
        });

        modelBuilder.Entity<Order>(entity =>
        {
            entity.HasIndex(o => o.OrderNumber).IsUnique();
            entity.Property(o => o.OrderNumber).HasMaxLength(32).IsRequired();
            entity.Property(o => o.CustomerName).HasMaxLength(200).IsRequired();
            entity.Property(o => o.CustomerPhone).HasMaxLength(32).IsRequired();
            entity.Property(o => o.Notes).HasMaxLength(500);
            entity.Property(o => o.CreatedAt).HasConversion(DateTimeOffsetConverters.UtcTicks);
            entity.Property(o => o.UpdatedAt).HasConversion(DateTimeOffsetConverters.UtcTicks);
            entity.Property(o => o.Status).HasConversion<string>().HasMaxLength(32);
            entity.Property(o => o.Total)
                .HasConversion(v => (long)Math.Round(v * 100m), v => v / 100m);
            entity.HasMany(o => o.Items)
                .WithOne(i => i.Order!)
                .HasForeignKey(i => i.OrderId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<OrderItem>(entity =>
        {
            entity.Property(i => i.ProductName).HasMaxLength(200).IsRequired();
            entity.Property(i => i.UnitPrice)
                .HasConversion(v => (long)Math.Round(v * 100m), v => v / 100m);
            entity.HasOne(i => i.Product)
                .WithMany()
                .HasForeignKey(i => i.ProductId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
