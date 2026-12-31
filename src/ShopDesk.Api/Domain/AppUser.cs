namespace ShopDesk.Api.Domain;

public class AppUser
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string PasswordHash { get; set; } = string.Empty;
    public string Role { get; set; } = Roles.Staff;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public static class Roles
{
    public const string Admin = "Admin";
    public const string Staff = "Staff";

    /// <summary>
    /// Read-only account. It can call every GET endpoint and nothing else, which is
    /// the only kind of account a public demo deployment is allowed to seed.
    /// </summary>
    public const string Viewer = "Viewer";

    /// <summary>Roles allowed to change data: products, stock and orders.</summary>
    public const string WriteRoles = Admin + "," + Staff;
}
