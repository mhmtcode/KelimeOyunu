using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>KEL-137: 21. bölümden sonra her bölümde en az bir A1 ve bir A2 kelimesi.</summary>
[Collection("app")]
public class EasyWordsTests(TestApp app)
{
    private static void AssertEasy(LevelDto dto, int level, int wordCount)
    {
        var text = $"bölüm {level} ({dto.Kind}): {string.Join(", ", dto.Words.Select(w => $"{w.German} {w.Cefr}"))}";
        Assert.True(dto.Words.Any(w => w.Cefr == "A1"), "A1 yok, " + text);
        Assert.True(dto.Words.Any(w => w.Cefr == "A2"), "A2 yok, " + text);
        Assert.True(dto.Words.Count == wordCount, "eksik kelime, " + text);
    }

    [Theory]
    [InlineData("B2,B2,B1,B1,A2", 1, 1, "A1,A2,B2,B1,B1")]
    [InlineData("B2,B1,B1,B1,A2", 1, 1, "A1,A2,B2,B1,B1")]
    [InlineData("B2,B2", 1, 1, "A1,A2")]
    [InlineData("A2,B1", 1, 1, "A1,A2")]
    [InlineData("A1,A2,B1", 0, 0, "B1,A2,A1")]
    [InlineData("B2", 1, 1, "A1")]
    [InlineData("A2,A2,A2", 1, 1, "A1,A2,A2")]
    [InlineData("B2,B1,B1,A1,A1", 3, 2, "A1,A1,A1,A2,A2")]
    public void Reserve_makes_room_from_the_most_common_level(string plan, int a1, int a2, string expected) =>
        Assert.Equal(expected, string.Join(",", LevelGenerator.Reserve(plan.Split(','), new Dictionary<string, int> { ["A1"] = a1, ["A2"] = a2 })));

    [Fact]
    public async Task Every_level_from_21_to_500_has_A1_and_A2_for_a_new_player()
    {
        using var scope = app.Services.CreateScope();
        var gen = scope.ServiceProvider.GetRequiredService<LevelGenerator>();
        var settings = scope.ServiceProvider.GetRequiredService<GameSettings>();
        for (var level = 21; level <= 500; level++)
            AssertEasy(await gen.GenerateAsync(level, null), level, settings.WordCountFor(level));
    }

    /// <summary>Tekrarı gelmiş zor kelimeler ve sınav kelimeleri de kolay kelimenin yerini alamaz; bütün A1 kelimeleri öğrenilmiş olsa bile.</summary>
    [Fact]
    public async Task Hard_reviews_and_exhausted_A1_words_keep_the_rule()
    {
        var (_, id, _) = await app.PlayerAsync();
        var now = DateTime.UtcNow;
        HashSet<int> justSeen = [];
        await app.WithDbAsync(async db =>
        {
            var words = await db.Words.AsNoTracking().Where(w => w.IsActive).OrderBy(w => w.Id).ToListAsync();
            var a1 = words.Where(w => w.Cefr == "A1").ToList();
            var hard = words.Where(w => w.Cefr is "B1" or "B2" && w.German.Length <= 8).Take(100).ToList();
            // A1: hepsi öğrenilmiş, tekrarı gelmemiş; ilk 25 tanesi az önce görüldü
            db.LearnedWords.AddRange(a1.Select((w, i) => new LearnedWord
            { PlayerId = id, WordId = w.Id, TimesFound = 1, Box = 3, LastSeen = i < 25 ? now : now.AddDays(-30), NextReview = now.AddDays(20) }));
            justSeen = a1.Take(25).Select(w => w.Id).ToHashSet();
            // B1/B2: hepsi zorlanılmış ve tekrar zamanı gelmiş
            db.LearnedWords.AddRange(hard.Select(w => new LearnedWord
            { PlayerId = id, WordId = w.Id, TimesFound = 1, Box = 0, HardCount = 2, LastSeen = now.AddDays(-2), NextReview = now.AddDays(-1) }));
            // Sınavların baktığı son bölümlerde sadece zor kelimeler var
            for (var l = 90; l < 200; l++)
                db.LevelSessions.Add(new LevelSession
                {
                    Id = Guid.NewGuid().ToString("N"), PlayerId = id, LevelNo = l, StartedAt = now, CompletedAt = now,
                    WordIds = string.Join(',', hard.Skip(l % 10 * 5).Take(5).Select(w => w.Id))
                });
            await db.SaveChangesAsync();
        });

        using var scope = app.Services.CreateScope();
        var gen = scope.ServiceProvider.GetRequiredService<LevelGenerator>();
        var settings = scope.ServiceProvider.GetRequiredService<GameSettings>();
        var kinds = new HashSet<string>();
        for (var level = 100; level <= 200; level++)
        {
            var dto = await gen.GenerateAsync(level, id);
            kinds.Add(dto.Kind);
            AssertEasy(dto, level, settings.WordCountFor(level));
            Assert.DoesNotContain(dto.Words, w => justSeen.Contains(w.Id));
            Assert.Contains(dto.Words, w => w.Cefr is "B1" or "B2");
        }
        Assert.Equal(5, kinds.Count);   // normal, dinle, artikel, sınav, hız
    }

    [Fact]
    public async Task Minimums_come_from_the_panel_and_never_exceed_the_word_count()
    {
        using var scope = app.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<GameSettings>();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        Assert.Empty(settings.EasyWordsFor(20));
        Assert.Equal(1, settings.EasyWordsFor(21)["A1"]);
        try
        {
            await settings.SetAsync(db, "level.minA1", "3");
            await settings.SetAsync(db, "level.minA2", "3");
            Assert.Equal((3, 2), (settings.EasyWordsFor(120)["A1"], settings.EasyWordsFor(120)["A2"]));
            await settings.SetAsync(db, "level.minA1", "0");
            await settings.SetAsync(db, "level.minA2", "0");
            var gen = scope.ServiceProvider.GetRequiredService<LevelGenerator>();
            var withA1 = 0;
            for (var i = 0; i < 40; i++) if ((await gen.GenerateAsync(311, null)).Words.Any(w => w.Cefr == "A1")) withA1++;
            Assert.True(withA1 < 30, $"40 bölümün {withA1} tanesinde A1 var");   // karışımda %5 A1: beklenen yaklaşık 10
        }
        finally
        {
            await settings.SetAsync(db, "level.minA1", null);
            await settings.SetAsync(db, "level.minA2", null);
        }
    }
}
