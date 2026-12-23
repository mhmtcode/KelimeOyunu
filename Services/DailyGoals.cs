using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-18: günlük seri ve günlük hedef. Gün, Stats:TimeZone saat dilimine göre (varsayılan Almanya) değişir.
/// Bir günde en az bir bölüm bitiren oyuncunun serisi bir artar; bir gün atlanırsa seri 1'den başlar.
/// Günlük hedefe (3 bölüm bitirmek YA DA 15 kelime bulmak, hangisi önce olursa) ulaşınca ödül altını
/// bir kez, kendiliğinden verilir. KEL-85: bu hedef bronz kademedir; gümüş (8 bölüm) ve altın (5 tekrar kelimesi) ayrı ödül verir.
/// "Ya da": ilk bölümlerde az kelime olduğu için yeni oyuncu da hedefe ulaşabilsin.
/// </summary>
public sealed class DailyGoals(GameSettings settings, IConfiguration config)
{
    public const int MaxStreakBonusDays = 7;
    public const int GiftShieldEvery = 7;   // her 7 günlük seride bir seri koruma hediye
    public static readonly int[] Milestones = [3, 7, 14, 30];   // özel kutlama ekranı

    private TimeZoneInfo Zone => StatsService.FindZone(config.GetValue("Stats:TimeZone", "Europe/Berlin")!);

    public DateTime LocalTime(DateTime utcNow) => TimeZoneInfo.ConvertTimeFromUtc(utcNow, Zone);
    public DateOnly Today(DateTime? utcNow = null) => DateOnly.FromDateTime(LocalTime(utcNow ?? DateTime.UtcNow));

