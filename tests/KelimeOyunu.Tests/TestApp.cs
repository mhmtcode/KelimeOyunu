using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Services;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>
/// Uygulamayı geçici bir SQLite veritabanıyla başlatır (her örnek kendi klasörü). Admin kullanıcısı ortam
/// değişkenlerinden okunur; buradaki şifre sadece testlere aittir, sunucuda kullanılmaz.
/// </summary>
public sealed class TestApp : WebApplicationFactory<Program>
{
    public const string AdminUser = "testadmin";
    public const string AdminPassword = "Test şifresi 123";
    public const string AgentKey = "wfa_test-anahtari";
    public string Dir { get; } = Path.Combine(Path.GetTempPath(), "kelimeoyunu-test-" + Guid.NewGuid().ToString("N"));

    public TestApp()
    {
        Directory.CreateDirectory(Dir);
        // Program, yapılandırmayı WebApplication.CreateBuilder sırasında okuduğu için ortam değişkeni kullanılır
        Environment.SetEnvironmentVariable("ConnectionStrings__Game", $"Data Source={Path.Combine(Dir, "test.db")}");
        Environment.SetEnvironmentVariable("AdminUser__Username", AdminUser);
        Environment.SetEnvironmentVariable("AdminUser__Password", AdminPassword);
        Environment.SetEnvironmentVariable("Admin__PasswordHash", null);
        Environment.SetEnvironmentVariable("Agent__KeyHash", KelimeOyunu.Services.AgentApi.Hash(AgentKey));
        Environment.SetEnvironmentVariable("RateLimit__AuthPerMinute", "1000");   // testler çok oyuncu kaydeder
        _ = Services;   // uygulamayı hemen başlat: ortam değişkenleri başka bir örnek tarafından değiştirilmeden okunsun
        // Bildirimleri testler kendi saatleriyle çalıştırır; arka plandaki kopya araya girip gerçek servislere yazmasın
        Task.WaitAll(Services.GetRequiredService<Reminders>().StopAsync(default), Services.GetRequiredService<DuelNotices>().StopAsync(default));
    }

    public T WithDb<T>(Func<GameDbContext, T> f)
    {
        using var scope = Services.CreateScope();
        return f(scope.ServiceProvider.GetRequiredService<GameDbContext>());
    }

    public async Task WithDbAsync(Func<GameDbContext, Task> f)
    {
        using var scope = Services.CreateScope();
        await f(scope.ServiceProvider.GetRequiredService<GameDbContext>());
    }

    public HttpClient Anonymous() => CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });

    /// <summary>Giriş yapmış ve CSRF başlığını gönderen admin istemcisi.</summary>
    public async Task<HttpClient> AdminAsync()
    {
        var c = Anonymous();
        c.DefaultRequestHeaders.Add("X-Admin-Request", "1");
        var r = await c.PostAsJsonAsync("/api/admin/login", new { user = AdminUser, password = AdminPassword });
        r.EnsureSuccessStatusCode();
        return c;
    }

    /// <summary>Yeni oyuncu kaydeder; (istemci, oyuncu id, anahtar).</summary>
    public async Task<(HttpClient Client, int Id, string Token)> PlayerAsync(string? name = null)
    {
        var c = Anonymous();
        var r = await c.PostAsJsonAsync("/api/players", new { name = name ?? "Oyuncu" + Random.Shared.Next(100000, 999999) });
        r.EnsureSuccessStatusCode();
        var j = await r.Content.ReadFromJsonAsync<JsonElement>();
        var token = j.GetProperty("token").GetString()!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (c, j.GetProperty("player").GetProperty("id").GetInt32(), token);
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try { Directory.Delete(Dir, true); } catch { /* SQLite dosyası hâlâ açık olabilir */ }
    }
}

[CollectionDefinition("app")]
public sealed class AppCollection : ICollectionFixture<TestApp>;

public static class Json
{
    public static async Task<JsonElement> ReadJson(this HttpResponseMessage r) => await r.Content.ReadFromJsonAsync<JsonElement>();
}
