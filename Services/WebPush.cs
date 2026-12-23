using System.Buffers.Binary;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KelimeOyunu.Data;
using KelimeOyunu.Models;
using Microsoft.EntityFrameworkCore;

namespace KelimeOyunu.Services;

/// <summary>
/// KEL-85: tarayıcı bildirimi (Web Push) gönderir. Şifreleme RFC 8291 (aes128gcm), kimlik RFC 8292 (VAPID).
/// Sunucu anahtarı ilk kullanımda üretilir ve veritabanında durur; elle ayar gerekmez.
/// </summary>
public sealed class WebPush(IHttpClientFactory http, IServiceScopeFactory scopes)
{
    public const string HttpClientName = "push";
    private const string KeySetting = "push.vapidKey";   // GameSettings.Defs'te yok: panelde görünmez, değiştirilemez
    private readonly SemaphoreSlim _lock = new(1, 1);
    private volatile ECDsa? _key;

    public enum Result { Sent, Gone, Failed }

    /// <summary>
    /// Adresi oyuncunun tarayıcısı verir, sunucu oraya istek atar. Sadece bilinen bildirim servisleri kabul edilir
    /// ki kimse sunucuya başka bir adrese istek attıramasın.
    /// </summary>
    public static bool IsAllowedEndpoint(string? endpoint)
    {
        if (endpoint is null || endpoint.Length > 1000 || !Uri.TryCreate(endpoint, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || u.UserInfo.Length > 0) return false;
        string[] hosts = ["fcm.googleapis.com", ".push.services.mozilla.com", ".push.apple.com", ".notify.windows.com"];
        return hosts.Any(h => h[0] == '.' ? u.Host.EndsWith(h, StringComparison.OrdinalIgnoreCase) : u.Host.Equals(h, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Tarayıcının verdiği anahtarlar geçerli mi (P-256 noktası ve 16 baytlık sır)?</summary>
    public static bool ValidKeys(string? p256dh, string? auth)
    {
        try
        {
            if (p256dh is null || auth is null || p256dh.Length > 200 || auth.Length > 50 || FromB64(auth).Length != 16) return false;
            using var _ = ImportPublic(FromB64(p256dh));
            return true;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException) { return false; }
    }

    public async Task<string> PublicKeyAsync(CancellationToken ct = default) => B64(PublicBytes((await KeyAsync(ct)).ExportParameters(false)));

    private async Task<ECDsa> KeyAsync(CancellationToken ct)
    {
        if (_key is { } k) return k;
        await _lock.WaitAsync(ct);
        try
        {
            if (_key is { } again) return again;
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            var row = await db.GameSettings.FindAsync([KeySetting], ct);
            var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            if (row is not null) key.ImportPkcs8PrivateKey(Convert.FromBase64String(row.Value), out _);
            else
            {
                db.GameSettings.Add(new GameSetting { Key = KeySetting, Value = Convert.ToBase64String(key.ExportPkcs8PrivateKey()), UpdatedAt = DateTime.UtcNow });
                await db.SaveChangesAsync(ct);
            }
            return _key = key;
        }
        finally { _lock.Release(); }
    }

    /// <summary>Gönderir ve sonucu işler: artık geçerli olmayan adres silinir. Ulaştıysa true.</summary>
    public async Task<bool> DeliverAsync(GameDbContext db, PushSubscription sub, object message, TimeSpan ttl, ILogger log, CancellationToken ct, bool urgent = false)
    {
        try
        {
            var r = await SendAsync(sub, message, ttl, ct, urgent);
            if (r == Result.Sent) return true;
            if (r == Result.Gone) await db.PushSubscriptions.Where(s => s.Id == sub.Id).ExecuteDeleteAsync(ct);
            else log.LogWarning("Bildirim reddedildi: {Host}", new Uri(sub.Endpoint).Host);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning("Bildirim gönderilemedi: {Host}", new Uri(sub.Endpoint).Host);
        }
        return false;
    }

    /// <param name="urgent">Telefon uykudayken de hemen ulaşsın.</param>
    public async Task<Result> SendAsync(PushSubscription sub, object message, TimeSpan ttl, CancellationToken ct = default, bool urgent = false)
    {
        var key = await KeyAsync(ct);
        using var req = new HttpRequestMessage(HttpMethod.Post, sub.Endpoint);
        var aud = new Uri(sub.Endpoint).GetLeftPart(UriPartial.Authority);
        req.Headers.Authorization = new AuthenticationHeaderValue("vapid", $"t={Token(key, aud, sub.Site, DateTimeOffset.UtcNow)}, k={B64(PublicBytes(key.ExportParameters(false)))}");
        req.Headers.Add("TTL", ((int)ttl.TotalSeconds).ToString());
        req.Headers.Add("Urgency", urgent ? "high" : "normal");
        req.Content = new ByteArrayContent(Encrypt(JsonSerializer.SerializeToUtf8Bytes(message, JsonSerializerOptions.Web), FromB64(sub.P256dh), FromB64(sub.Auth)));
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        req.Content.Headers.ContentEncoding.Add("aes128gcm");
        using var res = await http.CreateClient(HttpClientName).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.IsSuccessStatusCode) return Result.Sent;
        // 404/410: oyuncu izni geri aldı ya da uygulamayı sildi
        return res.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone ? Result.Gone : Result.Failed;
    }

    static string Token(ECDsa key, string audience, string subject, DateTimeOffset now)
    {
        var head = B64("""{"typ":"JWT","alg":"ES256"}"""u8);
        var body = B64(JsonSerializer.SerializeToUtf8Bytes(new { aud = audience, exp = now.AddHours(12).ToUnixTimeSeconds(), sub = subject }));
        return $"{head}.{body}.{B64(key.SignData(Encoding.ASCII.GetBytes($"{head}.{body}"), HashAlgorithmName.SHA256))}";
    }

    public static byte[] Encrypt(byte[] plain, byte[] clientPublic, byte[] auth)
    {
        using var ephemeral = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return Encrypt(plain, clientPublic, auth, ephemeral, RandomNumberGenerator.GetBytes(16));
    }

    /// <summary>RFC 8291. Geçici anahtar ve tuz dışarıdan verilebilir: test, standarttaki örnekle karşılaştırır.</summary>
    public static byte[] Encrypt(byte[] plain, byte[] clientPublic, byte[] auth, ECDiffieHellman ephemeral, byte[] salt)
    {
        const int sha = 32;
        var serverPublic = PublicBytes(ephemeral.ExportParameters(false));
        using var client = ImportPublic(clientPublic);
        var secret = ephemeral.DeriveRawSecretAgreement(client.PublicKey);
        var ikm = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, sha, auth, [.. "WebPush: info\0"u8, .. clientPublic, .. serverPublic]);
        var cek = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 16, salt, "Content-Encoding: aes128gcm\0"u8.ToArray());
        var nonce = HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 12, salt, "Content-Encoding: nonce\0"u8.ToArray());

        byte[] padded = [.. plain, 2];   // 2 = son kayıt
        var cipher = new byte[padded.Length];
        var tag = new byte[16];
        using (var aes = new AesGcm(cek, tag.Length)) aes.Encrypt(nonce, padded, cipher, tag);
        var recordSize = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(recordSize, 4096);
        return [.. salt, .. recordSize, (byte)serverPublic.Length, .. serverPublic, .. cipher, .. tag];
    }

    static byte[] PublicBytes(ECParameters p) => [4, .. p.Q.X!, .. p.Q.Y!];

    static ECDiffieHellman ImportPublic(byte[] raw)
    {
        if (raw.Length != 65 || raw[0] != 4) throw new CryptographicException("P-256 anahtarı bekleniyordu.");
        return ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = raw[1..33], Y = raw[33..] } });
    }

    public static string B64(ReadOnlySpan<byte> b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public static byte[] FromB64(string s)
    {
        s = s.TrimEnd('=').Replace('-', '+').Replace('_', '/');
        return Convert.FromBase64String(s.PadRight((s.Length + 3) / 4 * 4, '='));
    }
}
