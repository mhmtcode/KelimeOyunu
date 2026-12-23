using System.Security.Cryptography;
using System.Text;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// Oyuncu kimliği: her cihaz rastgele bir anahtar (token) alır, sunucuda sadece özeti durur.
/// Kurtarma kodu başka cihazdan / tarayıcı verisi silinince hesaba dönmek içindir.
/// </summary>
public static class Auth
{
    // Karışmasın diye 0/O, 1/I/L yok
    private const string CodeAlphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Karışan harfleri olmayan rastgele kod.</summary>
    public static string NewCode(int length) => RandomNumberGenerator.GetString(CodeAlphabet, length);

    /// <summary>KELI-XXXX-XXXX-XXXX (12 karakter, ~59 bit)</summary>
    public static string NewRecoveryCode()
    {
        var s = NewCode(12);
        return $"KELI-{s[..4]}-{s[4..8]}-{s[8..]}";
    }

    /// <summary>Kullanıcının yazdığı kodu karşılaştırılabilir hale getirir (boşluk, tire, küçük harf).</summary>
    public static string NormalizeCode(string? code)
    {
        var s = new string((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());
        return s.StartsWith("KELI") ? s[4..] : s;
    }

    public static string Hash(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();

    public static string RecoveryHash(string code) => Hash("recovery:" + NormalizeCode(code));

    /// <summary>"Mehmet", "mehmet", " MEHMET " aynı isim sayılır (Türkçe İ/ı dahil).</summary>
    public static string NameKey(string name)
    {
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        var collapsed = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return collapsed.ToUpper(tr).Replace('İ', 'I');
    }

    public static string? ValidateName(string? raw, out string name)
    {
        name = string.Join(' ', (raw ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length is < 2 or > 20) return "İsim 2-20 karakter olmalı.";
        if (!name.All(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.'))
            return "İsimde sadece harf, rakam, boşluk ve - _ . kullanılabilir.";
        if (IsOffensive(name)) return "Bu isim skor tablosunda herkese görünür, lütfen başka bir isim seç.";
        return null;
    }

    // KEL-46: isimler skor tablosunda herkese görünür. Basit küfür filtresi (Türkçe, Almanca, İngilizce).
    // Kısa kökler sadece tam kelime olarak, uzunlar kelimenin içinde de aranır (ör. "Sıkı" engellenmesin).
    private static readonly string[] BadWords = ["AMK", "AQ", "SIK", "SIKERIM", "SIKTIR", "YARRAK", "OROSPU", "PIC", "PIÇ", "GOT", "GÖT", "IBNE", "PEZEVENK", "KAHPE",
        "FUCK", "SHIT", "BITCH", "CUNT", "NIGGER", "NAZI", "HITLER", "HURE", "FOTZE", "ARSCHLOCH", "WICHSER", "SCHLAMPE", "MISTSTÜCK"];
    public static bool IsOffensive(string name)
    {
        var key = NameKey(name);
        var flat = new string(key.Replace('0', 'O').Where(char.IsLetter).ToArray());
        var words = key.Split([' ', '-', '_', '.'], StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetter).ToArray())).ToArray();   // "amk123" → "AMK"
        foreach (var bad in BadWords)
        {
            if (bad.Length <= 4 ? words.Contains(bad) : flat.Contains(bad)) return true;
        }
        return false;
    }

    /// <summary>Authorization: Bearer &lt;token&gt; başlığından oyuncuyu bulur.</summary>
    public static async Task<Player?> CurrentPlayerAsync(HttpContext ctx, GameDbContext db)
    {
        var header = ctx.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        var token = header[7..].Trim();
        if (token.Length < 20) return null;
        var hash = Hash(token);
        var t = await db.PlayerTokens.Include(x => x.Player).FirstOrDefaultAsync(x => x.TokenHash == hash);
        if (t?.Player is null) return null;
        if (t.Player.Status != PlayerStatus.Active) { ctx.Items["banned"] = true; return null; }   // KEL-59
        if (DateTime.UtcNow - t.LastUsedAt > TimeSpan.FromHours(1))
        {
            t.LastUsedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        ctx.Items["tokenId"] = t.Id;
        return t.Player;
    }

    /// <summary>Oyuncuya yeni cihaz anahtarı verir; düz anahtarı döner (sadece bir kez).</summary>
    public static string IssueToken(GameDbContext db, Player p)
    {
        var token = NewToken();
        db.PlayerTokens.Add(new PlayerToken { Player = p, TokenHash = Hash(token) });
        return token;
    }
}
