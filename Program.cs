using KelimeOyunu.Data;
using KelimeOyunu.Models;
using KelimeOyunu.Services;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Diagnostics.HealthChecks;

// KEL-50: "dotnet KelimeOyunu.dll --hash-admin-password" admin şifresinin özetini üretir ve çıkar.
if (args.Contains("--hash-admin-password")) Environment.Exit(AdminAuth.HashCli());
// KEL-93: Claude'un dar yetkili API anahtarını üretir ve çıkar.
if (args.Contains("--new-agent-key")) Environment.Exit(AgentApi.NewKeyCli());

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Game") ?? "Data Source=kelimeoyunu.db";
builder.Services.AddSingleton<WordCache>();   // aktif kelimeler bellekte (KEL-103)
builder.Services.AddDbContext<GameDbContext>((sp, o) => o.UseSqlite(connectionString)
    .AddInterceptors(new WordCacheInterceptor(sp.GetRequiredService<WordCache>())));
// Veritabanı klasörü (ör. /var/lib/wordtiles): admin cookie anahtarları da burada durur (KEL-50)
var dataDir = Path.GetDirectoryName(Path.GetFullPath(
    new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connectionString).DataSource)) ?? builder.Environment.ContentRootPath;
builder.AddAdmin(dataDir);
builder.Services.AddSingleton(new KelimeOyunu.Admin.AppPaths(dataDir));
builder.Services.AddScoped<LevelGenerator>();
builder.Services.AddSingleton<GameSettings>();   // panelden değiştirilebilen oyun ayarları (KEL-60)
builder.Services.AddSingleton<DailyGoals>();     // günlük seri ve hedef (KEL-18)
builder.Services.AddSingleton<ArticleQuizService>();   // der/die/das bonus turu (KEL-17)
builder.Services.AddHostedService<StatsService>();   // günlük istatistik özeti ve eski kayıt temizliği (KEL-56)
// Seri hatırlatması (KEL-85)
builder.Services.AddHttpClient(WebPush.HttpClientName, c => c.Timeout = TimeSpan.FromSeconds(10))
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<WebPush>();
builder.Services.AddSingleton<Reminders>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<Reminders>());
builder.Services.AddSingleton<DuelNotices>();   // arkadaş ve düello bildirimleri (KEL-143)
builder.Services.AddHostedService(sp => sp.GetRequiredService<DuelNotices>());
builder.Services.AddMemoryCache();
builder.Services.AddResponseCompression(o =>
{
    o.EnableForHttps = true;   // sayfada gizli veri yok; HTML/CSS/JS/JSON küçülür
    o.MimeTypes = Microsoft.AspNetCore.ResponseCompression.ResponseCompressionDefaults.MimeTypes
        .Concat(["application/manifest+json", "image/svg+xml"]);
});
// Kayıt, kurtarma kodu ve geri bildirime sınır: IP başına dakikada 60 (aynı Wi-Fi'daki bir kurs sınıfı sığsın, KEL-90).
// RateLimit:AuthPerMinute ile değişir.
var authPerMinute = Math.Max(1, builder.Configuration.GetValue("RateLimit:AuthPerMinute", 60));
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("auth", ctx => System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
        ClientIp.LimitKey(ctx),
        _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = authPerMinute, Window = TimeSpan.FromMinutes(1) }));
    // KEL-93: geçerli anahtarın kendi kotası var, yanlış anahtar deneyenler onu tüketemez
    o.AddPolicy(AgentApi.RatePolicy, ctx =>
    {
        var valid = AgentApi.KeyValid(ctx, ctx.RequestServices.GetRequiredService<IConfiguration>());
        return System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            valid ? "agent" : "ip:" + ClientIp.LimitKey(ctx),
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions { PermitLimit = valid ? 120 : 10, Window = TimeSpan.FromMinutes(1) });
    });
});
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database");

// Cloudflare ve Nginx arkasında gerçek istemci IP'si ve https bilgisi (KEL-90)
builder.Services.Configure<ForwardedHeadersOptions>(ClientIp.Configure);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseResponseCompression();

// Veritabanını oluştur ve kelimeleri yükle
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
    // Veritabanı başka bir klasördeyse (ör. /var/lib/wordtiles) klasörü oluştur
    var dbFile = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource;
    var dbDir = Path.GetDirectoryName(Path.GetFullPath(dbFile));
    if (!string.IsNullOrEmpty(dbDir)) Directory.CreateDirectory(dbDir);
    await db.Database.EnsureCreatedAsync();
    await DbUpgrader.UpgradeAsync(db);
    await WordSeeder.SeedAsync(db, Path.Combine(app.Environment.ContentRootPath, "Data", "kelimeler.txt"), app.Logger);
    WordFrequency.Load(Path.Combine(app.Environment.ContentRootPath, "Data", "siklik.txt"), app.Logger);   // KEL-122
}

