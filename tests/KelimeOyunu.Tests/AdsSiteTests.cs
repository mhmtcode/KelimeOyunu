using System.Net;
using System.Net.Http.Json;
using KelimeOyunu.Services;

namespace KelimeOyunu.Tests;

public class AdsSiteUnitTests
{
    [Theory]
    [InlineData("site.baseUrl", "https://kelimeoyunu.de", true)]
    [InlineData("site.baseUrl", "https://wordtiles.mehmetkarahuyuk.de", true)]
    [InlineData("site.baseUrl", "https://kelimeoyunu.de/", false)]       // sonda / yok
    [InlineData("site.baseUrl", "https://kelimeoyunu.de/oyun", false)]   // yol yok
    [InlineData("site.baseUrl", "kelimeoyunu.de", false)]
    [InlineData("site.baseUrl", "javascript:alert(1)", false)]
    [InlineData("ads.client", "ca-pub-1234567890123456", true)]
    [InlineData("ads.client", "pub-1234567890123456", false)]
    [InlineData("ads.client", "ca-pub-12345", false)]
    [InlineData("ads.enabled", "1", true)]
    [InlineData("ads.enabled", "evet", false)]
    public void Validation(string key, string value, bool ok) =>
        Assert.Equal(ok, GameSettings.Validate(GameSettings.Find(key)!, value) is null);
}

[Collection("app")]
public class AdsSiteTests(TestApp app)
{
    [Fact]
    public async Task Site_address_comes_from_setting_not_code()
    {
        var a = await app.AdminAsync();
        var c = app.Anonymous();
        try
        {
            // Ayar boşken isteğin geldiği adres kullanılır
            var html = await c.GetStringAsync("/");
            Assert.DoesNotContain("{{base}}", html);
            Assert.DoesNotContain("mehmetkarahuyuk", html);
            Assert.Contains("<link rel=\"canonical\" href=\"http://localhost/\">", html);

            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/site.baseUrl", new { value = "https://yeni-alan.de" })).StatusCode);
            html = await c.GetStringAsync("/");
            Assert.Contains("<link rel=\"canonical\" href=\"https://yeni-alan.de/\">", html);
            Assert.Contains("\"url\": \"https://yeni-alan.de/\"", html);
            Assert.Contains("content=\"https://yeni-alan.de/icons/og-image.png\"", html);
            Assert.Contains("Sitemap: https://yeni-alan.de/sitemap.xml", await c.GetStringAsync("/robots.txt"));
            Assert.Contains("<loc>https://yeni-alan.de/</loc>", await c.GetStringAsync("/sitemap.xml"));

            Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync("/api/admin/settings/site.baseUrl", new { value = "https://yeni-alan.de/x" })).StatusCode);
        }
        finally { await a.PutAsJsonAsync("/api/admin/settings/site.baseUrl", new { value = "" }); }
    }

    [Fact]
    public async Task Ads_are_off_by_default_and_follow_panel_settings()
    {
        var a = await app.AdminAsync();
        var c = app.Anonymous();
        try
        {
            var ads = (await (await c.GetAsync("/api/config")).ReadJson()).GetProperty("ads");
            Assert.False(ads.GetProperty("enabled").GetBoolean());
            Assert.True(ads.GetProperty("testMode").GetBoolean());
            Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/ads.txt")).StatusCode);
            Assert.DoesNotContain("google-adsense-account", await c.GetStringAsync("/"));

            // Açık ama yayıncı kimliği yok: hâlâ kapalı sayılır
            await a.PutAsJsonAsync("/api/admin/settings/ads.enabled", new { value = "1" });
            ads = (await (await c.GetAsync("/api/config")).ReadJson()).GetProperty("ads");
            Assert.False(ads.GetProperty("enabled").GetBoolean());

            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/ads.client", new { value = "ca-pub-1234567890123456" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/ads.txt",
                new { value = "  google.com, pub-1234567890123456, DIRECT, f08c47fec0942fa0  \r\n\r\n# not\r\n" })).StatusCode);
            ads = (await (await c.GetAsync("/api/config")).ReadJson()).GetProperty("ads");
            Assert.True(ads.GetProperty("enabled").GetBoolean());
            Assert.Equal("ca-pub-1234567890123456", ads.GetProperty("client").GetString());
            Assert.False(ads.TryGetProperty("txt", out _));
            Assert.Equal("google.com, pub-1234567890123456, DIRECT, f08c47fec0942fa0\n# not\n", await c.GetStringAsync("/ads.txt"));
            Assert.Contains("<meta name=\"google-adsense-account\" content=\"ca-pub-1234567890123456\">", await c.GetStringAsync("/"));

            Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync("/api/admin/settings/ads.client", new { value = "ca-pub-1" })).StatusCode);
            Assert.True(app.WithDb(db => db.AdminAudits.Any(x => x.Action == "setting.update" && x.EntityId == "ads.client")));
        }
        finally
        {
            foreach (var k in new[] { "ads.enabled", "ads.client", "ads.txt" })
                await a.PutAsJsonAsync($"/api/admin/settings/{k}", new { value = k == "ads.enabled" ? "0" : "" });
        }
    }
}
