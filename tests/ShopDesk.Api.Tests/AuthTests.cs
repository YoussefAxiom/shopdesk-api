using System.Net;
using System.Net.Http.Json;
using ShopDesk.Api.Contracts;
using ShopDesk.Api.Data;

namespace ShopDesk.Api.Tests;

public class AuthTests : IClassFixture<ApiFactory>
{
    private readonly ApiFactory _factory;

    public AuthTests(ApiFactory factory) => _factory = factory;

    [Fact]
    public async Task Register_returns_a_token_and_a_staff_profile()
    {
        var client = _factory.CreateClient();
        var email = $"user-{Guid.NewGuid():N}@example.com";

        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = email,
            FullName = "New Staff",
            Password = "Passw0rd!"
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);

        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(TestSupport.Json);
        Assert.NotNull(auth);
        Assert.False(string.IsNullOrWhiteSpace(auth!.Token));
        Assert.Equal(email, auth.User.Email);
        Assert.Equal("Staff", auth.User.Role);
        Assert.True(auth.ExpiresAt > DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Register_with_an_existing_email_returns_409()
    {
        var client = _factory.CreateClient();
        var email = $"dupe-{Guid.NewGuid():N}@example.com";
        var request = new RegisterRequest { Email = email, FullName = "First", Password = "Passw0rd!" };

        var first = await client.PostAsJsonAsync("/api/auth/register", request);
        var second = await client.PostAsJsonAsync("/api/auth/register", request);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
    }

    [Fact]
    public async Task Register_with_a_weak_password_returns_400()
    {
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/register", new RegisterRequest
        {
            Email = $"weak-{Guid.NewGuid():N}@example.com",
            FullName = "Weak Password",
            Password = "onlyletters"
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_with_a_wrong_password_returns_401()
    {
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = DbSeeder.AdminEmail,
            Password = "not-the-password"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Login_with_seeded_admin_returns_an_admin_role()
    {
        var client = _factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest
        {
            Email = DbSeeder.AdminEmail,
            Password = DbSeeder.AdminPassword
        });

        response.EnsureSuccessStatusCode();
        var auth = await response.Content.ReadFromJsonAsync<AuthResponse>(TestSupport.Json);

        Assert.Equal("Admin", auth!.User.Role);
    }

    [Fact]
    public async Task Protected_endpoint_without_a_token_returns_401()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/api/products");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_returns_the_caller_profile()
    {
        var client = await _factory.AsStaffAsync();

        var profile = await client.GetFromJsonAsync<UserSummary>("/api/auth/me", TestSupport.Json);

        Assert.NotNull(profile);
        Assert.Equal(DbSeeder.StaffEmail, profile!.Email);
        Assert.Equal("Staff", profile.Role);
    }

    [Fact]
    public async Task Health_endpoint_is_anonymous()
    {
        var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
