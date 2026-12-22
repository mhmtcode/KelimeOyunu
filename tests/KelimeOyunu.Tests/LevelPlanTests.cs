using KelimeOyunu.Services;
using Microsoft.Extensions.DependencyInjection;

namespace KelimeOyunu.Tests;

/// <summary>A1 ve A2 aşamaları 2 katına çıktı: 1–20 A1, 21–40 A1–A2, 41–70 A2–B1, 71–85 B1, 86–105 B1–B2, 106–135 B2.</summary>
public class LevelPlanUnitTests
{
    [Theory]
    [InlineData(1, "A1"), InlineData(20, "A1"), InlineData(21, "A2"), InlineData(70, "A2")]
    [InlineData(71, "B1"), InlineData(105, "B1"), InlineData(106, "B2"), InlineData(500, "B2")]
    public void Cefr_badge_follows_new_stages(int level, string cefr) => Assert.Equal(cefr, LevelGenerator.CefrOf(level));

    [Theory]
    [InlineData(1, 1), InlineData(2, 1), InlineData(20, 10), InlineData(21, 11), InlineData(40, 20),
     InlineData(41, 21), InlineData(70, 35), InlineData(71, 36), InlineData(135, 100)]
    public void Difficulty_curve_keeps_old_steepness(int level, int equivalent) => Assert.Equal(equivalent, LevelGenerator.DifficultyLevel(level));

    [Fact]
    public void Difficulty_never_decreases_between_levels()
    {
        for (var l = 1; l < 300; l++)
            Assert.True(LevelGenerator.DifficultyLevel(l + 1) >= LevelGenerator.DifficultyLevel(l), $"bölüm {l}");
    }

    [Fact]
    public void Stage_names_cover_every_level()
    {
        Assert.Equal("A1 · Başlangıç", LevelGenerator.StageName(20));
        Assert.Equal("A1–A2 · Temel", LevelGenerator.StageName(21));
        Assert.Equal("A2–B1 · Günlük Hayat", LevelGenerator.StageName(41));
        Assert.Equal("B1 · DTZ Hazırlık", LevelGenerator.StageName(71));
        Assert.Equal("B1–B2 · İleri", LevelGenerator.StageName(86));
        Assert.Equal("B2 · Usta", LevelGenerator.StageName(106));
    }

    [Fact]
    public void Default_settings_match_the_static_fallbacks()
    {
        var mix = GameSettings.Find("level.mix")!.Default;
        var counts = GameSettings.Find("level.wordCount")!.Default;
        var parsed = GameSettings.ParseMix(mix);
        var words = GameSettings.ParseCounts(counts, 2, 8);
        for (var level = 1; level <= 140; level++)
        {
            Assert.Equal(LevelGenerator.MixFor(level), parsed.First(r => level <= r.Upto).Value);
            Assert.Equal(LevelGenerator.WordCountFor(level), words.First(r => level <= r.Upto).Value);
        }
    }
}

[Collection("app")]
public class LevelPlanTests(TestApp app)
{
    [Theory]
    [InlineData(1, 3), InlineData(3, 3), InlineData(4, 4), InlineData(24, 4), InlineData(25, 5), InlineData(60, 5), InlineData(61, 6)]
    public async Task Word_counts_follow_the_new_stages(int level, int wordCount)
    {
        using var scope = app.Services.CreateScope();
        Assert.Equal(wordCount, scope.ServiceProvider.GetRequiredService<GameSettings>().WordCountFor(level));
    }

    /// <summary>KEL-80: harf sınırı kelime sayısını düşürmemeli (kelimeler.txt'in tamamıyla, her bölüm 40 kez).</summary>
    [Theory]
    [InlineData(1), InlineData(4), InlineData(7), InlineData(10), InlineData(25), InlineData(45), InlineData(61), InlineData(75), InlineData(90), InlineData(120), InlineData(300)]
    public async Task Levels_reach_the_configured_word_count(int level)
    {
        using var scope = app.Services.CreateScope();
        var settings = scope.ServiceProvider.GetRequiredService<GameSettings>();
        var gen = scope.ServiceProvider.GetRequiredService<LevelGenerator>();
        var full = 0;
        for (var i = 0; i < 40; i++)
        {
            var dto = await gen.GenerateAsync(level, null);
            Assert.True(dto.Tiles.Count <= settings.MaxTotalLetters(level));
            if (dto.Words.Count == settings.WordCountFor(level)) full++;
        }
        Assert.True(full >= 38, $"bölüm {level}: 40 denemenin {full} tanesi tam");
    }

    [Fact]
    public async Task First_twenty_levels_are_pure_A1_and_level_21_brings_A2()
    {
        using var scope = app.Services.CreateScope();
        var gen = scope.ServiceProvider.GetRequiredService<LevelGenerator>();
        for (var level = 1; level <= 20; level++)
            Assert.All((await gen.GenerateAsync(level, null)).Words, w => Assert.Equal("A1", w.Cefr));
        var a2 = 0;
        for (var i = 0; i < 20; i++) a2 += (await gen.GenerateAsync(30, null)).Words.Count(w => w.Cefr == "A2");
        Assert.True(a2 > 0, "30. bölümde A2 kelimesi çıkmalı");
        for (var i = 0; i < 20; i++) Assert.DoesNotContain((await gen.GenerateAsync(40, null)).Words, w => w.Cefr is "B1" or "B2");
    }
}
