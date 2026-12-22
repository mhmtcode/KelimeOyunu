using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-18: günlük seri ve günlük hedef. Gün, Stats:TimeZone saat dilimine göre (varsayılan Almanya) değişir.
/// Bir günde en az bir bölüm bitiren oyuncunun serisi bir artar; bir gün atlanırsa seri 1'den başlar.
/// Günlük hedefe (3 bölüm bitirmek YA DA 15 kelime bulmak, hangisi önce olursa) ulaşınca ödül altını
/// bir kez, kendiliğinden verilir. "Ya da": ilk bölümlerde az kelime olduğu için yeni oyuncu da hedefe ulaşabilsin.
/// </summary>
public sealed class DailyGoals(GameSettings settings, IConfiguration config)
{
    public const int MaxStreakBonusDays = 7;

    private TimeZoneInfo Zone => StatsService.FindZone(config.GetValue("Stats:TimeZone", "Europe/Berlin")!);

    public DateOnly Today(DateTime? utcNow = null) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow ?? DateTime.UtcNow, Zone));

    /// <summary>Bugün dahil geçerli seri: atlanan günler seri korumadan fazlaysa seri kopmuştur (0).</summary>
    public static int EffectiveStreak(Player p, DateOnly today) =>
        MissedDays(p, today) <= p.StreakShields ? p.StreakDays : 0;

    /// <summary>Son oynanan günle bugün arasında oynanmayan gün sayısı (bugün hariç).</summary>
    static int MissedDays(Player p, DateOnly today) =>
        p.LastStreakDate is { } d ? Math.Max(0, today.DayNumber - d.DayNumber - 1) : int.MaxValue;

    public int RewardFor(int streak) =>
        settings.Int("daily.reward") + Math.Min(streak, MaxStreakBonusDays) * settings.Int("daily.streakBonus");

    public record Outcome(int Streak, int BestStreak, bool StreakUp, int Levels, int Words, int GoalLevels, int GoalWords,
                          bool Reached, bool Claimed, int Reward, int RewardGranted,
                          int Shields = 0, int ShieldsUsed = 0);

    /// <summary>Bölüm bitince çağrılır (SaveChanges çağıran yapar). Seriyi, bugünün ilerlemesini ve ödülü günceller.</summary>
    public async Task<Outcome> OnLevelCompletedAsync(GameDbContext db, Player p, int wordsFound, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        var today = Today(now);
        var streakUp = false;
        var shieldsUsed = 0;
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
        }

        var day = await db.DailyProgress.FindAsync(p.Id, today);
        if (day is null) db.DailyProgress.Add(day = new DailyProgress { PlayerId = p.Id, Date = today });
        day.Levels++;
        day.Words += Math.Max(0, wordsFound);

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
        return new Outcome(p.StreakDays, p.BestStreak, streakUp, day.Levels, day.Words, goalLevels, goalWords,
                           reached, day.RewardAt is not null, day.RewardAt is null ? RewardFor(p.StreakDays) : day.RewardCoins, granted, p.StreakShields, shieldsUsed);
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
                           day?.RewardAt is not null ? day.RewardCoins : RewardFor(nextStreak), 0, p.StreakShields);
    }
}
