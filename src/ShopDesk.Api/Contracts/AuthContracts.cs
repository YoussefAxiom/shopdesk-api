using System.ComponentModel.DataAnnotations;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Contracts;

public class RegisterRequest
{
    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, MinLength(2), MaxLength(200)]
    public string FullName { get; set; } = string.Empty;

    [Required, MinLength(8), MaxLength(128)]
    [RegularExpression(@"^(?=.*[A-Za-z])(?=.*\d).+$", ErrorMessage = "Password must contain at least one letter and one digit.")]
    public string Password { get; set; } = string.Empty;
}

public class LoginRequest
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required]
    public string Password { get; set; } = string.Empty;
}

public record UserSummary(Guid Id, string Email, string FullName, string Role)
{
    public static UserSummary From(AppUser user) => new(user.Id, user.Email, user.FullName, user.Role);
}

public record AuthResponse(string Token, DateTimeOffset ExpiresAt, UserSummary User);