// index.html ve sw.js içindeki {{v}} yerine dosyaların özetinden üretilen sürüm yazılır.
// Her yayında sürüm kendiliğinden değişir: tarayıcı yeni CSS/JS'i alır, service worker güncellenir.
var assets = new AssetVersion(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"));
// {{base}} = sitenin adresi (panelde "Sitenin adresi", KEL-62): alan adı koda gömülmez.
// robots.txt, sitemap.xml ve ads.txt de aynı ayarlardan üretilir.
const string DailyPuzzlePath = "/gunluk";   // günün bulmacasının paylaşılan adresi (KEL-86)
app.Use(async (ctx, next) =>
{
    var path = ctx.Request.Path.Value;
    var file = path switch
    {
        "/" or "/index.html" or DailyPuzzlePath => "index.html", "/sw.js" => "sw.js",
        "/robots.txt" => "robots", "/sitemap.xml" => "sitemap", "/ads.txt" => "ads",
        "/impressum" => "impressum", "/datenschutz" => "datenschutz",
        _ => path?.StartsWith(Friends.InvitePath, StringComparison.OrdinalIgnoreCase) == true ? "index.html" : null,   // davet bağlantısı (KEL-140)
    };
    if (file is null || !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)) { await next(); return; }
    var s = ctx.RequestServices.GetRequiredService<GameSettings>();
    var baseUrl = System.Net.WebUtility.HtmlEncode(s.BaseUrl(ctx.Request));
    ctx.Response.Headers.CacheControl = "no-cache";
    switch (file)
    {
        case "robots":
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.WriteAsync(SiteFiles.Robots(baseUrl));
            return;
        case "sitemap":
            ctx.Response.ContentType = "application/xml; charset=utf-8";
            await ctx.Response.WriteAsync(SiteFiles.Sitemap(baseUrl, AppInfo.BuildDate, ContentPages.Paths(s)));
            return;
        case "ads":
            var txt = s.Get("ads.txt");
            if (txt.Length == 0) { ctx.Response.StatusCode = 404; return; }
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.WriteAsync(txt + "\n");
            return;
        case "impressum":
        case "datenschutz":
            ctx.Response.ContentType = "text/html; charset=utf-8";
            var retention = Math.Max(7, ctx.RequestServices.GetRequiredService<IConfiguration>().GetValue("Stats:RetentionDays", 180));
            await ctx.Response.WriteAsync(file == "impressum" ? LegalPages.Impressum(s, baseUrl) : LegalPages.Datenschutz(s, baseUrl, retention));
            return;
    }
    ctx.Response.ContentType = file == "sw.js" ? "text/javascript; charset=utf-8" : "text/html; charset=utf-8";
    if (file == "sw.js") { ctx.Response.Headers["Service-Worker-Allowed"] = "/"; await ctx.Response.WriteAsync(assets.Render(file)); return; }
    // AdSense site doğrulaması için hesap etiketi (yayıncı kimliği girilince)
    var client = s.Get("ads.client");
    var adsMeta = client.Length > 0 ? $"<meta name=\"google-adsense-account\" content=\"{System.Net.WebUtility.HtmlEncode(client)}\">" : "";
    var html = assets.Render(file).Replace("{{base}}", baseUrl).Replace("{{adsmeta}}", adsMeta);
    if (path == DailyPuzzlePath)   // KEL-86: paylaşılan bağlantının WhatsApp önizlemesi
        html = SiteFiles.WithOpenGraph(html, "Wordfinde – Günün bulmacası", "Bugün herkese aynı 5 Almanca kelime. Kaç dakikada bulursun? Kayıt gerekmez.");
    if (path!.StartsWith(Friends.InvitePath, StringComparison.OrdinalIgnoreCase))   // KEL-140: aramada çıkmaz, önizlemede isim yazmaz
    {
        ctx.Response.Headers["X-Robots-Tag"] = "noindex";
        html = SiteFiles.WithOpenGraph(html, "Wordfinde – Arkadaş daveti", "Almanca kelimeleri birlikte öğrenelim. Kayıt gerekmez, hemen oyna.")
            .Replace("content=\"index, follow, max-image-preview:large\"", "content=\"noindex\"");
    }
    await ctx.Response.WriteAsync(html);
});

var contentTypes = new FileExtensionContentTypeProvider();
contentTypes.Mappings[".webmanifest"] = "application/manifest+json";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = contentTypes,
    OnPrepareResponse = ctx =>
    {
        var h = ctx.Context.Response.Headers;
        if (ctx.Context.Request.Query.ContainsKey("v"))
            h.CacheControl = "public, max-age=31536000, immutable";   // ?v=sürüm ile istenen CSS/JS
        else if (ctx.File.Name.EndsWith(".webmanifest") || ctx.File.Name.EndsWith(".html"))
            h.CacheControl = "no-cache";
        else
            h.CacheControl = "public, max-age=86400";                  // ikonlar, görseller: 1 gün
    }
});

// Sağlık kontrolü: deploy sonrası "uygulama ayakta ve veritabanı açılıyor mu?"
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = (ctx, report) => ctx.Response.WriteAsJsonAsync(new { status = report.Status.ToString(), version = AppInfo.Version }),
});

app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapAdmin();   // /admin sayfaları ve /api/admin (KEL-50)
app.MapContentPages();   // Hakkımızda, İletişim ve konu konu kelime listeleri
app.MapAgent();   // Claude'un dar yetkili API'si, /api/agent (KEL-93)

var api = app.MapGroup("/api");
// KEL-59: engellenen oyuncu oyuna giremez, açıklamalı 403 alır
api.AddEndpointFilter(async (fc, next) =>
{
    var result = await next(fc);
    return fc.HttpContext.Items.ContainsKey("banned")
        ? Results.Json(new { error = "Hesabınız askıya alındı." }, statusCode: 403)
        : result;
});

// KEL-60: oyunun panelden değiştirilebilen ayarları ve duyuru (herkese açık)
api.MapGet("/config", (GameSettings s) => Results.Ok(new
{
    hintMeaningCost = s.Int("hint.meaningCost"), hintLetterCost = s.Int("hint.letterCost"),
    autoHintSeconds = s.Int("hint.autoSeconds"), autoHintRepeatSeconds = s.Int("hint.autoRepeatSeconds"),
    recallBonus = s.Int("score.recallBonus"),   // KEL-79
    kinds = new { listen = s.Int("kind.listenEvery"), article = s.Int("kind.articleEvery"), exam = s.Int("kind.examEvery"), speed = s.Int("kind.speedEvery"), from = LevelKinds.FirstSpecialLevel },   // KEL-82
    announcement = s.Get("announcement"),
    // KEL-65: reklam ayarları (ads.txt içeriği gönderilmez)
    ads = new
    {
        enabled = s.Bool("ads.enabled") && s.Get("ads.client").Length > 0,
        testMode = s.Bool("ads.testMode"), client = s.Get("ads.client"),
        freeLevels = s.Int("ads.freeLevels"), interstitialEvery = s.Int("ads.interstitialEvery"),
        minMinutesBetween = s.Int("ads.minMinutesBetween"),
        rewarded = s.Bool("ads.rewardedEnabled"), rewardCoins = s.Int("ads.rewardCoins"), rewardDailyLimit = s.Int("ads.rewardDailyLimit"),
        banner = s.Bool("ads.bannerEnabled"),
    },
}));
api.MapGet("/announcement", (GameSettings s) => Results.Ok(new { text = s.Get("announcement") }));

