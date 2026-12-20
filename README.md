# KelimeOyunu 🇩🇪 → 🇹🇷

Almanca kelime öğreten, bölüm geçmeli bir web oyunu. **.NET 10 (ASP.NET Core Minimal API) + SQLite (EF Core)**.

## Çalıştırma
```bash
dotnet run
```
Tarayıcıda: http://localhost:5080

İlk açılışta `kelimeoyunu.db` (SQLite) oluşturulur ve `Data/kelimeler.txt` içindeki kelimeler yüklenir.

## Nasıl oynanır
- Üstteki boş kutular bulunacak Almanca kelimelerdir (yanında A1/A2/B1/B2 etiketi).
- Alttaki harflerin üzerinde **parmağını (veya fareyi) sürükleyerek** kelimeyi yaz, bırakınca kontrol edilir. Seçilen harfler sarı bir çizgiyle birleşir; bir önceki harfe geri sürüklersen son harf bırakılır.
- Her kelimenin harfleri ızgarada birbirine komşu (sadece yatay veya dikey, çapraz yok) bir yol olarak yerleştirilir, yani her kelime tek hamlede sürüklenebilir. Sürüklerken sadece sağ/sol/üst/alt komşuya geçilir; parmak hızlı gidip bir karoyu atlarsa aradaki karo otomatik eklenir.
- Izgarada iç boşluk kalmaz: harfler en küçük ızgaraya tam olarak yerleşir, eksik hücreler sadece son sırada ve ortalanmış olur. Her kelime bulunduktan sonra kalan harfler yeniden dizilir ve kayarak yeni yerlerine gider (`solveGapless()` in `game.js`).
- Karo boyutu ekranın genişliğine **ve** kalan yüksekliğine göre sığan en büyük değerdir (40–110 px). Ekran dönünce veya iOS adres çubuğu açılıp kapanınca yeniden hesaplanır. Yatay telefonda kelimeler solda, karolar sağda durur.
- İstersen harflere tek tek dokunarak da seçebilirsin; bilgisayarda klavyeyle de yazabilirsin (⌫ siler).
- Karolar, bölümdeki kelimelerin harflerinin **tamamıdır**. Bir kelimeyi farklı karolarla yazarsan kalan harfler otomatik yeniden yerleştirilir; ızgaranın sağ üst köşesindeki 🔀 da yeni bir yerleşim üretir. Yani oyuncu harf yüzünden asla tıkanmaz.
- Kelimeyi bulunca 2,6 sn'lik bir pencere açılır: **artikel + Almanca** (der mavi, die kırmızı, das yeşil) ve altında **Türkçesi**. Ses açıksa kelime Almanca okunur.
- Yanlış harf dizisi yazınca hemen uyarır ve temizler.

## Ses
- 🔊 **Okuma**: bulunan kelime Almanca okunur (Web Speech API, cihazdaki de-DE sesi seçilir).
- 🎵 **Efekt**: harf seçiminde "pop" sesi (sürüklerken her harfte ton yükselir), geri almada alçak ses, doğru/yanlış/bölüm sonu ve altın sesleri. Web Audio ile üretilir, dosya indirmez. İkisi de oyun ekranındaki ⚙️ **Ayarlar** penceresinden ayrı ayrı açılıp kapanır; okuma hızı (Yavaş/Normal) ve "Sesi test et" de oradadır (`localStorage`). Ayarlar açıkken süre durur. Alt çubukta sadece 🇹🇷 Anlam ve 💡 Harf ipuçları kalır.
- iPhone/iPad: Safari sesi ilk dokunuşta açılmadan çalmaz; `js/sfx.js` ilk dokunuşta ses motorlarını açar. Ses yine gelmezse telefonun sessiz modu açık olabilir, oyun bunu bir kez hatırlatır.

