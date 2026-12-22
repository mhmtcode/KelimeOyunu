using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Memory;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-50: yönetici girişi. Kullanıcı adı ve şifre özeti repoda değil sunucuda durur
/// (AdminUser__Username + AdminUser__Password, ya da Admin__PasswordHash ortam değişkenleri). Giriş ayrı bir cookie ile tutulur;
/// oyuncu anahtarı (Bearer) ile admin işlemi yapılamaz.
/// </summary>
public static class AdminAuth
{
    public const string Scheme = "Admin";
    public const string Policy = "AdminOnly";
    public const string CookieName = "kel_admin";
    /// <summary>Yazma isteklerinde zorunlu başlık (CSRF koruması: başka siteden bu başlık gönderilemez).</summary>
    public const string CsrfHeader = "X-Admin-Request";
    public const int MaxFailures = 5;
    public static readonly TimeSpan LockWindow = TimeSpan.FromMinutes(15);
    public static readonly TimeSpan SessionLength = TimeSpan.FromHours(8);

    private static readonly string[] Assets = ["admin.css", "admin.js", "chart.umd.min.js"];

    // ---------------- Şifre özeti (PBKDF2-SHA256) ----------------
    private const int Iterations = 210_000;

    public static string HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, Iterations, HashAlgorithmName.SHA256, 32);
        return $"pbkdf2-sha256.{Iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(hash)}";
    }

    public static bool VerifyPassword(string password, string? stored)
    {
        var parts = (stored ?? "").Split('.');
        if (parts.Length != 4 || parts[0] != "pbkdf2-sha256" || !int.TryParse(parts[1], out var iter) || iter < 10_000)
        {
            // Yapılandırma yoksa da aynı süre harcansın
            Rfc2898DeriveBytes.Pbkdf2(password, new byte[16], Iterations, HashAlgorithmName.SHA256, 32);
            return false;
        }
        try
        {
            var salt = Convert.FromBase64String(parts[2]);
            var expected = Convert.FromBase64String(parts[3]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(password, salt, iter, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException) { return false; }
    }

    /// <summary><c>dotnet KelimeOyunu.dll --hash-admin-password</c>: şifreyi sorar, özetini yazar.</summary>
    public static int HashCli()
    {
        string? pw;
        if (Console.IsInputRedirected)
            pw = Console.In.ReadLine();
        else
        {
            pw = ReadHidden("Admin şifresi: ");
            if (ReadHidden("Tekrar: ") != pw) { Console.Error.WriteLine("Şifreler aynı değil."); return 1; }
        }
        if (string.IsNullOrEmpty(pw) || pw.Length < 12) { Console.Error.WriteLine("Şifre en az 12 karakter olmalı."); return 1; }
        Console.WriteLine(HashPassword(pw));
        return 0;
    }

    private static string ReadHidden(string prompt)
    {
        Console.Error.Write(prompt);
        var s = new System.Text.StringBuilder();
        while (true)
        {
            var k = Console.ReadKey(intercept: true);
            if (k.Key == ConsoleKey.Enter) break;
            if (k.Key == ConsoleKey.Backspace) { if (s.Length > 0) s.Length--; continue; }
            if (!char.IsControl(k.KeyChar)) s.Append(k.KeyChar);
        }
        Console.Error.WriteLine();
        return s.ToString();
    }

    // ---------------- Servisler ----------------
    public static void AddAdmin(this WebApplicationBuilder builder, string dataDir)
    {
        // Cookie'yi imzalayan anahtarlar veritabanının yanında durur: servis yeniden başlayınca giriş düşmez.
        var keys = builder.Configuration["DataProtection:KeysPath"] ?? Path.Combine(dataDir, "keys");
        Directory.CreateDirectory(keys);
        builder.Services.AddDataProtection().SetApplicationName("KelimeOyunu").PersistKeysToFileSystem(new DirectoryInfo(keys));

        var dev = builder.Environment.IsDevelopment();
        builder.Services.AddAuthentication(Scheme).AddCookie(Scheme, o =>
        {
            o.Cookie.Name = CookieName;
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = dev ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
            o.Cookie.Path = "/";
            o.ExpireTimeSpan = SessionLength;
            o.SlidingExpiration = false;
            o.LoginPath = "/admin/login";
            o.Events.OnRedirectToLogin = ctx =>
            {
                if (ctx.Request.Path.StartsWithSegments("/api"))
                    ctx.Response.StatusCode = HasBearer(ctx.HttpContext) ? 403 : 401;   // oyuncu anahtarı ile: 403
                else
                    ctx.Response.Redirect("/admin/login");
                return Task.CompletedTask;
            };
            o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = 403; return Task.CompletedTask; };
        });
        builder.Services.AddAuthorizationBuilder().AddPolicy(Policy, p =>
            p.AddAuthenticationSchemes(Scheme).RequireAuthenticatedUser().RequireClaim("role", "admin"));
    }

    private static bool HasBearer(HttpContext ctx) =>
        ctx.Request.Headers.Authorization.ToString().StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase);

    private static string AdminUiDir(WebApplication app) => Path.Combine(app.Environment.ContentRootPath, "AdminUi");

    // ---------------- Sayfalar ve API ----------------
    public static void MapAdmin(this WebApplication app)
    {
        var cfg = app.Configuration;
        var log = app.Logger;
        // Kullanıcı adı: AdminUser__Username (veya Admin__User).
        // Şifre: AdminUser__Password (düz metin, açılışta özetlenir) veya Admin__PasswordHash (özet).
        var user = FirstSet(cfg["AdminUser:Username"], cfg["Admin:User"]);
        var hash = FirstSet(cfg["Admin:PasswordHash"]);
        var plain = cfg["AdminUser:Password"];
        if (hash is null && !string.IsNullOrEmpty(plain)) hash = HashPassword(plain);   // karşılaştırma hep özet üzerinden
        var configured = user is not null && hash is not null;
        if (!configured)
            log.LogWarning("Admin girişi kapalı: AdminUser__Username ve AdminUser__Password (veya Admin__PasswordHash) ayarlanmamış (README: Admin paneli).");

        // /admin ve /api/admin: arama motorlarına kapalı, önbelleğe alınmaz, çerçeve içinde açılmaz
        app.Use(async (ctx, next) =>
        {
            if (ctx.Request.Path.StartsWithSegments("/admin") || ctx.Request.Path.StartsWithSegments("/api/admin"))
            {
                var h = ctx.Response.Headers;
                h["X-Robots-Tag"] = "noindex, nofollow";
                h.CacheControl = "no-store";
                h["X-Frame-Options"] = "DENY";
                h["X-Content-Type-Options"] = "nosniff";
                h["Referrer-Policy"] = "same-origin";
                h["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; form-action 'self'; base-uri 'none'";
            }
            await next();
        });

        var dir = AdminUiDir(app);
        IResult Page(string file) => Results.File(Path.Combine(dir, file), "text/html; charset=utf-8");

        app.MapGet("/admin/login", (HttpContext ctx) =>
            ctx.User.Identity?.IsAuthenticated == true ? Results.Redirect("/admin") : Page("login.html"));
        app.MapGet("/admin", () => Page("index.html")).RequireAuthorization(Policy);
        app.MapGet("/admin/assets/{name}", (string name) =>
            Assets.Contains(name)
                ? Results.File(Path.Combine(dir, name), name.EndsWith(".css") ? "text/css; charset=utf-8" : "text/javascript; charset=utf-8")
                : Results.NotFound());

        var api = app.MapGroup("/api/admin");
        // CSRF: yazma isteklerinde özel başlık zorunlu (cookie ayrıca SameSite=Strict)
        api.AddEndpointFilter(async (fc, next) =>
        {
            var req = fc.HttpContext.Request;
            if (!HttpMethods.IsGet(req.Method) && !HttpMethods.IsHead(req.Method) && req.Headers[CsrfHeader] != "1")
                return Results.Json(new { error = "Geçersiz istek." }, statusCode: 403);
            return await next(fc);
        });

        api.MapPost("/login", async (AdminLogin body, HttpContext ctx, IMemoryCache cache, KelimeOyunu.Data.GameDbContext db) =>
        {
            if (!configured) return Results.Json(new { error = "Admin girişi sunucuda ayarlanmamış." }, statusCode: 503);
            var ip = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
            var key = "adminfail:" + ip;
            if (cache.TryGetValue(key, out Failures? f) && f!.Count >= MaxFailures)
            {
                var wait = (int)Math.Ceiling((f.Until - DateTime.UtcNow).TotalMinutes);
                ctx.Response.Headers.RetryAfter = ((int)(f.Until - DateTime.UtcNow).TotalSeconds).ToString();
                return Results.Json(new { error = $"Çok fazla yanlış deneme. {Math.Max(1, wait)} dakika sonra tekrar dene." }, statusCode: 429);
            }

            var passOk = VerifyPassword(body.Password ?? "", hash);
            var userOk = CryptographicOperations.FixedTimeEquals(
                System.Text.Encoding.UTF8.GetBytes((body.User ?? "").Trim().ToLowerInvariant()),
                System.Text.Encoding.UTF8.GetBytes(user!.Trim().ToLowerInvariant()));
            if (!passOk || !userOk)
            {
                f ??= new Failures { Until = DateTime.UtcNow + LockWindow };
                f.Count++;
                cache.Set(key, f, f.Until);
                log.LogWarning("Admin: yanlış giriş denemesi ({Count}/{Max}).", f.Count, MaxFailures);
                KelimeOyunu.Admin.Audit.Add(db, ctx, "login.failed", admin: "(bilinmiyor)");   // yazılan ad saklanmaz (şifre yanlış kutuya yazılmış olabilir)
                await db.SaveChangesAsync();
                return Results.Json(new { error = "Bilgiler hatalı." }, statusCode: 401);
            }

            cache.Remove(key);
            var id = new ClaimsIdentity([new Claim(ClaimTypes.Name, user!), new Claim("role", "admin")], Scheme);
            await ctx.SignInAsync(Scheme, new ClaimsPrincipal(id),
                new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow + SessionLength });
            log.LogInformation("Admin: giriş yapıldı.");
            KelimeOyunu.Admin.Audit.Add(db, ctx, "login", admin: user);
            await db.SaveChangesAsync();
            return Results.Ok(new { user });
        }).AllowAnonymous();

        api.MapPost("/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(Scheme);
            return Results.Ok();
        }).RequireAuthorization(Policy);

        api.MapGet("/me", (HttpContext ctx) => Results.Ok(new { user = ctx.User.Identity?.Name }))
           .RequireAuthorization(Policy);

        // KEL-51..60: panelin tüm API'leri giriş ister
        var secured = api.MapGroup("").RequireAuthorization(Policy);
        KelimeOyunu.Admin.AdminWordsApi.Map(secured);
        KelimeOyunu.Admin.AdminImportApi.Map(secured);
        KelimeOyunu.Admin.AdminStatsApi.Map(secured);
        KelimeOyunu.Admin.AdminPlayersApi.Map(secured);
        KelimeOyunu.Admin.AdminSettingsApi.Map(secured);
        KelimeOyunu.Admin.AdminImprovementsApi.Map(secured);
    }

    private static string? FirstSet(params string?[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim();

    private sealed class Failures { public int Count; public DateTime Until; }
}

public record AdminLogin(string? User, string? Password);