// Sürüm (KEL-39): oyunun altında ve Ayarlar'da görünen numarayla aynı
api.MapGet("/version", () => Results.Ok(new { version = AppInfo.Version, commit = AppInfo.Commit, buildDate = AppInfo.BuildDate }));

// ---- Oyuncu (KEL-40) ----
// Kimlik: kayıtta sunucu rastgele bir cihaz anahtarı (token) verir; istekler "Authorization: Bearer <token>" ile gelir.
// İsim artık şifre değildir: aynı isimle ikinci kayıt reddedilir. Başka cihaz için kurtarma kodu kullanılır.

// Yeni oyuncu
api.MapPost("/players", async (LoginRequest req, GameDbContext db, GameSettings settings) =>
{
    if (Auth.ValidateName(req.Name, out var name) is { } err) return Results.BadRequest(err);
    var key = Auth.NameKey(name);
    if (await db.Players.AnyAsync(p => p.NameKey == key))
        return Results.Conflict(new { error = "Bu isim kullanılıyor, başka bir isim seç. Bu senin hesabınsa kurtarma kodunla gir.",
                                      suggestions = await Guests.SuggestAsync(db, name) });

    var code = Auth.NewRecoveryCode();
    var player = new Player { Name = name, NameKey = key, RecoveryHash = Auth.RecoveryHash(code), LastPlayedAt = DateTime.UtcNow,
                              Coins = settings.Int("game.startCoins") };
    db.Players.Add(player);
    var token = Auth.IssueToken(db, player);
    await db.SaveChangesAsync();
    return Results.Ok(new { token, recoveryCode = code, player = await PlayerView(db, player) });
}).RequireRateLimiting("auth");

// KEL-78: "Hemen oyna": isim sormadan misafir hesabı. İsim ve kurtarma kodu birkaç bölüm sonra istenir.
api.MapPost("/players/guest", async (GameDbContext db, GameSettings settings) =>
{
    var name = await Guests.FreeNameAsync(db);
    var player = new Player { Name = name, NameKey = Auth.NameKey(name), IsGuest = true, LastPlayedAt = DateTime.UtcNow,
                              Coins = settings.Int("game.startCoins") };
    db.Players.Add(player);
    var token = Auth.IssueToken(db, player);
    await db.SaveChangesAsync();
    return Results.Ok(new { token, player = await PlayerView(db, player) });
}).RequireRateLimiting("auth");

// Kurtarma koduyla başka cihazdan / tarayıcı verisi silindikten sonra giriş
api.MapPost("/players/recover", async (RecoverRequest req, GameDbContext db) =>
{
    var normalized = Auth.NormalizeCode(req.Code);
    if (normalized.Length != 12) return Results.BadRequest("Kurtarma kodu KELI-XXXX-XXXX-XXXX biçiminde olmalı.");
    var hash = Auth.RecoveryHash(normalized);
    var player = await db.Players.FirstOrDefaultAsync(p => p.RecoveryHash == hash);
    if (player is null || player.Status == PlayerStatus.System) return Results.BadRequest("Kurtarma kodu bulunamadı. Harfleri kontrol et.");
    if (player.Status == PlayerStatus.Banned) return Results.Json(new { error = "Hesabınız askıya alındı." }, statusCode: 403);
    var token = Auth.IssueToken(db, player);
    await db.SaveChangesAsync();
    return Results.Ok(new { token, player = await PlayerView(db, player) });
}).RequireRateLimiting("auth");

// Eski sürümden geçiş: cihazda sadece oyuncu id'si kayıtlıysa ve hesabın hiç anahtarı yoksa bir kez anahtar verilir
api.MapPost("/players/claim", async (ClaimRequest req, GameDbContext db) =>
{
    var player = await db.Players.FindAsync(req.PlayerId);
    if (player is null || player.Status != PlayerStatus.Active) return Results.NotFound();
    if (await db.PlayerTokens.AnyAsync(t => t.PlayerId == player.Id))
        return Results.Json(new { error = "Bu hesap zaten bir cihaza bağlı. Kurtarma koduyla gir." }, statusCode: 403);
    var code = Auth.NewRecoveryCode();
    player.RecoveryHash = Auth.RecoveryHash(code);
    var token = Auth.IssueToken(db, player);
    await db.SaveChangesAsync();
    return Results.Ok(new { token, recoveryCode = code, player = await PlayerView(db, player) });
}).RequireRateLimiting("auth");

// Bundan sonraki uçlar oturum anahtarı ister
var me = api.MapGroup("/players/me");
me.MapShop(PlayerView);   // KEL-84

me.MapGet("", async (HttpContext ctx, GameDbContext db) =>
    await Auth.CurrentPlayerAsync(ctx, db) is { } p ? Results.Ok(await PlayerView(db, p)) : Results.Unauthorized());

