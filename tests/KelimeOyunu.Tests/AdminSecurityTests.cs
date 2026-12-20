using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

[Collection("app")]
public class AdminSecurityTests(TestApp app)
{
    /// <summary>Tüm /api/admin uçlarını otomatik bulur; yeni eklenen bir uç da korumasızsa test kırılır.</summary>
    static List<(string Method, string Path)> AdminEndpoints(TestApp app)
    {
        var sources = app.Services.GetRequiredService<EndpointDataSource>();
        var list = new List<(string, string)>();
        foreach (var e in sources.Endpoints.OfType<RouteEndpoint>())
        {
            var raw = "/" + (e.RoutePattern.RawText ?? "").TrimStart('/');
            if (!raw.StartsWith("/api/admin/") || raw == "/api/admin/login") continue;
            var path = System.Text.RegularExpressions.Regex.Replace(raw, @"\{(\w+)(:[^}]*)?\}", m => m.Groups[1].Value switch
            {
                "id" or "batchId" => "1",
                "action" => "ban",
                _ => "x",
            });
            var methods = e.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"];
            foreach (var m in methods) list.Add((m, path));
        }
        return list;
    }

    [Fact]
    public async Task Every_admin_endpoint_rejects_anonymous_and_player()
    {
        _ = app.Anonymous();   // uygulamayı başlat
        var endpoints = AdminEndpoints(app);
        Assert.True(endpoints.Count >= 40, $"Beklenenden az admin ucu bulundu: {endpoints.Count}");
        var anon = app.Anonymous();
        var (player, _, _) = await app.PlayerAsync();
        player.DefaultRequestHeaders.Add("X-Admin-Request", "1");
        foreach (var (method, path) in endpoints)
        {
            var a = await anon.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) });
            Assert.True(a.StatusCode == HttpStatusCode.Unauthorized, $"{method} {path} girişsiz {(int)a.StatusCode} döndü");
            var p = await player.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) });
            Assert.True(p.StatusCode == HttpStatusCode.Forbidden, $"{method} {path} oyuncu anahtarıyla {(int)p.StatusCode} döndü");
        }
    }

    [Fact]
    public async Task Admin_page_redirects_to_login_without_session()
    {
        var r = await app.Anonymous().GetAsync("/admin");
        Assert.Equal(HttpStatusCode.Redirect, r.StatusCode);
        Assert.Equal("/admin/login", r.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Login_with_wrong_password_fails_and_right_password_works()
    {
        var c = app.Anonymous();
        c.DefaultRequestHeaders.Add("X-Admin-Request", "1");
        var bad = await c.PostAsJsonAsync("/api/admin/login", new { user = TestApp.AdminUser, password = "yanlış" });
        Assert.Equal(HttpStatusCode.Unauthorized, bad.StatusCode);
        Assert.Equal("Bilgiler hatalı.", (await bad.ReadJson()).GetProperty("error").GetString());
        var ok = await c.PostAsJsonAsync("/api/admin/login", new { user = TestApp.AdminUser, password = TestApp.AdminPassword });
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var cookie = ok.Headers.GetValues("Set-Cookie").First();
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(TestApp.AdminUser, (await (await c.GetAsync("/api/admin/me")).ReadJson()).GetProperty("user").GetString());
        // Çıkıştan sonra oturum geçersiz
        await c.PostAsync("/api/admin/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await c.GetAsync("/api/admin/me")).StatusCode);
    }

    [Fact]
    public async Task Writes_without_csrf_header_are_rejected()
    {
        var c = await app.AdminAsync();
        c.DefaultRequestHeaders.Remove("X-Admin-Request");
        var r = await c.PostAsJsonAsync("/api/admin/backups", new { });
        Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode);
    }

    [Fact]
    public async Task Backup_download_rejects_path_traversal()
    {
        var c = await app.AdminAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/admin/backups/..%2Ftest.db")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/api/admin/backups/test.db")).StatusCode);
    }
}

/// <summary>Kilit testi ayrı uygulama örneğinde: deneme sayacı diğer testlerin girişini etkilemesin.</summary>
public class AdminLockoutTests
{
    [Fact]
    public async Task Five_wrong_passwords_lock_login_even_for_the_right_password()
    {
        using var app = new TestApp();
        var c = app.Anonymous();
        c.DefaultRequestHeaders.Add("X-Admin-Request", "1");
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await c.PostAsJsonAsync("/api/admin/login", new { user = TestApp.AdminUser, password = "yanlış" + i })).StatusCode);
        var locked = await c.PostAsJsonAsync("/api/admin/login", new { user = TestApp.AdminUser, password = TestApp.AdminPassword });
        Assert.Equal((HttpStatusCode)429, locked.StatusCode);
        Assert.NotNull(locked.Headers.RetryAfter);
    }
}