## Puan sistemi
- Her karonun puanı vardır (sık harf az, Ä/Ö/Ü/ß çok puan). Kelime puanı = karo puanları × 10.
- 12 sn içinde art arda bulunan kelimeler **kombo** çarpanı alır (x1.25 … x2).
- Bölüm sonu: bölüm bonusu (50 + 10×bölüm), hız bonusu, yıldız bonusu.
- ⭐⭐⭐ ipucu kullanmadan, ⭐⭐ en fazla 2 ipucuyla, ⭐ daha fazlasıyla.
- Altın (🪙) bölüm bitirerek kazanılır, ipuçlarına harcanır.

## İpuçları (tıkanmamak için)
- 🇹🇷 **Anlam** (🪙10): bir kelimenin Türkçesini gösterir.
- 💡 **Harf** (🪙25): bir kelimenin sıradaki harfini açar ve ilgili karoyu parlatır.
- 15 sn ilerleme yoksa ipucu butonu yanıp söner; **25 sn** ilerleme yoksa **ücretsiz** otomatik ipucu gelir, sonra her 20 sn'de bir tekrarlanır.
- İlk 3 bölümde Türkçe anlamlar baştan açıktır (ısınma).

## Aralıklı tekrar (zorlandığın kelimeler daha sık gelir)
- Her kelime için Leitner kutusu tutulur (`LearnedWord.Box`, 0–5).
- Kelimeyi **ipucuyla** (anlam/harf, otomatik ipucu dahil) ya da **45 sn'den uzun sürede** bulursan "zorlandın" sayılır: kutu 0'a düşer ve hemen sonraki bölümde tekrar gelir.
- Kolay bulursan bir üst kutuya çıkar; tekrar aralıkları: 0 → hemen, 1 → 10 dk, 2 → 12 saat, 3 → 2 gün, 4 → 6 gün, 5 → 15 gün.
- Her bölümde zamanı gelmiş 1 tekrar kelimesi (3+ zor kelime varsa 2) seçilir; seviye karışımından bağımsızdır, yani B1 bölümünde zorlandığın bir A1 kelimesi de gelebilir.
- Kelime penceresinde "zorlandığın kelime 💪", bölüm sonunda "🔁 tekrar gelecek" yazar. Sözlükte **🔁 Zorlandıklarım** filtresi var.
- Mantık: `Services/SpacedRepetition.cs`. Eski bir `kelimeoyunu.db` varsa yeni sütunlar açılışta `Data/DbUpgrader.cs` ile eklenir, ilerleme kaybolmaz.

## Zorluk artışı
| Bölüm | Kelime karışımı | Kelime sayısı |
|---|---|---|
| 1–10 | %100 A1 | 3–4 |
| 11–20 | %65 A1, %35 A2 | 4–5 |
| 21–35 | %25 A1, %50 A2, %25 B1 | 5–6 |
| 36–50 | %10 A1, %30 A2, %50 B1, %10 B2 | 6 |
| 51–70 | %20 A2, %50 B1, %30 B2 | 6 |
| 71+ | %15 A2, %40 B1, %45 B2 | 6 |

Kelime uzunluğu ve toplam harf sayısı da bölümle birlikte artar. Seçimde öğrenilmemiş kelimelere ve isimlere (artikel öğrenmek için) öncelik verilir; her bölümde 1 adet "tekrar" kelimesi gelebilir.