// Hesabım sayfası
me.MapGet("/account", async (HttpContext ctx, GameDbContext db, DailyGoals daily) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    var byLevel = await db.LearnedWords.Where(l => l.PlayerId == p.Id)
        .GroupBy(l => l.Word!.Cefr).Select(g => new { Cefr = g.Key, Count = g.Count() }).ToListAsync();
    var totalStars = await db.LevelResults.Where(r => r.PlayerId == p.Id).SumAsync(r => (int?)r.Stars) ?? 0;
    var completed = await db.LevelResults.CountAsync(r => r.PlayerId == p.Id);
    var devices = await db.PlayerTokens.CountAsync(t => t.PlayerId == p.Id);
    return Results.Ok(new
    {
        player = await PlayerView(db, p),
        p.CreatedAt, p.LastPlayedAt, TotalStars = totalStars, CompletedLevels = completed, Devices = devices,
        Streak = DailyGoals.EffectiveStreak(p, daily.Today()), p.BestStreak,
        ArticleQuizzes = await db.ArticleQuizzes.CountAsync(q => q.PlayerId == p.Id && q.CompletedAt != null),
        Learned = new[] { "A1", "A2", "B1", "B2" }.Select(c => new { Cefr = c, Count = byLevel.FirstOrDefault(x => x.Cefr == c)?.Count ?? 0 }),
    });
});

// İsim değiştir
me.MapPut("/name", async (LoginRequest req, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    if (Auth.ValidateName(req.Name, out var name) is { } err) return Results.BadRequest(err);
    var key = Auth.NameKey(name);
    if (await db.Players.AnyAsync(x => x.NameKey == key && x.Id != p.Id))
        return Results.Conflict(new { error = "Bu isim kullanılıyor, başka bir isim seç.", suggestions = await Guests.SuggestAsync(db, name) });
    p.Name = name;
    p.NameKey = key;
    p.IsGuest = false;   // KEL-78: artık skor tablosunda görünür
    await db.SaveChangesAsync();
    cache.Remove("lb:all"); cache.Remove("lb:week");
    return Results.Ok(await PlayerView(db, p));
});

// Yeni kurtarma kodu (eskisi geçersiz olur)
me.MapPost("/recovery", async (HttpContext ctx, GameDbContext db) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    var code = Auth.NewRecoveryCode();
    p.RecoveryHash = Auth.RecoveryHash(code);
    await db.SaveChangesAsync();
    return Results.Ok(new { recoveryCode = code });
});

// Çıkış: sadece bu cihazın anahtarı silinir
me.MapPost("/logout", async (HttpContext ctx, GameDbContext db) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is null) return Results.Unauthorized();
    if (ctx.Items["tokenId"] is int tid) await db.PlayerTokens.Where(t => t.Id == tid).ExecuteDeleteAsync();
    return Results.NoContent();
});

// Öğrenilen kelimeler (sözlük ekranı)
me.MapGet("/words", async (HttpContext ctx, GameDbContext db) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    var now = DateTime.UtcNow;
    return Results.Ok(await db.LearnedWords.Where(l => l.PlayerId == p.Id)
        .OrderByDescending(l => l.LastSeen)
        .Select(l => new { l.Word!.Id, l.Word.Cefr, l.Word.Article, l.Word.German, l.Word.Turkish, l.Word.Type,
                           l.TimesFound, l.Box, l.HardCount, Hard = l.Box == 0, l.Word.Topic, Due = l.NextReview <= now })
        .ToListAsync());
});

// İpucu: altın harcar (sunucu tarafında kontrol edilir)
me.MapPost("/spend", async (SpendRequest req, HttpContext ctx, GameDbContext db, GameSettings settings, DailyGoals daily) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    // Sadece ipucu fiyatları harcanabilir (KEL-60: fiyatlar panelden değişebilir)
    if (req.Amount != settings.Int("hint.meaningCost") && req.Amount != settings.Int("hint.letterCost"))
        return Results.BadRequest("İpucu fiyatı değişti. Sayfayı yenile.");
    if (req.Amount <= 0 || p.Coins < req.Amount) return Results.BadRequest("Yeterli altın yok.");
    p.Coins -= req.Amount;
    if (req.SessionId == "puzzle")   // günün bulmacasında alınan ipucu (KEL-86)
    {
        var day = daily.Today();
        await db.DailyPuzzleResults.Where(x => x.PlayerId == p.Id && x.Date == day && x.CompletedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.HintsUsed, x => x.HintsUsed + 1));
    }
    else if (req.SessionId?.StartsWith("duel-") == true && int.TryParse(req.SessionId[5..], out var duelId))   // düelloda alınan ipucu (KEL-141)
        await db.DuelResults.Where(x => x.DuelId == duelId && x.PlayerId == p.Id && x.CompletedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.HintsUsed, x => x.HintsUsed + 1));
    else if (!string.IsNullOrEmpty(req.SessionId))   // bölüm içinde alınan ipucu: yıldız hesabı için sunucu sayar (KEL-22)
    {
        var s = await db.LevelSessions.FirstOrDefaultAsync(x => x.Id == req.SessionId && x.PlayerId == p.Id && x.CompletedAt == null);
        if (s is not null) s.HintsUsed++;
    }
    await db.SaveChangesAsync();
    return Results.Ok(new { p.Coins });
});

// ---- Günlük seri ve hedef (KEL-18) ----
me.MapGet("/daily", async (HttpContext ctx, GameDbContext db, DailyGoals daily) =>
    await Auth.CurrentPlayerAsync(ctx, db) is { } p ? Results.Ok(await daily.StatusAsync(db, p)) : Results.Unauthorized());

Reminders.Map(me);   // seri hatırlatması (KEL-85)

// ---- Artikel bonus turu (KEL-17) ----
// Doğru artikeller istemciye gönderilmez: her cevap ayrı kontrol edilir, kelime başına bir cevap.
me.MapPost("/quiz", async (QuizStartRequest req, HttpContext ctx, GameDbContext db, ArticleQuizService quizzes) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    var (quiz, words, error) = await quizzes.StartAsync(db, p, req.Level);
    if (error is not null) return Results.BadRequest(error);
    return Results.Ok(new
    {
        quizId = quiz!.Id, level = quiz.LevelNo,
        words = words.Select(w => new { w.Id, w.German, w.Turkish, w.Cefr, w.Plural }),
    });
});