    public DateTime StartOfDayUtc(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), Zone);

    /// <summary>Bugün dahil geçerli seri: atlanan günler seri korumadan fazlaysa seri kopmuştur (0).</summary>
    public static int EffectiveStreak(Player p, DateOnly today) =>
        MissedDays(p, today) <= p.StreakShields ? p.StreakDays : 0;

    /// <summary>Son oynanan günle bugün arasında oynanmayan gün sayısı (bugün hariç).</summary>
    static int MissedDays(Player p, DateOnly today) =>
        p.LastStreakDate is { } d ? Math.Max(0, today.DayNumber - d.DayNumber - 1) : int.MaxValue;

    public int RewardFor(int streak) =>
        settings.Int("daily.reward") + Math.Min(streak, MaxStreakBonusDays) * settings.Int("daily.streakBonus");

    /// <summary>KEL-85: günlük hedefin bir kademesi. Granted = şu anda verilen altın.</summary>
    public record Tier(string Key, int Have, int Need, int Reward, bool Claimed, int Granted = 0);

    private List<Tier> ExtraTiers(DailyProgress? d, int silver = 0, int gold = 0) =>
    [
        new("silver", d?.Levels ?? 0, settings.Int("daily.silverLevels"), settings.Int("daily.silverReward"), d?.SilverAt is not null, silver),
        new("gold", d?.Repeats ?? 0, settings.Int("daily.goldWords"), settings.Int("daily.goldReward"), d?.GoldAt is not null, gold),
    ];

    /// <summary>Kelime altın kademeye sayılır mı? Daha önce bulunmuş, tekrar zamanı gelmiş ve bu kez zorlanılmamış olmalı.
    /// <see cref="SpacedRepetition.Apply"/> çağrılmadan önce sorulur.</summary>
    public static bool IsRepeat(LearnedWord lw, bool hard, DateTime now) => !hard && lw.TimesFound > 0 && lw.NextReview <= now;

    public record Outcome(int Streak, int BestStreak, bool StreakUp, int Levels, int Words, int GoalLevels, int GoalWords,
                          bool Reached, bool Claimed, int Reward, int RewardGranted,
                          int Shields = 0, int ShieldsUsed = 0,
                          IReadOnlyList<Tier>? Tiers = null, bool GiftShield = false, bool Milestone = false);

    /// <summary>Bölüm bitince çağrılır (SaveChanges çağıran yapar). Seriyi, bugünün ilerlemesini ve ödülü günceller.</summary>
    public async Task<Outcome> OnLevelCompletedAsync(GameDbContext db, Player p, int wordsFound, DateTime? utcNow = null, int repeats = 0)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var today = Today(now);
        var streakUp = false;
        var shieldsUsed = 0;
        var gift = false;
        if (p.LastStreakDate != today)
        {
            // KEL-84: atlanan günler için seri koruma harcanır; yetmiyorsa harcanmaz, seri baştan başlar
            var missed = MissedDays(p, today);
            var kept = missed <= p.StreakShields;
            if (kept) { shieldsUsed = missed; p.StreakShields -= missed; }
            p.StreakDays = kept ? p.StreakDays + 1 : 1;
            p.LastStreakDate = today;
            p.BestStreak = Math.Max(p.BestStreak, p.StreakDays);
            streakUp = true;
            gift = p.StreakDays % GiftShieldEvery == 0 && p.StreakShields < Shop.MaxShields;
            if (gift) p.StreakShields++;
        }

        var day = await db.DailyProgress.FindAsync(p.Id, today);
        if (day is null) db.DailyProgress.Add(day = new DailyProgress { PlayerId = p.Id, Date = today });
        day.Levels++;
        day.Words += Math.Max(0, wordsFound);
        day.Repeats += Math.Max(0, repeats);

        var (goalLevels, goalWords) = (settings.Int("daily.levels"), settings.Int("daily.words"));
        var reached = day.Levels >= goalLevels || day.Words >= goalWords;
        var granted = 0;
        if (reached && day.RewardAt is null)
        {
            granted = RewardFor(p.StreakDays);
            day.RewardAt = now;
            day.RewardCoins = granted;
            p.Coins += granted;
        }
        var (silver, gold) = (0, 0);
        if (day.SilverAt is null && day.Levels >= settings.Int("daily.silverLevels")) { day.SilverAt = now; silver = settings.Int("daily.silverReward"); }
        if (day.GoldAt is null && day.Repeats >= settings.Int("daily.goldWords")) { day.GoldAt = now; gold = settings.Int("daily.goldReward"); }
        p.Coins += silver + gold;
        return new Outcome(p.StreakDays, p.BestStreak, streakUp, day.Levels, day.Words, goalLevels, goalWords,
                           reached, day.RewardAt is not null, day.RewardAt is null ? RewardFor(p.StreakDays) : day.RewardCoins, granted, p.StreakShields, shieldsUsed,
                           ExtraTiers(day, silver, gold), gift, streakUp && Milestones.Contains(p.StreakDays));
    }

    /// <summary>KEL-88: tekrar turunda bilinen zamanı gelmiş kelime altın kademeye sayılır (seriyi etkilemez). Kademe tamamlandıysa verilen altını döner.</summary>
    public async Task<int> OnRepeatAsync(GameDbContext db, Player p, DateTime now)
    {
        var today = Today(now);
        var day = await db.DailyProgress.FindAsync(p.Id, today);
        if (day is null) db.DailyProgress.Add(day = new DailyProgress { PlayerId = p.Id, Date = today });
        day.Repeats++;
        if (day.GoldAt is not null || day.Repeats < settings.Int("daily.goldWords")) return 0;
        day.GoldAt = now;
        var reward = settings.Int("daily.goldReward");
        p.Coins += reward;
        return reward;
    }

    /// <summary>Harita ekranı için bugünün durumu (bir şey yazmaz).</summary>
    public async Task<Outcome> StatusAsync(GameDbContext db, Player p)
    {
        var today = Today();
        var day = await db.DailyProgress.AsNoTracking().FirstOrDefaultAsync(d => d.PlayerId == p.Id && d.Date == today);
        var streak = EffectiveStreak(p, today);
        // Bugün henüz oynanmadıysa ödül, bugün oynayınca ulaşılacak seriyle hesaplanır
        var nextStreak = p.LastStreakDate == today ? streak : streak + 1;
        var (goalLevels, goalWords) = (settings.Int("daily.levels"), settings.Int("daily.words"));
        var levels = day?.Levels ?? 0;
        var words = day?.Words ?? 0;
        return new Outcome(streak, p.BestStreak, false, levels, words, goalLevels, goalWords,
                           levels >= goalLevels || words >= goalWords, day?.RewardAt is not null,
                           day?.RewardAt is not null ? day.RewardCoins : RewardFor(nextStreak), 0, p.StreakShields, 0, ExtraTiers(day));
    }
}