## Proje yapısı
```
Program.cs                 API uç noktaları + başlangıç (DB oluşturma, kelime yükleme), /health
Models/Entities.cs         Word, Player, PlayerToken, LevelResult, LearnedWord, LevelSession, WordAttempt, WrongGuess, DailyStat
Data/GameDbContext.cs      EF Core SQLite context
Data/WordSeeder.cs         kelimeler.txt → veritabanı (yeni ekler; sadece panelden düzenlenmemiş kelimeleri günceller)
Services/WordStore.cs      kelime düzenleme/ekleme/silme kuralları (yönetim paneli için)
Data/DbUpgrader.cs         eski veritabanına yeni sütunları ekler
Services/SpacedRepetition.cs Leitner kutusu / tekrar aralıkları
Services/Auth.cs           oyuncu anahtarı, kurtarma kodu, benzersiz isim
Data/kelimeler.txt         3627 kelime (A1 709, A2 1382, B1 884, B2 652; DTZ / günlük hayat)
Services/LevelGenerator.cs Bölüm üretimi, zorluk karışımı, karo puanları
Services/ScoreCalculator.cs sunucu tarafı puan hesabı (KEL-22)
Services/StatsService.cs   istatistik: günlük özet, eski kayıt temizliği (KEL-56)
Services/AdminAuth.cs      admin girişi: şifre özeti, cookie oturumu, deneme sınırı (KEL-50)
AdminUi/                   yönetim paneli sayfaları (wwwroot dışında, sadece admin'e)
wwwroot/                   index.html, css/game.css, js/game.js (oyun arayüzü), js/sfx.js (ses efektleri + sesli okuma)
wwwroot/sw.js              service worker (önbellek, çevrimdışı ekranı); manifest.webmanifest, icons/ (PWA)
wwwroot/robots.txt         arama motorları; sitemap.xml, icons/og-image.png (paylaşım görseli)
```

## Kelime eklemek
`Data/kelimeler.txt` dosyasına satır ekleyin: `Seviye;Artikel;Kelime;Türkçe;Tür`
```
B1;die;Wohnungssuche;ev arama;N
A2;;schenken;hediye etmek;V
```
İsteğe bağlı ek sütunlar: `;Konu;Çoğul;Örnek` (ör. `A1;der;Tisch;masa;N;Wohnen;Tische;Der Tisch ist neu.`).

### Kelime kaynağı kuralı (KEL-52)
**Asıl kaynak veritabanıdır**; `kelimeler.txt` sadece başlangıç paketidir. Uygulama her açılışta dosyayı okur ve:

- Veritabanında olmayan kelimeyi ekler (`Source = Seed`).
- Var olan kelimeyi **sadece** dosyadan gelmiş ve panelden hiç düzenlenmemişse (`Source = Seed`, `UpdatedAt` boş) dosyadaki artikel / Türkçe / seviye / tür ile günceller.
- Panelden düzenlenen (`UpdatedAt` dolu), panelden eklenen (`Admin`/`Import`) veya pasif yapılan kelimeye **dokunmaz**.
- Dosyadan silinen satır veritabanından silinmez.

Kelimeler Almanca + artikel ile ayırt edilir, büyük/küçük harf fark etmez: `der See` (göl) ve `die See` (deniz) iki ayrı kelimedir. Dosyada sadece bir kelimenin artikelini düzeltirsen kopya oluşmaz, kayıt güncellenir.

**Pasif kelime** (`IsActive = false`) yeni bölümlerde ve tekrarlarda çıkmaz, ama oyuncunun Sözlüğüm'ünde kalır. Silme kuralı (`WordStore.RemoveAsync`): oyunculardan biri öğrendiyse veya kelime `kelimeler.txt`'den geliyorsa pasif yapılır, hiç kullanılmamış panel kelimesi gerçekten silinir. Panel kelime düzenlerken `WordStore.MarkEdited` çağırmalı (aksi halde dosya bir sonraki açılışta değişikliği geri alır).

Kelimeler 2–15 harf, boşluksuz ve tiresiz olmalı (daha uzunları atlanır).

## Hesap ve giriş

- Adın **bir kez** sorulur. Sunucu cihaza gizli bir anahtar (token) verir, tarayıcı bunu hatırlar; sayfa yenilense de haritaya dönülse de tekrar isim sorulmaz.
- İsimler benzersizdir (büyük/küçük harf ve boşluk fark etmez). Başkasının adını yazmak o hesaba **girmez**: "Bu isim kullanılıyor" der.
- Kayıtta bir **kurtarma kodu** (`KELI-XXXX-XXXX-XXXX`) gösterilir. Başka cihazda veya tarayıcı verisi silinince giriş ekranındaki "🔑 Hesabım var" ile bu kodla girilir. Kod 👤 Hesabım sayfasında da görünür, istenirse yenisi üretilir (eskisi geçersiz olur).
- 👤 Hesabım: ad değiştirme, puan/altın/bölüm/yıldız, seviyeye göre öğrenilen kelimeler, katılma ve son oynama tarihi, sözlük, kurtarma kodu, çıkış (onaylı; sadece o cihazdan çıkar).
- Sunucuda anahtarların ve kurtarma kodlarının sadece SHA-256 özeti durur. Kayıt / kurtarma denemeleri IP başına dakikada 10 ile sınırlıdır.
- Eski sürümden gelen oyuncu (cihazda sadece oyuncu numarası kayıtlı) ilk açılışta bir kez otomatik anahtar ve kurtarma kodu alır. Aynı isimli eski kayıtlar ("Mehmet" / "mehmet") sonuna sayı eklenerek ayrılır.