me.MapPost("/quiz/{id}/answer", async (string id, QuizAnswerRequest req, HttpContext ctx, GameDbContext db, ArticleQuizService quizzes, IMemoryCache cache) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    var q = await db.ArticleQuizzes.FirstOrDefaultAsync(x => x.Id == id && x.PlayerId == p.Id);
    if (q is null) return Results.NotFound("Bonus tur bulunamadı.");
    var r = await quizzes.AnswerAsync(db, p, q, req.WordId, req.Article);
    if (r.Error is not null) return Results.BadRequest(r.Error);
    await db.SaveChangesAsync();
    if (r.Finished && r.Points > 0) { cache.Remove("lb:all"); cache.Remove("lb:week"); }
    return Results.Ok(new { r.Ok, r.Article, r.Finished, r.Correct, r.Total, r.Coins, r.Points,
                            player = r.Finished ? await PlayerView(db, p) : null });
});

// ---- Bölüm ----
api.MapGet("/levels/{level:int}", async (int level, string? pwa, string? plat, HttpContext ctx, LevelGenerator gen, GameDbContext db) =>
{
    if (level < 1) return Results.BadRequest();
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    if (level > p.UnlockedLevel) return Results.BadRequest("Bu bölüm henüz kilitli.");
    var dto = await gen.GenerateAsync(level, p.Id);
    // KEL-22: hangi kelimelerin verildiğini sunucu hatırlar; puan sadece bunlardan hesaplanır.
    var session = new LevelSession
    {
        Id = Auth.NewToken(), PlayerId = p.Id, LevelNo = level,
        WordIds = string.Join(',', dto.Words.Select(w => w.Id)), StartedAt = DateTime.UtcNow,
        // KEL-56: istatistik. Eski oturumlar artık silinmez; StatsService 180 gün sonra temizler.
        WordsTotal = dto.Words.Count, Cefr = StatsService.CefrMix(dto.Words.Select(w => w.Cefr)),
        Platform = StatsService.Platform(plat, ctx.Request.Headers.UserAgent.ToString()),
        IsPwa = pwa == "1", AppVersion = AppInfo.Version, Kind = dto.Kind,
    };
    db.LevelSessions.Add(session);
    await db.SaveChangesAsync();
    return Results.Ok(dto with { SessionId = session.Id });
});

