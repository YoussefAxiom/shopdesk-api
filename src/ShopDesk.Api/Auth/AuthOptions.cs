namespace ShopDesk.Api.Auth;

/// <summary>Behaviour switches that differ between development and production.</summary>
public class AuthOptions
{
    public bool AllowSelfRegistration { get; set; } = true;
}
