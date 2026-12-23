using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Workshop.Api.Domain;
using Workshop.Api.Persistence;
using Workshop.Api.Scheduling;

namespace Workshop.Api.Features;

public static class AuthEndpoints
{
    public static Guid Actor(this ClaimsPrincipal principal) => Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);
    public sealed record LoginInput(string Email, string Password);

    public sealed record RegisterInput(string FullName, string Email, string Password, string ConfirmPassword, string? CaptchaId = null, string? CaptchaCode = null);

    public static void AddWorkshopAuth(this IServiceCollection services, bool development)
    {
        services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddAntiforgery(o => { o.HeaderName = "X-CSRF-TOKEN"; o.Cookie.SameSite = SameSiteMode.Strict; o.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always; });
        services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o => {
            o.Cookie.HttpOnly = true; o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = development ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.ExpireTimeSpan = TimeSpan.FromHours(8); o.SlidingExpiration = false;
            o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
            o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
            o.Events.OnValidatePrincipal = async c => {
                var db = c.HttpContext.RequestServices.GetRequiredService<WorkshopDb>();
                if (!Guid.TryParse(c.Principal?.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) { c.RejectPrincipal(); return; }
                var u = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == id && u.IsActive, c.HttpContext.RequestAborted);
                if (u is null || u.Role != c.Principal!.FindFirstValue(ClaimTypes.Role)) c.RejectPrincipal();
            };
        });
        services.AddAuthorization(o => o.AddPolicy("admin", p => p.RequireRole("admin")));
        services.AddSingleton<RegistrationCaptcha>();
        services.AddRateLimiter(o => {
            o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            o.AddPolicy("captcha", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 24, Window = TimeSpan.FromMinutes(1) }));
            o.AddPolicy("registration", context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "local",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 8, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
            o.AddPolicy("login", context => RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
        });
    }
    public static void MapAuth(this WebApplication app)
    {
        app.MapGet("/api/auth/csrf", (HttpContext context, IAntiforgery csrf) => {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Ok(new { token = csrf.GetAndStoreTokens(context).RequestToken });
        });
        app.MapGet("/api/auth/challenge", (HttpContext context, RegistrationCaptcha captcha) => {
            context.Response.Headers.CacheControl = "no-store";
            return captcha.Issue();
        }).RequireRateLimiting("captcha");
        app.MapPost("/api/auth/register", async (RegisterInput input, RegistrationCaptcha captcha, WorkshopDb db, IPasswordHasher<User> hasher, CancellationToken ct) => {
            var email = Guard.Text(input.Email, 254, "Email").ToLowerInvariant();
            Guard.Require(System.Net.Mail.MailAddress.TryCreate(email, out var address) && address.Address == email, "Введите корректный email.");
            var name = Guard.Text(input.FullName, 200, "Имя");
            Guard.Require(input.Password is { Length: >= 12 and <= 256 }, "Пароль должен содержать от 12 до 256 символов.");
            Guard.Require(input.Password == input.ConfirmPassword, "Пароли не совпадают.");
            Guard.Require(captcha.Consume(input.CaptchaId, input.CaptchaCode), "Код неверный или устарел. Введите цифры с новой картинки.");
            Guard.Require(!await db.Users.AnyAsync(u => u.Email == email, ct), "Аккаунт с такой почтой уже существует.", 409);
            var user = new User { Email = email, FullName = name, Role = "manager" };
            user.PasswordHash = hasher.HashPassword(user, input.Password);
            db.Users.Add(user);
            await db.SaveChangesAsync(ct);
            return Results.StatusCode(201);
        }).RequireRateLimiting("registration");
        app.MapPost("/api/auth/login", async (LoginInput input, WorkshopDb db, IPasswordHasher<User> hasher, HttpContext context, CancellationToken ct) => {
            var email = Guard.Text(input.Email, 254, "email").ToLowerInvariant();
            Guard.Require(!string.IsNullOrEmpty(input.Password) && input.Password.Length <= 256, "Некорректный пароль.");
            var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email && u.IsActive, ct);
            // Always perform a password hash verification to limit account enumeration by timing.
            var dummy = new User();
            var hash = user?.PasswordHash ?? DummyHash;
            var result = hasher.VerifyHashedPassword(user ?? dummy, hash, input.Password);
            Guard.Require(user is not null && result != PasswordVerificationResult.Failed, "Неверный email или пароль.", 401);
            if (result == PasswordVerificationResult.SuccessRehashNeeded) { user!.PasswordHash = hasher.HashPassword(user, input.Password); await db.SaveChangesAsync(ct); }
            var claims = new[] { new Claim(ClaimTypes.NameIdentifier, user!.Id.ToString()), new Claim(ClaimTypes.Name, user.FullName), new Claim(ClaimTypes.Role, user.Role) };
            await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme)));
            return Results.Ok(new { user.Id, user.FullName, user.Role });
        }).RequireRateLimiting("login");
        app.MapPost("/api/auth/logout", async (HttpContext context) => { await context.SignOutAsync(); return Results.NoContent(); }).RequireAuthorization();
        app.MapGet("/api/auth/me", (ClaimsPrincipal user) => Results.Ok(new { id = user.Actor(), name = user.Identity!.Name, role = user.FindFirstValue(ClaimTypes.Role) })).RequireAuthorization();
    }
    private static readonly string DummyHash = new PasswordHasher<User>().HashPassword(new User(), Guid.NewGuid().ToString());

    public static async Task Bootstrap(IServiceProvider services, IConfiguration config, CancellationToken ct = default)
    {
        var email = config["Bootstrap:Email"];
        var password = config["Bootstrap:Password"];
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password)) return;
        Guard.Require(password.Length is >= 12 and <= 256, "Bootstrap password должен содержать 12..256 символов.");
        var db = services.GetRequiredService<WorkshopDb>();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.LockPlanning(ct);
        if (!await db.Users.AnyAsync(ct))
        {
            var user = new User { FullName = "Администратор", Email = Guard.Text(email, 254, "email").ToLowerInvariant(), Role = "admin" };
            user.PasswordHash = services.GetRequiredService<IPasswordHasher<User>>().HashPassword(user, password);
            db.Users.Add(user); await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
    }
}