// Bölüm tamamlandı
api.MapPost("/levels/{level:int}/complete", async (int level, CompleteRequest req, HttpContext ctx, GameDbContext db, IMemoryCache cache, GameSettings settings,
                                                   DailyGoals daily, ArticleQuizService quizzes) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    if (level < 1 || level > p.UnlockedLevel) return Results.BadRequest("Bu bölüm henüz kilitli.");

    // KEL-22: puan istemciden gelmez. Sunucu, verdiği oturumdaki kelimelerden hesaplar.
    if (string.IsNullOrEmpty(req.SessionId))
        return Results.BadRequest("Oyun güncellendi. Sayfayı yenileyip bölümü tekrar oyna.");
    var session = await db.LevelSessions.FirstOrDefaultAsync(x => x.Id == req.SessionId && x.PlayerId == p.Id && x.LevelNo == level);
    if (session is null) return Results.BadRequest("Bölüm oturumu bulunamadı. Bölümü yeniden başlat.");
    // KEL-77: cevap yolda kaybolursa oyun aynı sonucu yeniden gönderir; kayıtlı puan ve yıldız geri döner
    if (session.CompletedAt is not null) return AlreadySaved(session);

    var sessionIds = session.WordIds.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToList();
    var words = await db.Words.Where(w => sessionIds.Contains(w.Id)).ToDictionaryAsync(w => w.Id);
    // KEL-79: anlamı gizli gelen tekrar kelimesi ipucusuz bulunduysa "Hatırladın!" bonusu
    var known = settings.ShowsMeaning(level, isNew: false) ? []
        : await db.LearnedWords.Where(l => l.PlayerId == p.Id && sessionIds.Contains(l.WordId)).Select(l => l.WordId).ToListAsync();
    if (session.Kind == LevelKinds.Listen && req.Muted) known = [];   // "Dinleyemiyorum": anlamlar açıldı (KEL-82)
    if (session.Kind == LevelKinds.Speed) known = [];   // hız bölümünde anlam hep yazar (KEL-105)
    // KEL-82: artikel avında seçilen artikel
    var articleHunt = session.Kind == LevelKinds.Article;
    bool ArticleRight(WordResult r) => words.TryGetValue(r.WordId, out var w) && w.Article is not null && r.Article == w.Article;
    var doubled = articleHunt ? (req.Results ?? []).Where(ArticleRight).Select(r => r.WordId).ToHashSet() : null;
    var recalled = (req.Results ?? []).Where(r => !r.Hinted && r.SolvedAtMs is not null).Select(r => r.WordId).Distinct().Count(known.Contains);
    var wrongTries = (req.Results ?? []).Sum(r => (long)Math.Clamp(r.WrongBefore, 0, 999));
    var calc = ScoreCalculator.Calculate(level, sessionIds, words,
                                         req.Results?.Select(r => new WordResultInput(r.WordId, r.SolvedAtMs)).ToList(), req.Seconds,
                                         Math.Max(session.HintsUsed, req.HintsUsed),
                                         DateTime.UtcNow - session.StartedAt, settings.ScoreRules, recalled, doubled, (int)Math.Min(wrongTries, 9999));
    if (calc.Error is not null) return Results.BadRequest(calc.Error);
    // Aynı sonuç aynı anda iki kez gelirse sadece ilki işlenir (KEL-77)
    await using var tx = await db.Database.BeginTransactionAsync();
    var claimedAt = DateTime.UtcNow;
    if (await db.LevelSessions.Where(x => x.Id == session.Id && x.CompletedAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(x => x.CompletedAt, claimedAt)) == 0)
        return Results.Conflict(new { error = "Bu bölüm zaten kaydedildi.", saved = true });
    session.CompletedAt = claimedAt;
    RecordStats(db, session, p.Id, sessionIds, req, calc);
    var (score, stars, coinsEarned, levelBonus, speedBonus, wordPoints) =
        (calc.Score, calc.Stars, calc.Coins, calc.LevelBonus, calc.SpeedBonus, calc.WordPoints);
    var result = await db.LevelResults.FirstOrDefaultAsync(r => r.PlayerId == p.Id && r.LevelNo == level);
    var firstTime = result is null;
    if (result is null)
    {
        result = new LevelResult { PlayerId = p.Id, LevelNo = level };
        db.LevelResults.Add(result);
    }
    result.Stars = Math.Max(result.Stars, stars);
    result.BestScore = Math.Max(result.BestScore, score);
    result.PlayedAt = DateTime.UtcNow;

    p.LastPlayedAt = DateTime.UtcNow;
    var gained = firstTime ? score : score / 4;   // tekrar oynamak da biraz puan verir
    p.Score += gained;
    db.ScoreEvents.Add(new ScoreEvent { PlayerId = p.Id, Points = gained, At = DateTime.UtcNow });
    // KEL-105: hız bölümünün ödülü ilk bitirişte değil, ilk zamanında bitirişte verilir (sonradan tekrar denenebilir)
    bool? inTime = session.Kind != LevelKinds.Speed ? null
        : sessionIds.All(id => req.Results?.Any(r => r.WordId == id && r.SolvedAtMs <= settings.SpeedLimit(sessionIds.Count) * 1000L) == true);
    var rewarded = inTime is null ? firstTime : inTime.Value && await Shop.AddItemAsync(db, p.Id, $"speed-{level}", 0) == 1;
    var retry = inTime == false && !await db.PlayerItems.AnyAsync(i => i.PlayerId == p.Id && i.ItemId == $"speed-{level}");
    var kindReward = rewarded ? settings.KindReward(session.Kind ?? LevelKinds.Normal) : 0;   // KEL-82
    p.Coins += coinsEarned + kindReward;
    if (level >= p.UnlockedLevel) p.UnlockedLevel = level + 1;

    // Aralıklı tekrar: her kelime için kolay/zor sonucunu işle
    var now = DateTime.UtcNow;
    var results = (req.Results ?? []).GroupBy(r => r.WordId).ToDictionary(g => g.Key, g => g.First());
    var repeats = 0;   // KEL-85: günlük hedefin altın kademesi
    foreach (var wid in sessionIds.Distinct())
    {
        results.TryGetValue(wid, out var wr);
        var hard = wr is not null && (SpacedRepetition.IsHard(wr.Hinted, wr.Seconds) || (articleHunt && wr.Article is not null && !ArticleRight(wr)));
        var lw = await db.LearnedWords.FindAsync(p.Id, wid);
        if (lw is null)
        {
            lw = new LearnedWord { PlayerId = p.Id, WordId = wid };
            db.LearnedWords.Add(lw);
        }
        if (DailyGoals.IsRepeat(lw, hard, now)) repeats++;
        lw.TimesFound++;
        lw.LastSeen = now;
        SpacedRepetition.Apply(lw, hard, now);
    }
    var inviteReward = firstTime ? await Friends.RewardInviteAsync(db, settings, p, level) : 0;   // KEL-140
    var day = await daily.OnLevelCompletedAsync(db, p, sessionIds.Distinct().Count(), repeats: repeats);   // KEL-18
    await db.SaveChangesAsync();
    await tx.CommitAsync();
    cache.Remove("lb:all"); cache.Remove("lb:week");   // skor tablosu yeni puanı hemen göstersin
    var quiz = await quizzes.IsAvailableAsync(db, p.Id, level);   // KEL-17

    return Results.Ok(new { score, stars, coinsEarned, levelBonus, speedBonus, wordPoints, calc.RecallBonus, kind = session.Kind, kindReward, inTime, retry,
                            worldDone = firstTime && Worlds.Of(level)?.To == level,   // KEL-83
                            hintsUsed = Math.Max(session.HintsUsed, req.HintsUsed), wrongTries, inviteReward, daily = day, quiz, player = await PlayerView(db, p) });
});

me.MapBadges();                    // rozetler (KEL-87)
me.MapReviewRounds(PlayerView);     // sözlükten tekrar turu (KEL-88)
me.MapWorlds(PlayerView);           // konu dünyaları, sandıklar ve DTZ ilerlemesi (KEL-83)
api.MapFeedback(AppInfo.Version);   // KEL-75
api.MapDailyPuzzle(PlayerView);     // KEL-86
api.MapFriends();                   // arkadaşlar ve davet (KEL-139, KEL-140)
api.MapDuels(PlayerView);           // düello (KEL-141)

// ---- Skor tablosu (KEL-46) ----
// Sadece ad, puan, bölüm, seviye ve istatistik döner: oyuncu id'si, anahtar, kurtarma kodu ve altın asla.
// KEL-74: sadece giriş yapmış oyuncular görür; oturumsuz istek 401 alır (ad/puan sızmaz)
api.MapGet("/leaderboard", async (string? period, int? take, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is null) return Results.Unauthorized();
    ctx.Response.Headers.CacheControl = "private, no-store";
    var week = period == "week";
    var n = Math.Clamp(take ?? 10, 1, 100);
    var rows = await cache.GetOrCreateAsync($"lb:{(week ? "week" : "all")}", e =>
    {
        e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
        return Leaderboard.RankAsync(db, week);
    });
    return Results.Ok(rows!.Take(n).Select(r => r.Public()));
});

// Oyuncunun kendi sırası (ilk 50'de değilse listenin altında gösterilir)
api.MapGet("/leaderboard/me", async (string? period, HttpContext ctx, GameDbContext db, IMemoryCache cache) =>
{
    if (await Auth.CurrentPlayerAsync(ctx, db) is not { } p) return Results.Unauthorized();
    var week = period == "week";
    var rows = await cache.GetOrCreateAsync($"lb:{(week ? "week" : "all")}", e =>
    {
        e.AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30);
        return Leaderboard.RankAsync(db, week);
    });
    var me = rows!.FirstOrDefault(r => r.PlayerId == p.Id);
    return Results.Ok(me?.Public() ?? (object)new { rank = (int?)null, name = p.Name, score = 0, level = Math.Max(1, p.UnlockedLevel - 1), cefr = Leaderboard.Cefr(p.UnlockedLevel) });
});

