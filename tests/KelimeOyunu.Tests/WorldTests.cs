using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace KelimeOyunu.Tests;

/// <summary>KEL-83: konu dünyaları, dünya sandığı ve DTZ ilerlemesi.</summary>
[Collection("app")]
public class WorldTests(TestApp app, ITestOutputHelper output)
{
    [Fact]
    public void Worlds_cover_levels_1_to_300_without_gaps()
    {
        var next = 1;
        foreach (var w in Worlds.All)
        {
            Assert.Equal(next, w.From);
            Assert.InRange(w.To - w.From + 1, 10, 15);
            next = w.To + 1;
        }
        Assert.Equal(301, next);
        Assert.Equal((0, 0, 1, 11, 12, 23, -1), (Worlds.IndexOf(1), Worlds.IndexOf(10), Worlds.IndexOf(11), Worlds.IndexOf(135), Worlds.IndexOf(136), Worlds.IndexOf(300), Worlds.IndexOf(301)));
    }

    [Fact]
    public void Map_in_the_game_shows_the_same_worlds()
    {
        var root = app.Services.GetRequiredService<IWebHostEnvironment>().WebRootPath;
        var js = File.ReadAllText(Path.Combine(root, "js", "game.js"));
        var found = Regex.Matches(js, "\\{ from: (\\d+), to: (\\d+), name: \"([^\"]+)\"").Select(m => (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value), m.Groups[3].Value));
        Assert.Equal(Worlds.All.Select(w => (w.From, w.To, w.Name)), found);
    }

    [Fact]
    public async Task Every_topic_exists_in_the_word_list()
    {
        var topics = (await app.Services.GetRequiredService<WordCache>().GetAsync()).ById.Values.Select(w => w.Topic).ToHashSet();
        Assert.All(Worlds.All.SelectMany(w => w.Topics), t => Assert.Contains(t, topics));
    }

    /// <summary>
    /// KEL-126: sanal oyuncu haritanın tamamını günde 8 bölümle oynar, tekrar kelimeleri de zamanı gelince araya girer.
    /// </summary>
    [Fact]
    public async Task The_map_teaches_enough_different_words()
    {
        var (_, id, _) = await app.PlayerAsync();
        var seen = new Dictionary<int, string>();
        int frequent = 0, longWords = 0, atOldEnd = 0;
        for (var level = 1; level <= 300; level++)
        {
            using var scope = app.Services.CreateScope();
            var dto = await scope.ServiceProvider.GetRequiredService<LevelGenerator>().GenerateAsync(level, id);
            Assert.Equal(scope.ServiceProvider.GetRequiredService<GameSettings>().WordCountFor(level), dto.Words.Count);
            await app.WithDbAsync(async db =>
            {
                foreach (var w in dto.Words)
                {
                    var known = await db.LearnedWords.FindAsync(id, w.Id);
                    if (known is null) db.LearnedWords.Add(known = new LearnedWord { PlayerId = id, WordId = w.Id });
                    SpacedRepetition.Apply(known, hard: known.TimesFound++ == 0 && w.Id % 6 == 0, DateTime.UtcNow);   // altı kelimeden biri ilk seferde zor gelir
                    if (!seen.TryAdd(w.Id, w.Cefr)) continue;
                    if (WordFrequency.Of(w.German) <= 2) frequent++;
                    if (w.German.Length >= 10) longWords++;
                }
                await db.SaveChangesAsync();
                // 8 bölümde bir gün geçer
                if (level % 8 == 0) await db.LearnedWords.Where(l => l.PlayerId == id).ExecuteUpdateAsync(u => u.SetProperty(l => l.NextReview, l => l.NextReview.AddDays(-1)));
            });
            if (level == 135) atOldEnd = seen.Count;
        }
        var a2 = seen.Values.Count(c => c == "A2");
        output.WriteLine($"135. bölüm: {atOldEnd}, 300. bölüm: {seen.Count} kelime (A1 {seen.Values.Count(c => c == "A1")}, A2 {a2}, B1 {seen.Values.Count(c => c == "B1")}), sık {frequent}, 10+ harf {longWords}");
        Assert.True(seen.Count >= 900 && a2 >= 500, $"{seen.Count} kelime, {a2} A2");
    }

    /// <summary>Bir oyuncu haritayı sırayla bitirir: yeni kelimelerin çoğu dünyanın konusundan gelmeli.</summary>
    [Fact]
    public async Task Most_new_words_come_from_the_topic_of_the_world()
    {
        var (_, id, _) = await app.PlayerAsync();
        var words = (await app.Services.GetRequiredService<WordCache>().GetAsync()).ById;
        int allFresh = 0, allOnTopic = 0;
        foreach (var world in Worlds.All)
        {
            int fresh = 0, onTopic = 0;
            for (var level = world.From; level <= world.To; level++)
            {
                using var scope = app.Services.CreateScope();
                var dto = await scope.ServiceProvider.GetRequiredService<LevelGenerator>().GenerateAsync(level, id);
                Assert.Equal(world.Name, dto.Stage);
                var added = dto.Words.Where(w => !w.IsReview).ToList();
                fresh += added.Count;
                onTopic += added.Count(w => world.Topics.Contains(words[w.Id].Topic));
                await app.WithDbAsync(async db =>
                {
                    db.LearnedWords.AddRange(added.Select(w => new LearnedWord { PlayerId = id, WordId = w.Id, TimesFound = 1, Box = 1, NextReview = DateTime.UtcNow.AddDays(1) }));
                    await db.SaveChangesAsync();
                });
            }
            output.WriteLine($"{world.Name}: {onTopic}/{fresh} = %{100 * onTopic / Math.Max(1, fresh)}");
            // Seçim rastgele: ilk yarıda beklenen %70 ve üstü; ikinci yarıda aynı konular ikinci kez geldiği için %50 ve üstü
            Assert.True(onTopic * 100 >= fresh * (world.From > 135 ? 33 : 45), $"{world.Name}: {onTopic}/{fresh}");
            allFresh += fresh; allOnTopic += onTopic;
        }
        Assert.True(allOnTopic * 100 >= allFresh * 60, $"Toplam: {allOnTopic}/{allFresh}");
    }

    [Fact]
    public async Task Progress_counts_words_found_without_trouble_up_to_B1()
    {
        var (c, id, _) = await app.PlayerAsync();
        var all = (await app.Services.GetRequiredService<WordCache>().GetAsync()).ById.Values;
        var family = all.First(w => w.Topic == "Familie" && w.Cefr == "A1");
        var hard = all.First(w => w.Topic == "Familie" && w.Cefr == "A2");
        var b2 = all.First(w => w.Topic == "Arbeit" && w.Cefr == "B2");
        await app.WithDbAsync(async db =>
        {
            db.LearnedWords.AddRange(
                new LearnedWord { PlayerId = id, WordId = family.Id, TimesFound = 1, Box = 1 },
                new LearnedWord { PlayerId = id, WordId = hard.Id, TimesFound = 1, Box = 0 },
                new LearnedWord { PlayerId = id, WordId = b2.Id, TimesFound = 1, Box = 2 });
            await db.SaveChangesAsync();
        });
        var d = await c.GetFromJsonAsync<JsonElement>("/api/players/me/worlds");
        Assert.Equal(1, d.GetProperty("dtz").GetProperty("known").GetInt32());
        Assert.Equal(all.Count(w => w.Cefr != "B2"), d.GetProperty("dtz").GetProperty("total").GetInt32());
        var worlds = d.GetProperty("worlds").EnumerateArray().Select(w => w.GetProperty("words").GetInt32()).ToArray();
        Assert.Equal((1, 1, 0, 1), (worlds[0], worlds[6], worlds[1], worlds[7]));   // Familie iki dünyada da var; B2 iş kelimesi İş hayatı'nda
        Assert.Equal(HttpStatusCode.Unauthorized, (await app.Anonymous().GetAsync("/api/players/me/worlds")).StatusCode);
    }

    [Fact]
    public async Task Last_level_of_a_world_reports_its_end_only_the_first_time()
    {
        var (c, id, _) = await app.PlayerAsync();
        await app.WithDbAsync(db => db.Players.Where(p => p.Id == id).ExecuteUpdateAsync(u => u.SetProperty(p => p.UnlockedLevel, 10)));
        async Task<bool> Play(int level)
        {
            var dto = await c.GetFromJsonAsync<JsonElement>($"/api/levels/{level}");
            var r = await c.PostAsJsonAsync($"/api/levels/{level}/complete", new
            {
                sessionId = dto.GetProperty("sessionId").GetString(), hintsUsed = 0, seconds = 5,
                results = dto.GetProperty("words").EnumerateArray().Select((w, i) => new { wordId = w.GetProperty("id").GetInt32(), hinted = false, seconds = 1, solvedAtMs = 10 + i }),
            });
            return (await r.EnsureSuccessStatusCode().ReadJson()).GetProperty("worldDone").GetBoolean();
        }
        Assert.False(await Play(9));
        Assert.True(await Play(10));
        Assert.False(await Play(10));
        Assert.False(await Play(11));
    }
}
