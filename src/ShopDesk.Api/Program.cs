using System.Text;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using ShopDesk.Api.Auth;
using ShopDesk.Api.Data;
using ShopDesk.Api.Domain;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddEndpointsApiExplorer();

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
                 ?? throw new InvalidOperationException("The 'Jwt' configuration section is missing.");
if (string.IsNullOrWhiteSpace(jwtOptions.Key) || jwtOptions.Key.Length < 32)
{
    throw new InvalidOperationException("Jwt:Key must be at least 32 characters long.");
}

var isProduction = builder.Environment.IsProduction();
var isTesting = builder.Environment.IsEnvironment("Testing");

// The key shipped in appsettings.json is a development placeholder. Refusing to
// start in Production with it beats silently signing tokens with a public secret.
if (isProduction && jwtOptions.Key.Contains("change-me", StringComparison.OrdinalIgnoreCase))
{
    throw new InvalidOperationException(
        "Jwt:Key is still the development placeholder. Set a real secret (at least 32 characters) before running in Production.");
}

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddSingleton(new AuthOptions
{
    // A public shop API should not let strangers create accounts that can read
    // every order. Open registration is a development convenience only.
    AllowSelfRegistration = builder.Configuration.GetValue("Auth:AllowSelfRegistration", !isProduction)
});
builder.Services.AddScoped<TokenService>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("Default") ?? "Data Source=shopdesk.db"));

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidAudience = jwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.Key)),
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("AdminOnly", policy => policy.RequireRole(Roles.Admin));

    // Anything that changes data needs a write role. A Viewer token passes
    // [Authorize] for reads and gets 403 here, which is what keeps a public demo
    // account from touching stock or orders.
    options.AddPolicy("WriteAccess", policy => policy.RequireRole(Roles.Admin, Roles.Staff));
});

// Render (and most container platforms) terminate TLS in front of the app, so the
// scheme and client IP only arrive in X-Forwarded-* headers. Without this the app
// thinks every request is plain HTTP from the proxy, which breaks HSTS, secure
// cookies and the per-IP rate limiter.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownNetworks.Clear();
    options.KnownProxies.Clear();
});

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();
builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        if (isProduction)
        {
            // No wildcard in production: only origins an operator listed explicitly.
            policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod();
        }
        else
        {
            policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod();
        }
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("auth", context => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = isTesting ? 1000 : 10,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0
        }));
});

builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ShopDesk API",
        Version = "v1",
        Description = "Inventory and order management API for small shops: JWT auth, product CRUD, order lifecycle and low-stock reporting."
    });

    var scheme = new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "Paste the token returned by POST /api/auth/login.",
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
    };

    // Only the scheme definition is registered, so the Authorize button appears but
    // anonymous endpoints (/health, login, register) are not marked as protected.
    options.AddSecurityDefinition("Bearer", scheme);
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    await db.Database.MigrateAsync();

    // Demo data never belongs in a production database, and a production database
    // never holds a write account. Seed:Enabled is honoured outside production only;
    // a deliberately public demo opts in with Seed:PublicDemo, which seeds a
    // read-only viewer plus the sample catalogue and nothing else.
    var seedMode = SeedMode.None;
    if (isProduction)
    {
        if (builder.Configuration.GetValue("Seed:PublicDemo", false))
        {
            seedMode = SeedMode.PublicDemo;
        }
    }
    else if (builder.Configuration.GetValue("Seed:Enabled", true))
    {
        seedMode = SeedMode.Development;
    }

    if (seedMode != SeedMode.None)
    {
        await DbSeeder.SeedAsync(db, seedMode);
    }
}

// Forwarded headers first: everything downstream (HSTS, rate limiting, logging)
// should see the real scheme and client address.
app.UseForwardedHeaders();

if (isProduction)
{
    app.UseHsts();
}

// The API explorer is a development convenience. A public demo can still opt in
// explicitly with Swagger:Enabled=true; anything else stays closed in production.
if (!isProduction || builder.Configuration.GetValue("Swagger:Enabled", false))
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "ShopDesk API v1");
        options.DocumentTitle = "ShopDesk API";
    });
}

app.UseExceptionHandler();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "shopdesk-api", utc = DateTimeOffset.UtcNow }))
    .AllowAnonymous()
    .WithTags("Health");

app.Run();

public partial class Program
{
}