api.MapGet("/stats", async (GameDbContext db) =>
    await db.Words.Where(w => w.IsActive).GroupBy(w => w.Cefr).Select(g => new { Cefr = g.Key, Count = g.Count() }).ToListAsync());

app.Run();

// KEL-56: oturumun istatistik alanları ve her kelimenin sonucu. İstemciden gelen sayılar sınırlandırılır.
static void RecordStats(GameDbContext db, LevelSession s, int playerId, List<int> sessionIds, CompleteRequest req, ScoreCalculator.Result calc)
{
    var results = (req.Results ?? []).GroupBy(r => r.WordId).ToDictionary(g => g.Key, g => g.First());
    var elapsed = (int)Math.Ceiling((DateTime.UtcNow - s.StartedAt).TotalSeconds);
    s.DurationSec = Math.Clamp(req.Seconds, 0, Math.Max(0, elapsed));
    s.Score = calc.Score;
    s.Stars = calc.Stars;
    s.ShufflesUsed = Math.Clamp(req.ShufflesUsed, 0, 999);
    s.WordsFound = sessionIds.Distinct().Count();
    var wrong = 0;
    foreach (var wid in sessionIds.Distinct())
    {
        results.TryGetValue(wid, out var r);
        var before = Math.Clamp(r?.WrongBefore ?? 0, 0, 999);
        wrong += before;
        db.WordAttempts.Add(new WordAttempt
        {
            SessionId = s.Id, PlayerId = playerId, WordId = wid, Found = true,
            Hinted = r?.Hinted ?? false, HintLetters = Math.Clamp(r?.HintLetters ?? 0, 0, 15),
            SecondsToFind = r is null ? null : Math.Clamp(r.Seconds, 0, s.DurationSec ?? 0),
            WrongTriesBefore = before,
        });
    }
    s.WrongTries = wrong;
    var at = DateTime.UtcNow;
    foreach (var text in (req.WrongGuesses ?? []).Select(StatsService.CleanGuess).OfType<string>().Distinct().Take(StatsService.MaxWrongGuesses))
        db.WrongGuesses.Add(new WrongGuess { SessionId = s.Id, Text = text, At = at });
}

static IResult AlreadySaved(LevelSession s) =>
    Results.Conflict(new { error = "Bu bölüm zaten kaydedildi.", saved = true, stars = s.Stars, score = s.Score });

static async Task<object> PlayerView(GameDbContext db, Player p)
{
    var stars = await db.LevelResults.Where(r => r.PlayerId == p.Id)
        .ToDictionaryAsync(r => r.LevelNo, r => r.Stars);
    var learnedCount = await db.LearnedWords.CountAsync(l => l.PlayerId == p.Id);
    var hardCount = await db.LearnedWords.CountAsync(l => l.PlayerId == p.Id && l.Box == 0);
    return new { p.Id, p.Name, p.Score, p.Coins, p.UnlockedLevel, Stars = stars, LearnedCount = learnedCount, HardCount = hardCount,
                 p.BestStreak, p.IsGuest,
                 p.TileSkin, p.Background, Avatar = Shop.AvatarIcon(p.Avatar) };
}

record LoginRequest(string? Name);
record RecoverRequest(string? Code);
record ClaimRequest(int PlayerId);
record SpendRequest(int Amount, string? SessionId = null);
record QuizStartRequest(int Level);
record QuizAnswerRequest(int WordId, string? Article);
/// <param name="SolvedAtMs">Bölüm başından (duraklatmalar hariç) kelimenin bulunduğu ana kadar geçen süre.</param>
// HintLetters: bu kelimede açılan harf sayısı; WrongBefore: bu kelimeyi bulmadan önceki yanlış deneme sayısı (KEL-56).
record WordResult(int WordId, bool Hinted, int Seconds, int? SolvedAtMs = null, int HintLetters = 0, int WrongBefore = 0, string? Article = null);
/// <summary>WordPoints ve WordIds eski istemciler için duruyor, sunucu bunları kullanmaz (KEL-22).</summary>
record CompleteRequest(string? SessionId, int HintsUsed, int Seconds, List<WordResult>? Results,
                       int WordPoints = 0, List<int>? WordIds = null,
                       int ShufflesUsed = 0, List<string>? WrongGuesses = null, bool Muted = false);

class DatabaseHealthCheck(GameDbContext db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct) && await db.Words.AnyAsync(ct)
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("Veritabanına ulaşılamıyor ya da kelime yok.");
}

class AssetVersion
{
    private readonly string _root;
    private readonly Dictionary<string, string> _cache = new();
    public string Version { get; }

