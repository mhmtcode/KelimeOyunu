namespace KelimeOyunu.Models;

/// <summary>Almanca kelime (DTZ / Goethe A1–B2 listelerinden günlük hayat kelimeleri).</summary>
public class Word
{
    public int Id { get; set; }
    public string Cefr { get; set; } = "A1";      // A1, A2, B1, B2
    public string? Article { get; set; }          // der / die / das (sadece isimlerde)
    public string German { get; set; } = "";      // Tisch
    public string Turkish { get; set; } = "";     // masa
    public string Type { get; set; } = "N";       // N, V, A, O

    // KEL-52: veritabanı asıl kaynak, kelimeler.txt sadece başlangıç paketi.
    /// <summary>Kelimenin nereden geldiği: <see cref="WordSources"/>.</summary>
    public string Source { get; set; } = WordSources.Seed;
    /// <summary>Pasif kelime yeni bölümlerde çıkmaz, oyuncunun öğrendikleri listesinde kalır.</summary>
    public bool IsActive { get; set; } = true;
    public string? Plural { get; set; }           // Tische (KEL-15)
    public string? Example { get; set; }          // örnek cümle (KEL-15)
    public string? Topic { get; set; }            // DTZ konusu: Arbeit, Wohnen, Behörden … (KEL-45)
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Dolu ise kelime panelden düzenlenmiştir; kelimeler.txt artık bu kayda dokunmaz.</summary>
    public DateTime? UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    /// <summary>İçe aktarma ile geldiyse yükleme numarası (KEL-54: yüklemeyi geri alma).</summary>
    public int? ImportBatchId { get; set; }
}

public static class WordSources
{
    public const string Seed = "Seed";      // Data/kelimeler.txt
    public const string Admin = "Admin";    // yönetim panelinden eklendi
    public const string Import = "Import";  // toplu içe aktarma
}

public class Player
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public int Score { get; set; }
    public int Coins { get; set; } = 150;
    public int UnlockedLevel { get; set; } = 1;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Benzersizlik için büyük/küçük harf ve boşluktan bağımsız isim anahtarı.</summary>
    public string NameKey { get; set; } = "";
    /// <summary>Kurtarma kodunun SHA-256 özeti (kodun kendisi saklanmaz).</summary>
    public string? RecoveryHash { get; set; }
    public DateTime? LastPlayedAt { get; set; }
    /// <summary>KEL-59: <see cref="PlayerStatus"/>.</summary>
    public string Status { get; set; } = PlayerStatus.Active;
    /// <summary>KEL-59: oyuncu oynar ama skor tablosunda görünmez.</summary>
    public bool HiddenFromLeaderboard { get; set; }
    /// <summary>KEL-78: "Hemen oyna" ile açılan, henüz isim seçilmemiş hesap. Skor tablosunda görünmez.</summary>
    public bool IsGuest { get; set; }

    // KEL-18: günlük seri (gün, Stats:TimeZone saat dilimine göre)
    /// <summary>Art arda bölüm bitirilen gün sayısı (en son <see cref="LastStreakDate"/>).</summary>
    public int StreakDays { get; set; }
    public int BestStreak { get; set; }
    public DateOnly? LastStreakDate { get; set; }
    /// <summary>KEL-84: seri koruma ❄️ sayısı; atlanan her gün için biri harcanır, seri bozulmaz.</summary>
    public int StreakShields { get; set; }

    // KEL-84: seçili görünümler (Shop.Items kimliği; boş = varsayılan)
    public string? TileSkin { get; set; }
    public string? Background { get; set; }
    public string? Avatar { get; set; }

    // KEL-139: ilk kez Arkadaşlar ekranı açılınca üretilir, oyuncu isterse yeniler
    /// <summary>Elle yazılan arkadaş kodu; karşı tarafın onayı gerekir.</summary>
    public string? FriendCode { get; set; }
    /// <summary>Davet bağlantısındaki kod (/davet/…); açan kişi kabul edince arkadaş olunur.</summary>
    public string? InviteCode { get; set; }
    /// <summary>KEL-140: bu oyuncuyu davet eden; ödül için.</summary>
    public int? InvitedById { get; set; }
    public DateTime? InviteRewardAt { get; set; }

    public List<LevelResult> LevelResults { get; set; } = [];
    public List<PlayerToken> Tokens { get; set; } = [];
    public List<LearnedWord> LearnedWords { get; set; } = [];
}

