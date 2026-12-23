using System.Net;
using System.Net.Http.Json;
using KelimeOyunu.Services;

namespace KelimeOyunu.Tests;

[Collection("app")]
public class ContentPagesTests(TestApp app)
{
    public static TheoryData<string> Slugs => new(ContentPages.Topics.Select(t => t.Slug));

    [Theory]
    [MemberData(nameof(Slugs))]
    public async Task Topic_page_lists_words_examples_and_is_indexable(string slug)
    {
        var html = await app.Anonymous().GetStringAsync("/almanca-kelimeler/" + slug);
        Assert.Contains("index, follow", html);
        Assert.DoesNotContain("noindex", html);
        Assert.Contains($"<link rel=\"canonical\" href=\"http://localhost/almanca-kelimeler/{slug}\">", html);
        Assert.Contains("A1 kelimeleri", html);
        Assert.Contains("Örnek cümleler", html);
        Assert.True(html.Split("<tr><td>").Length > 40, "Liste çok kısa");
    }

    [Fact]
    public async Task Index_links_to_every_topic_and_unknown_topic_is_404()
    {
        var c = app.Anonymous();
        var html = await c.GetStringAsync("/almanca-kelimeler");
        foreach (var t in ContentPages.Topics) Assert.Contains($"href=\"/almanca-kelimeler/{t.Slug}\"", html);
        Assert.Equal(HttpStatusCode.NotFound, (await c.GetAsync("/almanca-kelimeler/yok")).StatusCode);
    }

    [Fact]
    public async Task Contact_page_and_its_sitemap_entry_follow_the_email_setting()
    {
        var a = await app.AdminAsync();
        var c = app.Anonymous();
        try
        {
            await a.PutAsJsonAsync("/api/admin/settings/legal.email", new { value = "" });
            Assert.Contains("noindex", await c.GetStringAsync("/iletisim"));
            Assert.DoesNotContain("/iletisim</loc>", await c.GetStringAsync("/sitemap.xml"));

            await a.PutAsJsonAsync("/api/admin/settings/legal.email", new { value = "kontakt@wordfinde.de" });
            var html = await c.GetStringAsync("/iletisim");
            Assert.Contains("mailto:kontakt@wordfinde.de", html);
            Assert.DoesNotContain("noindex", html);
            Assert.Contains("/iletisim</loc>", await c.GetStringAsync("/sitemap.xml"));
        }
        finally { await a.PutAsJsonAsync("/api/admin/settings/legal.email", new { value = "" }); }
    }

    [Fact]
    public async Task Sitemap_is_valid_and_home_links_to_the_pages()
    {
        var c = app.Anonymous();
        var map = System.Xml.Linq.XDocument.Parse(await c.GetStringAsync("/sitemap.xml"));
        var locs = map.Descendants().Where(e => e.Name.LocalName == "loc").Select(e => e.Value).ToList();
        Assert.Equal(locs.Count, locs.Distinct().Count());
        Assert.Contains("http://localhost/hakkimizda", locs);
        foreach (var t in ContentPages.Topics) Assert.Contains("http://localhost/almanca-kelimeler/" + t.Slug, locs);
        var home = await c.GetStringAsync("/");
        foreach (var p in new[] { "/almanca-kelimeler", "/hakkimizda", "/iletisim" })
        {
            Assert.Contains($"href=\"{p}\"", home);
            Assert.Equal(HttpStatusCode.OK, (await c.GetAsync(p)).StatusCode);
        }
    }
}