## API
Oyuncuya ait uçlar `Authorization: Bearer <token>` ister, yoksa `401` döner.

| Metot | Yol | Açıklama |
|---|---|---|
| POST | /api/players | `{name}` yeni oyuncu → `{token, recoveryCode, player}`; isim alınmışsa `409` |
| POST | /api/players/recover | `{code}` kurtarma koduyla giriş → `{token, player}` |
| POST | /api/players/claim | `{playerId}` eski sürümden geçiş (hesabın hiç anahtarı yoksa, bir kez) |
| GET | /api/players/me | oyuncu, yıldızlar, açık bölüm |
| GET | /api/players/me/account | Hesabım özeti |
| PUT | /api/players/me/name | `{name}` ad değiştir |
| POST | /api/players/me/recovery | yeni kurtarma kodu |
| POST | /api/players/me/logout | bu cihazın anahtarını sil |
| GET | /api/players/me/words | öğrenilen kelimeler |
| POST | /api/players/me/spend | ipucu için altın harca |
| GET | /api/levels/{n} | bölüm üret (kilitli bölüm → `400`) |
| POST | /api/levels/{n}/complete | bölüm sonucu kaydet |
| GET | /api/leaderboard?period=all\|week&take=50 | skor tablosu (herkese açık): `{rank, name, score, level, cefr, learnedCount, stars}`; id, anahtar ve altın dönmez |
| GET | /api/leaderboard/me?period=all\|week | oyuncunun kendi sırası (puanı yoksa `rank: null`) |
| GET | /api/version | `{version, commit, buildDate}` |
| GET | /health | `{status, version}`: veritabanı açılıyor mu |

## Puan güvenliği (KEL-22)

Puan istemciden gelmez, sunucuda hesaplanır:

- `GET /api/levels/{n}` bölümü verirken bir **oturum** (`sessionId`) açar ve hangi kelimeleri verdiğini `LevelSessions` tablosuna yazar.
- `POST /api/levels/{n}/complete` sadece `sessionId`, kelimelerin bulunma anları (`solvedAtMs`), toplam süre ve ipucu sayısını alır. Kelime puanı oturumdaki kelimelerin harf puanlarından hesaplanır (`Services/ScoreCalculator.cs`), combo bulunma anlarından çıkarılır.
- Süre, sunucunun ölçtüğü süreden uzun ve harf başına 0,15 sn'den kısa olamaz. Hız bonusu en fazla 120, combo en fazla ×2.
- Altınla alınan ipuçlarını sunucu oturuma sayar (`/players/me/spend` + `sessionId`); yıldız bu sayıya göre verilir.
- Her oturum **bir kez** tamamlanır (ikinci deneme 409). Başka oyuncunun veya başka bölümün oturumu kullanılamaz. Oturumlar istatistik için 180 gün saklanır (KEL-56).
- Eski istemci (`sessionId` yok) "Oyun güncellendi, sayfayı yenile" mesajı alır.

## İstatistik (KEL-56)

Oyunun nasıl oynandığını görmek için (ileride yönetim panelinde gösterilecek) sunucu şu kayıtları tutar:

