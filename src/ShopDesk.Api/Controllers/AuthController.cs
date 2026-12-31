using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ShopDesk.Api.Auth;
using ShopDesk.Api.Contracts;
using ShopDesk.Api.Data;
using ShopDesk.Api.Domain;

namespace ShopDesk.Api.Controllers;

[ApiController]
[Route("api/auth")]
[EnableRateLimiting("auth")]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _db;
    private readonly TokenService _tokens;
    private readonly IPasswordHasher<AppUser> _hasher;
    private readonly AuthOptions _options;
    private readonly IConfiguration _configuration;

    public AuthController(AppDbContext db, TokenService tokens, IPasswordHasher<AppUser> hasher,
        AuthOptions options, IConfiguration configuration)
    {
        _db = db;
        _tokens = tokens;
        _hasher = hasher;
        _options = options;
        _configuration = configuration;
    }

    /// <summary>Creates a Staff account and returns a signed JWT.</summary>
    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AuthResponse>> Register(RegisterRequest request, CancellationToken ct)
    {
        // Read per request so an operator (or a test) can change the switch without a rebuild.
        if (!_configuration.GetValue("Auth:AllowSelfRegistration", _options.AllowSelfRegistration))
        {
            return Problem(statusCode: StatusCodes.Status403Forbidden, title: "Self-registration is disabled",
                detail: "An administrator has to create accounts for this deployment.");
        }

        var email = request.Email.Trim().ToLowerInvariant();

        if (await _db.Users.AnyAsync(u => u.Email == email, ct))
        {
            // The status code tells an honest caller what happened; the body does not
            // confirm which addresses exist, which would turn register into an
            // account-enumeration oracle.
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Email cannot be registered",
                detail: "An account cannot be created with this email address. Sign in instead, or use a different address.");
        }

        var user = new AppUser
        {
            Email = email,
            FullName = request.FullName.Trim(),
            Role = Roles.Staff
        };
        user.PasswordHash = _hasher.HashPassword(user, request.Password);

        _db.Users.Add(user);
        await _db.SaveChangesAsync(ct);

        var token = _tokens.Create(user);
        return StatusCode(StatusCodes.Status201Created,
            new AuthResponse(token.Value, token.ExpiresAt, UserSummary.From(user)));
    }

    /// <summary>Exchanges email and password for a signed JWT.</summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<AuthResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await _db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);

        if (user is null)
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid credentials",
                detail: "Email or password is incorrect.");
        }

        var result = _hasher.VerifyHashedPassword(user, user.PasswordHash, request.Password);
        if (result == PasswordVerificationResult.Failed)
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid credentials",
                detail: "Email or password is incorrect.");
        }

        var token = _tokens.Create(user);
        return Ok(new AuthResponse(token.Value, token.ExpiresAt, UserSummary.From(user)));
    }

    /// <summary>Returns the profile of the caller.</summary>
    [HttpGet("me")]
    [Authorize]
    [ProducesResponseType(typeof(UserSummary), StatusCodes.Status200OK)]
    public async Task<ActionResult<UserSummary>> Me(CancellationToken ct)
    {
        var id = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;
        if (!Guid.TryParse(id, out var userId))
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Invalid token");
        }

        var user = await _db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, ct);
        if (user is null)
        {
            return Problem(statusCode: StatusCodes.Status401Unauthorized, title: "Account no longer exists");
        }

        return Ok(UserSummary.From(user));
    }
}