/// <summary>KEL-46: kazanılan her puan (haftalık skor tablosu için).</summary>
/// <summary>KEL-22: sunucunun verdiği bölüm. Puan sadece bu kayıttaki kelimelerden hesaplanır,
/// her oturum bir kez tamamlanabilir.</summary>
public class LevelSession
{
    public string Id { get; set; } = "";            // rastgele, tahmin edilemez
    public int PlayerId { get; set; }
    public int LevelNo { get; set; }
    public string WordIds { get; set; } = "";       // "12,57,301"
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public int HintsUsed { get; set; }              // altınla alınan ipuçları (sunucu sayar)

    // KEL-56: istatistik (oyun oturumu). Bitiş zamanı = CompletedAt; CompletedAt boş ve
    // 30 dakikadan eski oturum "yarım bırakıldı" sayılır. IP / cihaz kimliği saklanmaz.
    public string? Cefr { get; set; }               // bölümdeki seviye karışımı, örn. "A1:4,A2:2"
    public int WordsTotal { get; set; }
    public int WordsFound { get; set; }
    public int? DurationSec { get; set; }
    public int? Stars { get; set; }
    public int? Score { get; set; }
    public int ShufflesUsed { get; set; }
    public int WrongTries { get; set; }
    public string? Platform { get; set; }           // android / ios / desktop (kaba bilgi)
    public bool IsPwa { get; set; }
    public string? AppVersion { get; set; }
    public string? Kind { get; set; }               // KEL-82: bölüm türü (LevelKinds); eski oturumlarda boş = normal
}

/// <summary>KEL-56: bir oturumdaki her kelimenin sonucu (hangi kelime zorlanıyor?).</summary>
public class WordAttempt
{
    public long Id { get; set; }
    public string SessionId { get; set; } = "";
    public int PlayerId { get; set; }
    public int WordId { get; set; }
    public bool Found { get; set; }
    public bool Hinted { get; set; }
    public int HintLetters { get; set; }
    public int? SecondsToFind { get; set; }
    public int WrongTriesBefore { get; set; }
}

/// <summary>KEL-56: oyuncunun denediği yanlış harf dizileri (oturum başına en fazla 30).</summary>
public class WrongGuess
{
    public long Id { get; set; }
    public string SessionId { get; set; } = "";
    public string Text { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
}

/// <summary>KEL-56: günlük özet (gün, Stats:TimeZone saat dilimine göre). Arka plan servisi her saat günceller.</summary>
public class DailyStat
{
    public DateOnly Date { get; set; }
    public int ActivePlayers { get; set; }
    public int NewPlayers { get; set; }
    public int Sessions { get; set; }
    public int CompletedSessions { get; set; }
    public int AbandonedSessions { get; set; }
    public double AvgDurationSec { get; set; }
    public int HintsUsed { get; set; }
    public int WordsFound { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

public class ScoreEvent
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public int Points { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
}

public class LevelResult
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public int LevelNo { get; set; }
    public int Stars { get; set; }
    public int BestScore { get; set; }
    public DateTime PlayedAt { get; set; } = DateTime.UtcNow;
}

public class LearnedWord
{
    public int PlayerId { get; set; }
    public int WordId { get; set; }
    public Word? Word { get; set; }
    public int TimesFound { get; set; }
    public DateTime LastSeen { get; set; } = DateTime.UtcNow;

