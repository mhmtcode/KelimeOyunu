using System.Net;
using System.Net.Http.Json;
using KelimeOyunu.Services;

namespace KelimeOyunu.Tests;

public class LegalPagesUnitTests
{
    [Theory]
    [InlineData("legal.email", "ad@alanadi.de", true)]
    [InlineData("legal.email", "ad@alanadi", false)]
    [InlineData("legal.email", "ad @alanadi.de", false)]
    [InlineData("legal.email", "<script>@x.de", false)]
    [InlineData("legal.email", "", true)]
    public void Email_validation(string key, string value, bool ok) =>
        Assert.Equal(ok, GameSettings.Validate(GameSettings.Find(key)!, value) is null);
}

[Collection("app")]
public class LegalPagesTests(TestApp app)
{
    private static readonly string[] Keys = ["legal.name", "legal.address", "legal.email", "legal.phone", "legal.extra", "legal.hosting", "ads.enabled"];

    private static async Task Reset(HttpClient a)
    {
        foreach (var k in Keys) await a.PutAsJsonAsync($"/api/admin/settings/{k}", new { value = "" });
    }

    [Fact]
    public async Task Incomplete_pages_warn_and_are_hidden_from_search_engines()
    {
        var a = await app.AdminAsync();
        var c = app.Anonymous();
        await Reset(a);
        foreach (var path in new[] { "/impressum", "/datenschutz" })
        {
            var r = await c.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.StartsWith("text/html", r.Content.Headers.ContentType!.ToString());
            var html = await r.Content.ReadAsStringAsync();
            Assert.Contains("noindex", html);
            Assert.Contains("Pflichtangaben fehlen", html);
            Assert.Contains("[Name fehlt]", html);
        }
    }

    [Fact]
    public async Task Pages_use_settings_escape_values_and_become_indexable()
    {
        var a = await app.AdminAsync();
        var c = app.Anonymous();
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/legal.name", new { value = "Max <b>Muster</b>" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/legal.address", new { value = "Musterstr. 1\n12345 Berlin\nDeutschland" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/legal.email", new { value = "kontakt@wordfinde.de" })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/legal.hosting", new { value = "Beispiel Hosting GmbH" })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await a.PutAsJsonAsync("/api/admin/settings/legal.email", new { value = "kein-mail" })).StatusCode);

            var imp = await c.GetStringAsync("/impressum");
            Assert.Contains("Max &lt;b&gt;Muster&lt;/b&gt;", imp);
            Assert.DoesNotContain("<b>Muster</b>", imp);
            Assert.Contains("Musterstr. 1<br>12345 Berlin<br>Deutschland", imp);
            Assert.Contains("mailto:kontakt@wordfinde.de", imp);
            Assert.Contains("index, follow", imp);
            Assert.DoesNotContain("Pflichtangaben fehlen", imp);
            Assert.Contains("<link rel=\"canonical\" href=\"http://localhost/impressum\">", imp);

            var ds = await c.GetStringAsync("/datenschutz");
            Assert.Contains("Beispiel Hosting GmbH", ds);
            Assert.Contains("Cloudflare", ds);
            Assert.Contains("180 Tagen", ds);
            Assert.Contains("keine IP-Adresse", ds);
            Assert.Contains("Derzeit wird keine Werbung eingeblendet", ds);
            Assert.DoesNotContain("Google AdSense", ds);

            Assert.Equal(HttpStatusCode.OK, (await a.PutAsJsonAsync("/api/admin/settings/ads.enabled", new { value = "1" })).StatusCode);
            ds = await c.GetStringAsync("/datenschutz");
            Assert.Contains("Google AdSense", ds);
            Assert.Contains("Cookie-Einstellungen", ds);
            Assert.DoesNotContain("Derzeit wird keine Werbung eingeblendet", ds);
        }
        finally { await Reset(a); }
    }

    [Fact]
    public async Task Sitemap_and_login_screen_link_to_the_legal_pages()
    {
        var c = app.Anonymous();
        var map = await c.GetStringAsync("/sitemap.xml");
        Assert.Contains("<loc>http://localhost/impressum</loc>", map);
        Assert.Contains("<loc>http://localhost/datenschutz</loc>", map);
        var home = await c.GetStringAsync("/");
        Assert.Contains("href=\"/impressum\"", home);
        Assert.Contains("href=\"/datenschutz\"", home);
    }
}