- **Oyun oturumu** (`LevelSessions`): bölüm, seviye karışımı (`A1:4,A2:2`), başlama/bitiş, süre, puan, yıldız, ipucu, karıştırma ve yanlış deneme sayısı, bulunan kelime sayısı, platform (`android` / `ios` / `desktop`), PWA olarak mı açıldı, uygulama sürümü. Bitmemiş ve 30 dakikadan eski oturum **yarım bırakıldı** sayılır.
- **Kelime sonucu** (`WordAttempts`): her kelime için ipucu alındı mı, kaç harf açıldı, kaç saniyede bulundu, öncesinde kaç yanlış deneme yapıldı. Hangi kelimelerde zorlanıldığı buradan çıkar.
- **Yanlış denemeler** (`WrongGuesses`): oyuncunun denediği yanlış harf dizileri (oturum başına en fazla 30, sadece harfler, en fazla 15 karakter).
- **Günlük özet** (`DailyStats`): aktif ve yeni oyuncu, oturum, biten ve yarım bırakılan oturum, ortalama süre, ipucu ve bulunan kelime sayısı. Arka plan servisi (`Services/StatsService.cs`) her saat bugünün ve dünün özetini yeniden hesaplar.

**Gizlilik:** IP adresi ve cihaz kimliği saklanmaz. Platform kaba bilgidir (oyun gönderir, yoksa User-Agent'tan çıkarılır).

**Saklama:** Ham kayıtlar (oturum, kelime sonucu, yanlış deneme) 180 gün tutulur, günde bir kez gece 03:00'ten sonra silinir. Günlük özetler silinmez. Ayarlar (`appsettings.json` veya ortam değişkeni):

| Ayar | Varsayılan | Açıklama |
|---|---|---|
| `Stats:RetentionDays` | 180 | Ham kayıtların saklanma süresi (en az 7) |
| `Stats:TimeZone` | Europe/Berlin | Günlük özetin gün sınırı |

## Skor tablosu

Haritadaki 🏆 **Skorlar** butonuyla (giriş ekranında ilk 3 + "Tümünü gör") açılır. Satırlarda sıra (🥇🥈🥉), ad, puan, bölüm ve oyuncunun şu anki dil seviyesi rozeti (bölüm 1–10 A1, 11–35 A2, 36–70 B1, 71+ B2) var.

- **Tüm zamanlar** toplam puana, **Bu hafta** pazartesi 00:00'dan (Almanya saati) beri kazanılan puana göre sıralar. Haftalık puan `ScoreEvents` tablosunda tutulur; tablo ilk açıldığında eski bölüm sonuçlarından doldurulur.
- Eşitlikte: puan ↓, bölüm ↓, kayıt tarihi ↑. Hiç puanı olmayan oyuncu listelenmez.
- Oyuncu ilk 50'de değilse kendi sırası altta sabit satırda, kendi satırı her zaman sarı görünür.
- Sonuç 30 sn önbellekte tutulur, bölüm bitince önbellek temizlenir.
- İsimler herkese görünür olduğu için kayıt ve isim değişikliğinde basit bir küfür filtresi var (`Auth.IsOffensive`).

## Sürüm

- Sürüm numarası `MAJOR.MINOR.PATCH` (Semantic Versioning). `KelimeOyunu.csproj` içinde **sadece** `<VersionBase>1.1</VersionBase>` yazar; son hane (PATCH) otomatik artar (KEL-48). Giriş ekranının altında, ⚙️ Ayarlar'da, `/api/version` ve `/health` cevabında görünür. Yerel derlemede `1.1.0-dev` görünür.
- **Otomatik artış:** `master`'a her push'ta GitHub Actions son `v1.1.*` etiketine bakar ve 1 ekler (yoksa `v1.1.0`). Yayın ve sağlık kontrolü başarılı olursa `v1.1.N` etiketi ve GitHub Release (otomatik sürüm notlarıyla) oluşturulur. Repoya commit atılmaz. Aynı commit için "Run workflow" tekrar çalıştırılırsa sürüm artmaz. Yayın başarısız olursa etiket oluşmaz ve numara boşa gitmez.
- **Yeni özellik grubu (MINOR):** `<VersionBase>` değerini `1.1` → `1.2` yap, `CHANGELOG.md`'ye `[1.2.0]` bölümü ekle ve push et; ilk yayın `v1.2.0` olur. Jira'da sürümü "Yayınla".
- Workflow etiket ve Release için `permissions: contents: write` kullanır. Etiket push'u workflow'u tekrar tetiklemez (`tags` tetikleyicisi yok).
- Yapılan her şey [CHANGELOG.md](CHANGELOG.md) dosyasına Jira anahtarıyla yazılır. Jira'da her bilet "Düzeltme sürümü" (Fix Version) alanıyla bir sürüme bağlıdır. Küçük düzeltmelerin listesi GitHub Release notlarında otomatik oluşur.

## Telefona yükleme (PWA)

Oyun bir PWA: telefonda siteyi açıp **Uygulama olarak yükle** (Android/Chrome) ya da Safari → Paylaş → **Ana Ekrana Ekle** (iPhone) ile kendi ikonuyla, tam ekran açılır. HTTPS gerekir.

- `sw.js` CSS/JS/ikonları önbelleğe alır, `/api` isteklerini **asla** önbelleğe almaz (puan ve ilerleme hep sunucudan).
- İnternet yoksa `offline.html` ("Bağlantı yok") açılır.
- Sürüm otomatik: sunucu açılırken `wwwroot` dosyalarından bir özet üretir ve `index.html` ile `sw.js` içindeki `{{v}}` yerine yazar. Yeni yayında oyunda "✨ Yeni sürüm var · Yenile" çıkar. Elle sürüm numarası artırmak gerekmez.
- **Yükleme önerisi:** yüklü olmayan mobil oyunculara ilk bölüm bitince (veya 2. ziyarette haritada) alttan bir "Ana ekranına ekle" kartı açılır. Bölüm oynanırken ve masaüstünde açılmaz; Android'de tarayıcının yükleme penceresini, iPhone Safari'de talimatı açar, iPhone'da başka tarayıcıdaysa "Safari'de aç" der. "Sonra" denince 7 gün sorulmaz, 3 kez "Sonra" denince bir daha kendiliğinden açılmaz (`ko-install-dismissed`). Hesabım sayfasında her zaman "📲 Uygulamayı yükle" butonu var.
- İkonları yeniden üretmek gerekirse: 192/512 PNG, maskable 512 (logo ortadaki %80'lik alanda), 180 `apple-touch-icon`.

## SEO

`index.html` başlık, açıklama, canonical, Open Graph/Twitter kartı (`icons/og-image.png`, 1200×630) ve JSON-LD (`WebApplication`) içerir. Giriş ekranındaki "Nasıl bir oyun?" metni JavaScript olmadan da okunur. `robots.txt` `/api/`'yi kapatır, `sitemap.xml` ana sayfayı listeler. Sunucu HTML/CSS/JS'i gzip/brotli ile sıkıştırır; `?v=` ile istenen CSS/JS 1 yıl önbellekte kalır.

Sunucuda bir kez yapılacaklar:

```nginx
# http ve www → https://wordtiles.mehmetkarahuyuk.de (tek adres)
server {
    listen 80;
    server_name wordtiles.mehmetkarahuyuk.de www.wordtiles.mehmetkarahuyuk.de;
    return 301 https://wordtiles.mehmetkarahuyuk.de$request_uri;
}
# www'nin https bloğunda da (sertifika www'yi kapsıyorsa):
#   return 301 https://wordtiles.mehmetkarahuyuk.de$request_uri;
```

Ardından [Google Search Console](https://search.google.com/search-console)'da alan adını DNS TXT kaydıyla doğrula ve `https://wordtiles.mehmetkarahuyuk.de/sitemap.xml` adresini gönder.

## Admin paneli (KEL-50)

`/admin` adresi sadece yöneticiye açıktır. Kullanıcı adı ve şifre **repoda değil, sunucuda** (servis ayarındaki ortam değişkenlerinde) durur. Uygulama şifreyi PBKDF2-SHA256 ile özetleyerek karşılaştırır.

**Sunucuda bir kez kurulum (root olarak):** servis ayarına (`sudo systemctl edit wordtiles.mehmetkarahuyuk`) iki satır ekle ve servisi yeniden başlat:
```ini
[Service]
Environment="AdminUser__Username=admin"
Environment="AdminUser__Password=<şifre>"
```
Şifre boşluk veya özel karakter içeriyorsa satırı tırnak içinde yaz; `%` karakteri systemd'de `%%` olarak yazılır.

Daha güvenli seçenek: şifrenin kendisi yerine özetini ver. `dotnet /var/www/wordtiles.mehmetkarahuyuk.de/KelimeOyunu.dll --hash-admin-password` ile özeti üret ve `AdminUser__Password` yerine `Environment="Admin__PasswordHash=pbkdf2-sha256.…"` yaz. (Servis ayarlarındaki ortam değişkenleri sunucudaki diğer kullanıcılar tarafından `systemctl show` ile okunabilir; özet okunsa da şifre çıkarılamaz.)

Ayar yoksa admin girişi kapalıdır (giriş 503 döner, log'a uyarı yazılır).

**Yerelde denemek için:** `AdminUser__Username` ve `AdminUser__Password` ortam değişkenleriyle çalıştır (ör. `launchSettings.json` içinde, repoya ekleme). Yerelde cookie anahtarları proje klasöründeki `keys/` klasörüne yazılır (`.gitignore`'da).

**Güvenlik:**
- Giriş ayrı bir cookie ile tutulur (`kel_admin`: HttpOnly, Secure, SameSite=Strict), 8 saat sonra düşer. Cookie anahtarları veritabanı klasöründe (`keys/`) durur, servis yeniden başlayınca giriş düşmez.
- Şifresiz `/admin` → giriş sayfasına yönlendirme, `/api/admin/*` → 401; oyuncu anahtarı (Bearer) ile → 403.
- Yanlış girişte sadece "Bilgiler hatalı." yazar. Bir IP'den 15 dakikada 5 yanlış denemeden sonra 15 dakika kilit (429).
- Yazma isteklerinde `X-Admin-Request: 1` başlığı zorunlu (CSRF koruması).
- `/admin` sayfaları arama motorlarına kapalı (`noindex`, `robots.txt`), önbelleğe alınmaz, service worker'dan geçmez. Sayfalar `AdminUi/` klasöründe, `wwwroot` dışında.
- İsteğe bağlı ek kat: Nginx'te `/admin` ve `/api/admin` için IP izin listesi.

## Yayınlama (otomatik deploy)

> ⏸️ **Henüz aktif değil.** Şimdilik yayın elle yapılıyor. `deploy.yml` hazır ama repoya eklenmedi (KEL-24, KEL-30). Aşağıdaki adımlar o iş yapılınca geçerli olacak.

`master` dalına her push'ta GitHub Actions (`.github/workflows/deploy.yml`) oyunu derler ve sunucuya yükler. Actions sekmesinden **Run workflow** ile elle de çalıştırılabilir. Sırasıyla şunları yapar:

1. `dotnet publish -c Release`
2. Sunucudaki veritabanının yedeğini alır (`/home/github/backups`, son 10 yedek kalır)
3. Dosyaları `rsync` ile `/var/www/wordtiles.mehmetkarahuyuk.de/` klasörüne yükler (`*.db` dosyalarına dokunmaz)
4. `wordtiles.mehmetkarahuyuk` servisini yeniden başlatır
5. `http://127.0.0.1:5030/health` adresinden "Healthy" cevabını bekler, gelmezse iş kırmızı olur

Veritabanı yayın klasörünün dışında, `/var/lib/wordtiles/kelimeoyunu.db` içinde durur (`ConnectionStrings__Game` ortam değişkeni ile).

**Gizli bilgiler:** Repo herkese açık olduğu için sunucu bilgileri sadece GitHub → Settings → Secrets and variables → Actions içindedir: `SSH_HOST`, `SSH_USER`, `SSH_KEY`. Özel SSH anahtarı asla repoya eklenmez. Workflow sadece `master`'a push ve elle çalıştırmada tetiklenir; pull request'ler deploy etmez.

**İlk kurulum (sunucuda bir kez):**

```bash
# 0) Servis adını doğrula (aşağıdaki komutlarda ve deploy.yml'de bu ad kullanılır)
systemctl list-units --type=service | grep wordtiles
dotnet --list-runtimes          # Microsoft.AspNetCore.App 10.x görünmeli
sudo apt install -y rsync sqlite3

# 1) Veritabanını yayın klasörünün dışına taşı
sudo mkdir -p /var/lib/wordtiles
sudo chown www-data:www-data /var/lib/wordtiles
sudo chmod 2770 /var/lib/wordtiles
sudo systemctl stop wordtiles.mehmetkarahuyuk
sudo mv /var/www/wordtiles.mehmetkarahuyuk.de/kelimeoyunu.db* /var/lib/wordtiles/ 2>/dev/null || true
sudo systemctl edit wordtiles.mehmetkarahuyuk
#   açılan dosyaya ekle:
#   [Service]
#   Environment="ConnectionStrings__Game=Data Source=/var/lib/wordtiles/kelimeoyunu.db"
#   UMask=0007
sudo systemctl daemon-reload && sudo systemctl start wordtiles.mehmetkarahuyuk
curl -s http://127.0.0.1:5030/health   # → Healthy

# 2) GitHub Actions kullanıcısı (sunucuda zaten var: github) → bu uygulama için izin
usermod -aG www-data github             # veritabanı yedeğini okuyabilsin
chmod 660 /var/lib/wordtiles/kelimeoyunu.db*
chown -R github:www-data /var/www/wordtiles.mehmetkarahuyuk.de
chmod -R u=rwX,g=rX,o= /var/www/wordtiles.mehmetkarahuyuk.de
echo 'github ALL=(root) NOPASSWD: /usr/bin/systemctl restart wordtiles.mehmetkarahuyuk' > /etc/sudoers.d/github-wordtiles
chmod 440 /etc/sudoers.d/github-wordtiles
visudo -c
```

Kendi bilgisayarında yeni bir anahtar üret ve açık anahtarı sunucuya koy:

```bash
ssh-keygen -t ed25519 -C "github-actions-wordtiles" -f wordtiles_deploy -N ""
# wordtiles_deploy.pub satırını sunucuda /home/github/.ssh/authorized_keys dosyasının SONUNA ekle (>>)
ssh -i wordtiles_deploy -p <port> github@<sunucu-adresi> "systemctl is-active wordtiles.mehmetkarahuyuk"   # → active
```

GitHub → KelimeOyunu reposu → **Settings → Secrets and variables → Actions → New repository secret** (diğer projelerle aynı adlar):

| Secret | Değer |
|---|---|
| `SSH_HOST` | sunucu adresi |
| `SSH_USER` | `github` |
| `SSH_KEY` | özel anahtar dosyasının tamamı (`-----BEGIN OPENSSH PRIVATE KEY-----` … `END` satırları dahil) |

SSH portu 22 kabul edilir; sunucunun parmak izi her çalışmada `ssh-keyscan` ile alınır.

**Servis adı değişirse:** `deploy.yml` içindeki `SERVICE` değeri ile sunucudaki sudoers satırı aynı olmalı.

**Geri alma:** Hatalı commit'i `git revert <commit>` ile geri alıp push et; workflow eski hâli yeniden yayınlar. Veritabanını geri yüklemek gerekirse:

```bash
sudo systemctl stop wordtiles.mehmetkarahuyuk
sudo cp /home/github/backups/kelimeoyunu-YYYYMMDD-HHMMSS.db /var/lib/wordtiles/kelimeoyunu.db
sudo rm -f /var/lib/wordtiles/kelimeoyunu.db-wal /var/lib/wordtiles/kelimeoyunu.db-shm
sudo chown www-data:www-data /var/lib/wordtiles/kelimeoyunu.db
sudo systemctl start wordtiles.mehmetkarahuyuk
```
