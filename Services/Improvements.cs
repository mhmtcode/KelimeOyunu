using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using KelimeOyunu.Models;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-92: iyileştirme önerisinin kuralları (durum geçişleri, onayın dondurulması, alan kontrolü).
/// Panel ve ileride Claude'un API'si (KEL-93) aynı kuralları kullanır.
/// </summary>
public static partial class Improvements
{
    public const int TitleMax = 120;
    public const int TextMax = 4000;
    public const int NotesMax = 8000;

    public static readonly string[] Priorities = ["urgent", "high", "medium", "low"];
    public static readonly string[] Kinds = ["bug", "word", "gameplay", "look", "tech"];
    public static readonly string[] Sizes = ["small", "medium", "large"];
    public static readonly string[] Timings = ["week", "month", "later"];

    private static readonly Dictionary<string, string[]> Next = new()
    {
        [ImprovementStatus.Proposed] = [ImprovementStatus.Approved, ImprovementStatus.Deferred, ImprovementStatus.Rejected],
        [ImprovementStatus.Deferred] = [ImprovementStatus.Approved, ImprovementStatus.Proposed, ImprovementStatus.Rejected],
        [ImprovementStatus.Rejected] = [ImprovementStatus.Proposed],
        [ImprovementStatus.Approved] = [ImprovementStatus.InProgress, ImprovementStatus.Proposed, ImprovementStatus.Deferred, ImprovementStatus.Rejected],
        [ImprovementStatus.InProgress] = [ImprovementStatus.AwaitingPush, ImprovementStatus.Approved, ImprovementStatus.Deferred, ImprovementStatus.Rejected],
        [ImprovementStatus.AwaitingPush] = [ImprovementStatus.Released, ImprovementStatus.InProgress],
        [ImprovementStatus.Released] = [],
    };

    public static string[] NextStatuses(string status) => Next.GetValueOrDefault(status, []);

    /// <summary>Onayın geçerli olması gereken durumlar.</summary>
    public static bool NeedsApproval(string status) =>
        status is ImprovementStatus.Approved or ImprovementStatus.InProgress or ImprovementStatus.AwaitingPush;

    /// <summary>Onaylanan metnin özeti: başlık, gerekçe, fikir, yapılacaklar ve riskler.</summary>
    public static string TextHash(Improvement x) => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(string.Join('\u001f', x.Title, x.Rationale, x.Idea, x.Plan, x.Risks))));

    /// <summary>Onay verilmiş ve metin o günden beri değişmemiş mi?</summary>
    public static bool ApprovalValid(Improvement x) => x.ApprovedHash is { } h && h == TextHash(x);

    /// <summary>null alanlar değişmez, boş metin alanı temizler. Hata varsa mesajı döner.</summary>
    public static string? Apply(Improvement x, ImprovementFields f)
    {
        if (f.Title is not null)
        {
            var t = FeedbackApi.Clean(f.Title).Replace('\n', ' ');
            if (t.Length is < 3 or > TitleMax) return $"Başlık 3–{TitleMax} karakter olmalı.";
            x.Title = t;
        }
        foreach (var (value, set) in new (string?, Action<string>)[]
                 { (f.Rationale, v => x.Rationale = v), (f.Idea, v => x.Idea = v), (f.Plan, v => x.Plan = v), (f.Risks, v => x.Risks = v) })
        {
            if (value is null) continue;
            var v = FeedbackApi.Clean(value);
            if (v.Length > TextMax) return $"Metin alanları en fazla {TextMax} karakter olabilir.";
            set(v);
        }
        if (f.Priority is not null) { if (!Priorities.Contains(f.Priority)) return "Geçersiz öncelik."; x.Priority = f.Priority; }
        if (f.Kind is not null) { if (!Kinds.Contains(f.Kind)) return "Geçersiz tür."; x.Kind = f.Kind; }
        if (f.Size is not null) { if (!Sizes.Contains(f.Size)) return "Geçersiz büyüklük."; x.Size = f.Size; }
        if (f.Timing is not null) { if (!Timings.Contains(f.Timing)) return "Geçersiz zaman."; x.Timing = f.Timing; }
        if (f.JiraKey is not null)
        {
            var k = f.JiraKey.Trim().ToUpperInvariant();
            if (k != "" && !JiraRx().IsMatch(k)) return "Jira kodu KEL-92 gibi yazılmalı.";
            x.JiraKey = k == "" ? null : k;
        }
        return null;
    }

    public static string? AddNote(Improvement x, string? note, DateTime localNow)
    {
        var n = FeedbackApi.Clean(note);
        if (n == "") return null;
        var all = $"{localNow:dd.MM.yyyy}: {n}" + (x.Notes == "" ? "" : "\n" + x.Notes);   // en yeni üstte
        if (all.Length > NotesMax) return "Not alanı doldu.";
        x.Notes = all;
        return null;
    }

    /// <summary>Onaylanmış metin değiştiyse onay düşer ve öneri yeniden karar bekler. Düştüyse true.</summary>
    public static bool DropStaleApproval(Improvement x)
    {
        if (!NeedsApproval(x.Status) || ApprovalValid(x)) return false;
        x.Status = ImprovementStatus.Proposed;
        ClearApproval(x);
        return true;
    }

    /// <summary>Durumu değiştirir. Onaylamayı sadece admin uçları çağırmalı.</summary>
    public static string? Move(Improvement x, string to, string by, DateOnly? until = null, string? version = null, DateOnly? today = null)
    {
        if (!NextStatuses(x.Status).Contains(to)) return "Bu durumdan o duruma geçilemez.";
        if (to is ImprovementStatus.InProgress or ImprovementStatus.AwaitingPush or ImprovementStatus.Released && !ApprovalValid(x))
            return "Onay geçerli değil, önce yeniden onayla.";
        switch (to)
        {
            case ImprovementStatus.Approved when x.Status != ImprovementStatus.InProgress:
                x.ApprovedHash = TextHash(x); x.ApprovedAt = DateTime.UtcNow; x.ApprovedBy = by;
                break;
            case ImprovementStatus.Deferred:
                if (until is null || until <= (today ?? DateOnly.FromDateTime(DateTime.UtcNow))) return "Erteleme için ileri bir tarih seç.";
                break;
            case ImprovementStatus.Released:
                var v = version?.Trim().TrimStart('v') ?? "";
                if (!VersionRx().IsMatch(v)) return "Yayınlandığı sürümü yaz (ör. 1.1.18).";
                x.ReleasedVersion = v; x.ReleasedAt = DateTime.UtcNow;
                break;
        }
        x.DeferUntil = to == ImprovementStatus.Deferred ? until : null;
        x.Status = to;
        if (to is ImprovementStatus.Proposed or ImprovementStatus.Deferred or ImprovementStatus.Rejected) ClearApproval(x);
        return null;
    }

    private static void ClearApproval(Improvement x) { x.ApprovedHash = null; x.ApprovedAt = null; x.ApprovedBy = null; }

    [GeneratedRegex(@"^[A-Z]{2,10}-\d{1,6}$")] private static partial Regex JiraRx();
    [GeneratedRegex(@"^\d{1,4}\.\d{1,4}\.\d{1,5}$")] private static partial Regex VersionRx();
}

public sealed record ImprovementFields(string? Title = null, string? Rationale = null, string? Idea = null, string? Plan = null, string? Risks = null,
    string? Priority = null, string? Kind = null, string? Size = null, string? Timing = null, string? JiraKey = null);
