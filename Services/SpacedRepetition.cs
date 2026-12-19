using KelimeOyunu.Models;

namespace KelimeOyunu.Services;

/// <summary>
/// Basit Leitner sistemi. Kelime kolay bulunursa bir üst kutuya çıkar ve daha geç tekrar edilir;
/// ipucuyla ya da uzun sürede bulunursa 0. kutuya düşer ve hemen sonraki bölümlerde tekrar gelir.
/// </summary>
public static class SpacedRepetition
{
    public const int MaxBox = 5;
    public const int HardSeconds = 45;   // bir kelimeyi bulmak bundan uzun sürdüyse "zorlandı"

    private static readonly TimeSpan[] Intervals =
    [
        TimeSpan.Zero,              // kutu 0: hemen (sonraki bölümde)
        TimeSpan.FromMinutes(10),   // kutu 1
        TimeSpan.FromHours(12),     // kutu 2
        TimeSpan.FromDays(2),       // kutu 3
        TimeSpan.FromDays(6),       // kutu 4
        TimeSpan.FromDays(15),      // kutu 5
    ];

    public static bool IsHard(bool hinted, int seconds) => hinted || seconds > HardSeconds;

    public static void Apply(LearnedWord lw, bool hard, DateTime now)
    {
        if (hard)
        {
            lw.Box = 0;
            lw.HardCount++;
        }
        else
        {
            lw.Box = Math.Min(MaxBox, lw.Box + 1);
        }
        lw.NextReview = now + Intervals[lw.Box];
    }
}