    public AssetVersion(string webRoot)
    {
        _root = webRoot;
        using var sha = System.Security.Cryptography.SHA256.Create();
        if (!Directory.Exists(webRoot)) { Version = "dev"; return; }
        foreach (var f in Directory.EnumerateFiles(webRoot, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            var name = System.Text.Encoding.UTF8.GetBytes(Path.GetRelativePath(webRoot, f).Replace('\\', '/'));
            sha.TransformBlock(name, 0, name.Length, null, 0);
            var bytes = File.ReadAllBytes(f);
            sha.TransformBlock(bytes, 0, bytes.Length, null, 0);
        }
        sha.TransformFinalBlock([], 0, 0);
        Version = Convert.ToHexString(sha.Hash!)[..10].ToLowerInvariant();
    }

    public string Render(string file)
    {
        lock (_cache)
        {
            if (!_cache.TryGetValue(file, out var text))
            {
                var path = Path.Combine(_root, file);
                text = File.Exists(path) ? File.ReadAllText(path).Replace("{{v}}", Version).Replace("{{appver}}", AppInfo.Version) : "";
                _cache[file] = text;
            }
            return text;
        }
    }
}

/// <summary>Uygulama sürümü: csproj'daki &lt;Version&gt;; git ile derlenince "+commit" eki de gelir.</summary>
static class AppInfo
{
    private static readonly System.Reflection.Assembly Asm = typeof(AppInfo).Assembly;
    private static readonly string Informational =
        Asm.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
           .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion ?? "0.0.0";
    public static string Version { get; } = Informational.Split('+')[0];
    public static string? Commit { get; } = Informational.Contains('+') ? Informational.Split('+')[1][..Math.Min(7, Informational.Split('+')[1].Length)] : null;
    public static DateTime BuildDate { get; } = File.GetLastWriteTimeUtc(Asm.Location);
}

/// <summary>robots.txt ve sitemap.xml: adres panel ayarından gelir (KEL-62).</summary>
static class SiteFiles
{
    /// <summary>Paylaşım kartının başlığını ve açıklamasını değiştirir (og:title, og:description).</summary>
    public static string WithOpenGraph(string html, string title, string description)
    {
        string Set(string text, string property, string value) => System.Text.RegularExpressions.Regex.Replace(text,
            $"(<meta property=\"{property}\" content=\")[^\"]*", m => m.Groups[1].Value + System.Net.WebUtility.HtmlEncode(value));
        return Set(Set(html, "og:title", title), "og:description", description);
    }

    public static string Robots(string baseUrl) =>
        "User-agent: *\nAllow: /\nDisallow: /api/\nDisallow: /admin\nDisallow: /health\n\n" + $"Sitemap: {baseUrl}/sitemap.xml\n";

    public static string Sitemap(string baseUrl, DateTime lastMod, IEnumerable<string> pages) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
          <url>
            <loc>{baseUrl}/</loc>
            <lastmod>{lastMod:yyyy-MM-dd}</lastmod>
            <changefreq>weekly</changefreq>
            <priority>1.0</priority>
          </url>
        {string.Concat(pages.Select(p => $"  <url>\n    <loc>{baseUrl}{p}</loc>\n    <changefreq>monthly</changefreq>\n    <priority>0.6</priority>\n  </url>\n"))}  <url>
            <loc>{baseUrl}/impressum</loc>
            <changefreq>yearly</changefreq>
            <priority>0.2</priority>
          </url>
          <url>
            <loc>{baseUrl}/datenschutz</loc>
            <changefreq>yearly</changefreq>
            <priority>0.2</priority>
          </url>
        </urlset>

        """;
}

/// <summary>Skor tablosu sıralaması (KEL-46). Eşitlikte: puan ↓, bölüm ↓, kayıt tarihi ↑.</summary>
static class Leaderboard
{
    public record Row(int PlayerId, int Rank, string Name, int Score, int Level, string Cefr, int LearnedCount, int Stars, string? Avatar = null)
    {
        public object Public() => new { rank = Rank, name = Name, score = Score, level = Level, cefr = Cefr, learnedCount = LearnedCount, stars = Stars, avatar = Avatar };
    }

    /// <summary>Oyuncunun şu an oynadığı bölümün dil seviyesi (bölüm haritasındaki aşamalarla aynı).</summary>
    public static string Cefr(int level) => LevelGenerator.CefrOf(level);

    /// <summary>Haftanın başı: Almanya saatiyle pazartesi 00:00, UTC olarak.</summary>
    public static DateTime WeekStartUtc()
    {
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, tz).Date;
        var monday = local.AddDays(-(((int)local.DayOfWeek + 6) % 7));
        return TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(monday, DateTimeKind.Unspecified), tz);
    }

    public static async Task<List<Row>> RankAsync(GameDbContext db, bool week)
    {
        // KEL-59: gizlenen, engellenen ve sistem hesapları, KEL-78: isim seçmemiş misafirler listede görünmez
        var players = await db.Players.Where(p => !p.HiddenFromLeaderboard && !p.IsGuest && p.Status == PlayerStatus.Active)
            .Select(p => new { p.Id, p.Name, p.Score, p.UnlockedLevel, p.CreatedAt, p.Avatar }).ToListAsync();
        Dictionary<int, int> points;
        if (week)
        {
            var from = WeekStartUtc();
            points = await db.ScoreEvents.Where(e => e.At >= from).GroupBy(e => e.PlayerId)
                .Select(g => new { g.Key, Sum = g.Sum(e => e.Points) }).ToDictionaryAsync(x => x.Key, x => x.Sum);
        }
        else points = players.ToDictionary(p => p.Id, p => p.Score);

        var learned = await db.LearnedWords.GroupBy(l => l.PlayerId).Select(g => new { g.Key, C = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.C);
        var stars = await db.LevelResults.GroupBy(r => r.PlayerId).Select(g => new { g.Key, S = g.Sum(r => r.Stars) }).ToDictionaryAsync(x => x.Key, x => x.S);

        return players
            .Select(p => new { p, pts = points.GetValueOrDefault(p.Id) })
            .Where(x => x.pts > 0)                       // hiç puanı olmayanlar listelenmez
            .OrderByDescending(x => x.pts).ThenByDescending(x => x.p.UnlockedLevel).ThenBy(x => x.p.CreatedAt).ThenBy(x => x.p.Id)
            .Select((x, i) => new Row(x.p.Id, i + 1, x.p.Name, x.pts, Math.Max(1, x.p.UnlockedLevel - 1), Cefr(x.p.UnlockedLevel),
                learned.GetValueOrDefault(x.p.Id), stars.GetValueOrDefault(x.p.Id), Shop.AvatarIcon(x.p.Avatar)))
            .ToList();
    }
}

/// <summary>Testlerin WebApplicationFactory ile uygulamayı başlatabilmesi için (KEL-61).</summary>
public partial class Program;
