using System.Net;
using System.Net.Http.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace KelimeOyunu.Tests;

public class WordValidatorTests
{
    static WordValidator.Result V(string? cefr, string? type, string? article, string? german, string? turkish) =>
        WordValidator.Validate(new(cefr, type, article, german, turkish));

    [Theory]
    [InlineData("Tisch", true)]
    [InlineData("Straße", true)]
    [InlineData("Brötchen", true)]
    [InlineData("Café", true)]
    [InlineData("A", false)]                        // 1 harf
    [InlineData("Lebensmittelgeschäft", false)]     // 20 harf: karolara sığmaz
    [InlineData("zwei Wort", false)]
    [InlineData("E-Mail", false)]
    [InlineData("=HYPERLINK", false)]
    public void Playable_german(string word, bool ok) => Assert.Equal(ok, WordValidator.IsPlayableGerman(word));

    [Fact]
    public void Noun_needs_article_and_is_capitalized()
    {
        Assert.False(V("A1", "N", null, "tisch", "masa").Ok);
        var r = V("a1", "isim", "der", "tisch", " masa ");
        Assert.True(r.Ok, string.Join(", ", r.Errors));
        Assert.Equal(("A1", "N", "der", "Tisch", "masa"), (r.Cefr, r.Type, r.Article, r.German, r.Turkish));
    }

    [Fact]
    public void Article_only_for_nouns_and_article_can_be_written_with_the_word()
    {
        Assert.False(V("A2", "V", "der", "gehen", "gitmek").Ok);
        var r = V("A2", "N", null, "die Lampe", "lamba");
        Assert.True(r.Ok, string.Join(", ", r.Errors));
        Assert.Equal(("die", "Lampe"), (r.Article, r.German));
    }

    [Fact]
    public void Level_and_turkish_are_required()
    {
        var r = V("C1", "N", "das", "Haus", "");
        Assert.False(r.Ok);
        Assert.Equal(2, r.Errors.Count);
    }

    [Fact]
    public void Text_fold_makes_umlauts_searchable() => Assert.Equal(TextFold.Fold("Straße"), TextFold.Fold("strasse"));
}

[Collection("app")]
public class AdminWordTests(TestApp app)
{
    [Fact]
    public async Task Create_rejects_duplicates_and_seeder_keeps_admin_edits()
    {
        var c = await app.AdminAsync();
        var r = await c.PostAsJsonAsync("/api/admin/words", new { cefr = "A2", type = "N", article = "der", german = "Prüfstuhl", turkish = "test sandalyesi" });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var dup = await c.PostAsJsonAsync("/api/admin/words", new { cefr = "B1", type = "N", article = "der", german = "prüfstuhl", turkish = "x" });
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);

        // kelimeler.txt'den gelen bir kelimeyi panelden düzenle, sonra seed'i tekrar çalıştır: düzenleme kalmalı
        var seedWord = app.WithDb(db => db.Words.AsNoTracking().First(w => w.Source == "Seed" && w.Article == "der"));
        var put = await c.PutAsJsonAsync($"/api/admin/words/{seedWord.Id}", new
        {
            seedWord.Cefr, seedWord.Type, seedWord.Article, seedWord.German, turkish = "panelden değişti", seedWord.Topic, isActive = true,
        });
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        await app.WithDbAsync(db => WordSeeder.SeedAsync(db, Path.Combine(FindRoot(), "Data", "kelimeler.txt"), NullLogger.Instance));
        Assert.Equal("panelden değişti", app.WithDb(db => db.Words.AsNoTracking().First(w => w.Id == seedWord.Id).Turkish));

        // kelimeler.txt'den gelen kelime silinmez, pasif yapılır
        var del = await (await c.DeleteAsync($"/api/admin/words/{seedWord.Id}")).ReadJson();
        Assert.Equal("deactivated", del.GetProperty("result").GetString());
        Assert.False(app.WithDb(db => db.Words.AsNoTracking().First(w => w.Id == seedWord.Id).IsActive));
    }

    internal static string FindRoot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "KelimeOyunu.csproj"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Proje klasörü bulunamadı");
    }
}
