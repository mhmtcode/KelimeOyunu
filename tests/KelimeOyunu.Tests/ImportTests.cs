using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using KelimeOyunu.Admin;
using Microsoft.EntityFrameworkCore;
using MiniExcelLibs;

namespace KelimeOyunu.Tests;

[Collection("app")]
public class ImportTests(TestApp app)
{
    static async Task<JsonElement> Preview(HttpClient c, byte[] bytes, string fileName)
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(bytes), "file", fileName } };
        var r = await c.PostAsync("/api/admin/import/preview", form);
        var j = await r.ReadJson();
        Assert.True(r.IsSuccessStatusCode, j.ToString());
        return j;
    }
    static int N(JsonElement p, string key) => p.GetProperty("summary").GetProperty(key).GetInt32();
    static string Unique() => "Prüf" + new string(Guid.NewGuid().ToString("N").Where(char.IsLetter).Take(6).ToArray());

    [Fact]
    public async Task Csv_preview_finds_new_errors_duplicates_and_formulas()
    {
        var c = await app.AdminAsync();
        var a = Unique();
        var csv = $"Seviye;Artikel;Almanca;Türkçe;Tür\nA2;die;{a};deneme;isim\nA2;die;{a};tekrar;isim\nA1;;=HYPERLINK(\"http://x\");formül;diğer\nA1;das;zwei Wort;iki;isim\n";
        var p = await Preview(c, Encoding.UTF8.GetBytes(csv), "t.csv");
        Assert.Equal((1, 1, 2), (N(p, "new"), N(p, "duplicate"), N(p, "error")));

        // Hatalı satır varken "hiçbirini yükleme" seçilirse veritabanına bir şey yazılmaz
        var id = p.GetProperty("previewId").GetString();
        var abort = await c.PostAsJsonAsync($"/api/admin/import/{id}/apply", new { existing = "skip", onErrors = "abort" });
        Assert.Equal(HttpStatusCode.BadRequest, abort.StatusCode);
        Assert.False(app.WithDb(db => db.Words.Any(w => w.German == a)));

        // Hatalı satırlar raporu: formül hücresi metin olarak (başında ') iner
        var errCsv = await (await c.GetAsync($"/api/admin/import/{id}/errors?format=csv")).Content.ReadAsStringAsync();
        Assert.Contains("'=HYPERLINK", errCsv);
    }

    [Fact]
    public async Task Comma_csv_in_windows_1252_is_read()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var c = await app.AdminAsync();
        var bytes = Encoding.GetEncoding(1252).GetBytes("german,turkish,level,article,type\nPrüfkäse,deneme peyniri,A2,der,N\n");
        var p = await Preview(c, bytes, "eski.csv");
        Assert.Equal(1, N(p, "new"));
        Assert.Equal("Prüfkäse", p.GetProperty("rows")[0].GetProperty("word").GetProperty("german").GetString());
    }

    [Fact]
    public async Task Xlsx_import_apply_and_revert()
    {
        var c = await app.AdminAsync();
        var a = Unique();
        var ms = new MemoryStream();
        ms.SaveAs(new[] { new Dictionary<string, object> { ["Seviye"] = "B1", ["Artikel"] = "das", ["Almanca"] = a, ["Türkçe"] = "deneme", ["Tür"] = "isim", ["Konu"] = "Test" } });
        var p = await Preview(c, ms.ToArray(), "liste.xlsx");
        Assert.Equal(1, N(p, "new"));

        var apply = await (await c.PostAsJsonAsync($"/api/admin/import/{p.GetProperty("previewId").GetString()}/apply", new { existing = "skip", onErrors = "skip", active = true })).ReadJson();
        Assert.Equal(1, apply.GetProperty("added").GetInt32());
        Assert.StartsWith("kelimeoyunu-", apply.GetProperty("backup").GetString());   // önce yedek alındı
        var batch = apply.GetProperty("batchId").GetInt32();
        Assert.True(app.WithDb(db => db.Words.Any(w => w.German == a && w.ImportBatchId == batch)));

        var revert = await (await c.PostAsync($"/api/admin/import/{batch}/revert", null)).ReadJson();
        Assert.Equal(1, revert.GetProperty("deleted").GetInt32());
        Assert.False(app.WithDb(db => db.Words.Any(w => w.German == a)));
        Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync($"/api/admin/import/{batch}/revert", null)).StatusCode);
    }

    [Fact]
    public async Task Fake_xlsx_and_old_xls_are_rejected()
    {
        var c = await app.AdminAsync();
        foreach (var name in new[] { "x.xlsx", "x.xls", "x.exe" })
        {
            using var form = new MultipartFormDataContent { { new ByteArrayContent("merhaba"u8.ToArray()), "file", name } };
            Assert.Equal(HttpStatusCode.BadRequest, (await c.PostAsync("/api/admin/import/preview", form)).StatusCode);
        }
    }

    [Theory]
    [InlineData("xlsx")]
    [InlineData("csv")]
    [InlineData("txt")]
    public async Task Export_then_import_gives_all_same(string format)
    {
        var c = await app.AdminAsync();
        var bytes = await c.GetByteArrayAsync($"/api/admin/words/export?format={format}&cefr=A1&active=1");
        var p = await Preview(c, bytes, format == "txt" ? "kelimeler.txt" : "export." + format);
        var active = app.WithDb(db => db.Words.Count(w => w.Cefr == "A1" && w.IsActive));
        Assert.Equal(active, N(p, "same"));
        Assert.Equal(0, N(p, "new") + N(p, "update") + N(p, "error"));
    }

    [Fact]
    public void Csv_writer_escapes_formula_cells() => Assert.Equal("'=1+1", AdminWordsApi.Safe("=1+1"));
}