    // ---- Aralıklı tekrar (Leitner kutusu) ----
    /// <summary>0 = zorlanılan / yeni, 5 = iyice öğrenilmiş.</summary>
    public int Box { get; set; }
    /// <summary>Kaç kez ipucuyla veya uzun sürede bulundu.</summary>
    public int HardCount { get; set; }
    /// <summary>Bu tarihten sonra tekrar olarak bölümlere gelir.</summary>
    public DateTime NextReview { get; set; } = DateTime.UtcNow;
}

/// <summary>Bir cihazın oturum anahtarı. Sadece SHA-256 özeti saklanır.</summary>
public class PlayerToken
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public Player? Player { get; set; }
    public string TokenHash { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastUsedAt { get; set; } = DateTime.UtcNow;
}

public static class PlayerStatus
{
    public const string Active = "active";
    public const string Banned = "banned";
    /// <summary>Silinen oyuncuların istatistik kayıtlarının bağlandığı anonim hesap (KEL-59).</summary>
    public const string System = "system";
}

/// <summary>KEL-54: bir içe aktarma işlemi. Güncellenen kelimelerin eski hali geri alma için saklanır.</summary>
public class ImportBatch
{
    public int Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string FileName { get; set; } = "";
    public string Admin { get; set; } = "";
    public int Added { get; set; }
    public int Updated { get; set; }
    public int Skipped { get; set; }
    public int Errors { get; set; }
    /// <summary>JSON: güncellenen kelimelerin önceki hali (geri alma için).</summary>
    public string Previous { get; set; } = "[]";
    public DateTime? RevertedAt { get; set; }
}

/// <summary>KEL-60: yöneticinin yaptığı her değişiklik.</summary>
public class AdminAudit
{
    public long Id { get; set; }
    public DateTime At { get; set; } = DateTime.UtcNow;
    public string Admin { get; set; } = "";
    public string Action { get; set; } = "";
    public string? EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }
    public string? Ip { get; set; }
}

/// <summary>KEL-60: panelden değiştirilebilen oyun ayarı.</summary>
public class GameSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>KEL-58: yönetici "yok say" dediği yanlış deneme (yazım hatası, anlamsız dizi).</summary>
public class IgnoredGuess
{
    public string Text { get; set; } = "";
    public DateTime At { get; set; } = DateTime.UtcNow;
}

/// <summary>KEL-18: oyuncunun bir gündeki ilerlemesi (günlük hedef ve ödülü).</summary>
public class DailyProgress
{
    public int PlayerId { get; set; }
    public DateOnly Date { get; set; }
    public int Levels { get; set; }
    public int Words { get; set; }
    /// <summary>Günlük hedef ödülü verildiyse zamanı (günde bir kez).</summary>
    public DateTime? RewardAt { get; set; }
    public int RewardCoins { get; set; }
    /// <summary>KEL-85: bugün zorlanmadan tekrar edilen, tekrar zamanı gelmiş kelime sayısı (altın kademe).</summary>
    public int Repeats { get; set; }
    public DateTime? SilverAt { get; set; }
    public DateTime? GoldAt { get; set; }
}

/// <summary>KEL-85: seri hatırlatmasını açan bir cihazın bildirim adresi. Kapatınca ya da izin geri alınınca silinir.</summary>
public class PushSubscription
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public string Endpoint { get; set; } = "";
    public string P256dh { get; set; } = "";
    public string Auth { get; set; } = "";
    /// <summary>Sitenin adresi; bildirim servisi göndereni bununla tanır.</summary>
    public string Site { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Son hatırlatmanın günü (günde en fazla bir tane).</summary>
    public DateOnly? LastSentOn { get; set; }

    // KEL-143: iki bildirim türü birbirinden bağımsız açılır
    /// <summary>Seri hatırlatması açık mı?</summary>
    public bool Streak { get; set; } = true;
    /// <summary>Arkadaş ve düello bildirimleri açık mı?</summary>
    public bool Duels { get; set; }
    /// <summary>Bu andan sonraki arkadaş ve düello olayları bildirilir.</summary>
    public DateTime DuelFrom { get; set; }
    public DateOnly? DuelSentOn { get; set; }
    public int DuelSentCount { get; set; }          // DuelSentOn gününde gönderilen
}

/// <summary>KEL-17: artikel bonus turu. Doğru artikeller sadece sunucuda; her kelime bir kez cevaplanır.</summary>
public class ArticleQuiz
{
    public string Id { get; set; } = "";
    public int PlayerId { get; set; }
    /// <summary>Hangi bölümün sonunda açıldı (oyuncu + bölüm başına bir tur).</summary>
    public int LevelNo { get; set; }
    public string WordIds { get; set; } = "";        // "12,57,301"
    /// <summary>Verilen cevaplar: "12:der,57:die".</summary>
    public string Answers { get; set; } = "";
    public int Correct { get; set; }
    public int CoinsEarned { get; set; }
    public int PointsEarned { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

/// <summary>KEL-88: sözlükten başlatılan tekrar turu. Sorular "kelime:tip:seçenek|seçenek" biçiminde.</summary>
public class ReviewRound
{
    public string Id { get; set; } = "";
    public int PlayerId { get; set; }
    public string Questions { get; set; } = "";
    public int Answered { get; set; }
    public int Correct { get; set; }
    public int CoinsEarned { get; set; }
    public DateTime StartedAt { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
}

/// <summary>KEL-75: oyuncunun tek kutuya yazdığı mesaj. Takip kodu <see cref="Code"/> (MSJ-12). IP ve cihaz kimliği saklanmaz.</summary>
public class Feedback
{
    public int Id { get; set; }
    public int PlayerId { get; set; }
    public string Text { get; set; } = "";
    public string AppVersion { get; set; } = "";
    /// <summary>Mesaj yazılırken oyuncunun açık olan son bölümü.</summary>
    public int LevelNo { get; set; }
    public string? Screen { get; set; }              // map / game / account …
    public string? Platform { get; set; }            // android / ios / desktop
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public string Status { get; set; } = FeedbackStatus.New;
    /// <summary>Bağlandığı iyileştirme önerisi, IY-n (KEL-92).</summary>
    public int? ImprovementId { get; set; }

    public string Code => $"MSJ-{Id}";
}

public static class FeedbackStatus
{
    public const string New = "new";
    public const string Processed = "processed";
    public const string Junk = "junk";
}

/// <summary>KEL-92: bir ya da daha çok mesajdan çıkan iyileştirme önerisi. Kodu (IY-n) hiç değişmez ve yeniden kullanılmaz.</summary>
public class Improvement
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Rationale { get; set; } = "";      // neden yapılmalı
    public string Idea { get; set; } = "";           // Claude'un kendi fikri
    public string Plan { get; set; } = "";           // yapılacaklar
    public string Risks { get; set; } = "";
    public string Notes { get; set; } = "";          // yöneticinin notları (onayı etkilemez)
    public string Priority { get; set; } = "medium"; // urgent / high / medium / low
    public string Kind { get; set; } = "gameplay";   // bug / word / gameplay / look / tech
    public string Size { get; set; } = "medium";     // small / medium / large
    public string Timing { get; set; } = "later";    // week / month / later
    public string Status { get; set; } = ImprovementStatus.Proposed;
    public DateOnly? DeferUntil { get; set; }
    public string? JiraKey { get; set; }
    public string? ReleasedVersion { get; set; }
    public DateTime? ReleasedAt { get; set; }
    /// <summary>Onaylanan metnin özeti; metin sonradan değişirse onay geçersizdir.</summary>
    public string? ApprovedHash { get; set; }
    public DateTime? ApprovedAt { get; set; }
    public string? ApprovedBy { get; set; }
    public string CreatedBy { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    /// <summary>Eşzamanlılık anahtarı, her kayıtta artar.</summary>
    public int Rev { get; set; }

    public string Code => $"IY-{Id}";
}

public static class ImprovementStatus
{
    public const string Proposed = "proposed";
    public const string Approved = "approved";
    public const string InProgress = "in_progress";
    public const string AwaitingPush = "awaiting_push";
    public const string Released = "released";
    public const string Deferred = "deferred";
    public const string Rejected = "rejected";
}

/// <summary>KEL-86: bir günün bulmacası (herkese aynı kelimeler).</summary>
public class DailyPuzzle
{
    public DateOnly Date { get; set; }
    public string WordIds { get; set; } = "";       // "12,57,301"
}

/// <summary>KEL-86: oyuncunun o günkü tek denemesi. CompletedAt boşsa başladı ama bitirmedi.</summary>
public class DailyPuzzleResult
{
    public int PlayerId { get; set; }
    public DateOnly Date { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int DurationMs { get; set; }
    /// <summary>İpucu almadan bulunan kelime sayısı ("4/5").</summary>
    public int Unaided { get; set; }
    public int HintsUsed { get; set; }              // altınla alınan ipuçları (sunucu sayar)
    public DateTime? SharedAt { get; set; }         // Paylaş düğmesine ilk basış
}

/// <summary>KEL-84: oyuncunun dükkândan aldıkları ve açtığı yıldız sandıkları ("world-1", eski "chest-1") ve rozetleri ("badge-…"), zamanında biten hız bölümleri ("speed-9").</summary>
public class PlayerItem
{
    public int PlayerId { get; set; }
    public string ItemId { get; set; } = "";
    public int Price { get; set; }
    public DateTime At { get; set; }
}

/// <summary>KEL-139: iki oyuncu arasında tek kayıt; küçük id her zaman PlayerAId.</summary>
public class Friendship
{
    public int Id { get; set; }
    public int PlayerAId { get; set; }
    public int PlayerBId { get; set; }
    public string Status { get; set; } = FriendshipStatus.Pending;
    /// <summary>İsteği gönderen ya da engelleyen oyuncu.</summary>
    public int ActorId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class FriendshipStatus
{
    public const string Pending = "pending";
    public const string Friends = "friends";
    public const string Blocked = "blocked";
}

/// <summary>KEL-141: iki arkadaşın aynı kelimelerle yarışı. OpponentId boşsa bağlantıyla davet, rakip daha belli değil.</summary>
public class Duel
{
    public int Id { get; set; }
    /// <summary>Davet bağlantısının ikinci parçası (/davet/{InviteCode}/{Token}).</summary>
    public string Token { get; set; } = "";
    public int ChallengerId { get; set; }
    public int? OpponentId { get; set; }
    public string WordIds { get; set; } = "";       // "12,57,301"
    /// <summary>Karo dizilişi bundan üretilir, iki oyuncuda aynıdır.</summary>
    public int Seed { get; set; }
    public string Status { get; set; } = DuelStatus.Open;
    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? DecidedAt { get; set; }
    public int? WinnerId { get; set; }              // bittiği hâlde boşsa berabere
    public int? RematchOfId { get; set; }           // hafıza rövanşı: hangi düellonun
}

public static class DuelStatus
{
    /// <summary>Davet gönderildi, kabul bekliyor; kelimeler kabul edilince seçilir.</summary>
    public const string Invited = "invited";
    public const string Open = "open";
    public const string Done = "done";
    public const string Expired = "expired";
}

/// <summary>KEL-141: oyuncunun düellodaki tek denemesi. CompletedAt boşsa başladı ama bitirmedi.</summary>
public class DuelResult
{
    public int DuelId { get; set; }
    public int PlayerId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int DurationMs { get; set; }             // kelime penceresi açıkken durur
    public int Unaided { get; set; }
    public int ArticlesRight { get; set; }
    public int HintsUsed { get; set; }              // altınla alınan ipuçları (sunucu sayar)
    public string Words { get; set; } = "";         // kelime başına sonuç (Duels.Pack)
    public bool Paid { get; set; }                  // günlük altın sınırı içinde miydi
    public DateTime? SeenAt { get; set; }           // düellonun sonucu görüldü
    public string? Reaction { get; set; }
}
