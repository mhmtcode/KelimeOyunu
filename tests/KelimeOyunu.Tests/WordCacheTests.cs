using System.Diagnostics;
using System.Net.Http.Json;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-103: kelime listesi bellekte; KEL-104: seviye karışımı.</summary>
[Collection("app")]
public class WordCacheTests(TestApp app)
{
    private Task<WordCache.Snapshot> Snapshot() => app.Services.GetRequiredService<WordCache>().GetAsync();

    /// <summary>EF Core'un çalıştırdığı SQL komutlarını toplar.</summary>
    private sealed class SqlLog : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        public readonly List<string> Sql = [];
        private readonly List<IDisposable> _subs = [];
        public SqlLog() => _subs.Add(DiagnosticListener.AllListeners.Subscribe(this));
        public void OnNext(DiagnosticListener l) { if (l.Name == DbLoggerCategory.Name) _subs.Add(l.Subscribe(this)); }
        public void OnNext(KeyValuePair<string, object?> e)
        {
            if (e.Value is CommandEventData c && e.Key == RelationalEventId.CommandExecuting.Name) lock (Sql) Sql.Add(c.Command.CommandText);
        }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
        public void Dispose() => _subs.ForEach(s => s.Dispose());
    }

    [Fact]
    public async Task Second_level_request_does_not_read_the_word_table()
    {
        var (c, _, _) = await app.PlayerAsync();
        (await c.GetAsync("/api/levels/1")).EnsureSuccessStatusCode();
        using var log = new SqlLog();
        (await c.GetAsync("/api/levels/1")).EnsureSuccessStatusCode();
        Assert.NotEmpty(log.Sql);   // dinleyici çalışıyor (oyuncu ve oturum sorguları)
        Assert.DoesNotContain(log.Sql, s => s.Contains("FROM \"Words\""));
    }

    [Fact]
    public async Task Panel_changes_are_visible_at_once()
    {
        var admin = await app.AdminAsync();
        await Snapshot();
        var german = "Testspeicher" + (char)('a' + Random.Shared.Next(26));
        object Body(string turkish, bool active) => new { cefr = "B2", type = "N", article = "der", german, turkish, isActive = active };

        (await admin.PostAsJsonAsync("/api/admin/words", Body("önbellek", true))).EnsureSuccessStatusCode();
        var w = (await Snapshot()).ById.Values.Single(x => x.German == german);

        (await admin.PutAsJsonAsync($"/api/admin/words/{w.Id}", Body("ara bellek", true))).EnsureSuccessStatusCode();
        Assert.Equal("ara bellek", (await Snapshot()).ById[w.Id].Turkish);

        (await admin.PutAsJsonAsync($"/api/admin/words/{w.Id}", Body("ara bellek", false))).EnsureSuccessStatusCode();
        Assert.False((await Snapshot()).ById.ContainsKey(w.Id));

        (await admin.PutAsJsonAsync($"/api/admin/words/{w.Id}", Body("ara bellek", true))).EnsureSuccessStatusCode();
        Assert.Contains((await Snapshot()).ByCefr["B2"], x => x.Id == w.Id);

        (await admin.DeleteAsync($"/api/admin/words/{w.Id}")).EnsureSuccessStatusCode();
        Assert.False((await Snapshot()).ById.ContainsKey(w.Id));
    }

    /// <summary>İçe aktarma işlem içinde kaydeder: onaydan önce yüklenen eski liste, onaydan sonra kalmamalı.</summary>
    [Fact]
    public async Task Changes_inside_a_transaction_refresh_the_list_after_commit()
    {
        var id = (await Snapshot()).ById.Values.First(w => w.Cefr == "A1").Id;
        await app.WithDbAsync(async db =>
        {
            await using var tx = await db.Database.BeginTransactionAsync();
            (await db.Words.FindAsync(id))!.IsActive = false;
            await db.SaveChangesAsync();
            Assert.True((await Snapshot()).ById.ContainsKey(id));
            await tx.CommitAsync();
        });
        Assert.False((await Snapshot()).ById.ContainsKey(id));
        await app.WithDbAsync(async db => { (await db.Words.FindAsync(id))!.IsActive = true; await db.SaveChangesAsync(); });
        Assert.True((await Snapshot()).ById.ContainsKey(id));
    }

    [Fact]
    public async Task Unrelated_saves_keep_the_list()
    {
        var before = await Snapshot();
        await app.PlayerAsync();
        Assert.Same(before, await Snapshot());
    }

    [Theory]
    [InlineData(65), InlineData(75), InlineData(90), InlineData(120)]
    public void Level_plan_matches_the_configured_mix(int level)
    {
        var mix = LevelGenerator.MixFor(level);
        var rng = new Random(42);
        const int runs = 20000;
        var total = mix.Keys.ToDictionary(k => k, _ => 0);
        for (var i = 0; i < runs; i++)
        {
            var plan = LevelGenerator.Distribute(mix, 6, rng);
            Assert.Equal(6, plan.Count);
            foreach (var c in plan) total[c]++;
        }
        foreach (var (cefr, pct) in mix) Assert.InRange(total[cefr] * 100.0 / (runs * 6), pct - 1, pct + 1);
    }

    [Fact]
    public async Task Endless_levels_bring_B2_words()
    {
        using var scope = app.Services.CreateScope();
        var gen = scope.ServiceProvider.GetRequiredService<LevelGenerator>();
        var withB2 = 0;
        for (var i = 0; i < 100; i++) if ((await gen.GenerateAsync(310, null)).Words.Any(w => w.Cefr == "B2")) withB2++;
        Assert.InRange(withB2, 60, 100);   // 5 kelimede %30 B2, A1/A2 yerleri ayrıldıktan sonra
    }
}
