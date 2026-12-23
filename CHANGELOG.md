# Değişiklik günlüğü

Sürümler [Semantic Versioning](https://semver.org/lang/tr/) ile numaralanır: yeni özellik → MINOR, hata düzeltme → PATCH, uyumsuz büyük değişiklik → MAJOR.
`KelimeOyunu.csproj` içinde sadece MAJOR.MINOR (`<VersionBase>`) yazılır; PATCH her başarılı yayında otomatik artar ve GitHub Release notları otomatik oluşur (KEL-48). Bu dosyada MINOR/MAJOR sürümler özetlenir.
Her madde ilgili Jira biletine bağlıdır (KEL projesi).

## [Yayınlanmadı]

### Eklendi
- KEL-126 🗺️ 12 yeni dünya: harita 135 bölümden 300 bölüme çıktı. Eski bölümler, yıldızlar ve sandıklar aynı. Seviye karışımı kolaylaştı: 61–150 arası A1–A2, B1 151. bölümden, B2 301. bölümden sonra
- KEL-122 Bölümlerde önce günlük hayatta en çok kullanılan kelimeler çıkıyor (panelden kapatılabilir)
- KEL-128 Kelime paketi 2: 503 yeni kelime, çoğu kolay (A1/A2) ve zayıf konulardan (çevre, toplum, kültür, bayramlar, doğa, resmî daireler); 250 yaygın kelimenin seviyesi kolaylaştırıldı (toplam 4614: A1 899, A2 2061, B1 1020, B2 634)
- KEL-143 🔔 Arkadaş ve düello bildirimleri: davet, kabul, "Sıra sende", "Sonuç hazır", rövanş zamanı ve arkadaşlık isteği. Seri hatırlatmasından ayrı açılır, günde en fazla 3, 9–21 arası; Datenschutz metni güncellendi
- KEL-141 / KEL-142 ⚔️ Düello: arkadaşını davet et, kabul edince aynı 5 kelimeyi aynı karolarla oynayın. Kazananı önce ipucusuz kelime, sonra doğru artikel, en son süre belirler; zorlanılan kelimeler sonuç ekranından çalışılır, 3 gün sonra hafıza rövanşı açılır. Bağlantıyla da düelloya çağrılabilir
- KEL-137 21. bölümden sonra her bölümde en az bir A1 ve bir A2 kelimesi var (özel bölümler dahil); en az sayılar panelden değiştirilebilir
- KEL-139 👥 Arkadaşlar: arkadaş koduyla istek gönderme, kabul, reddetme, çıkarma ve engelleme; listede arkadaşın bölümü ve serisi; Datenschutz metni güncellendi
- KEL-140 Davet bağlantısı (`/davet/KOD`): açan kişi kayıtsız "Kabul et" der ve oynamaya başlar; yeni oyuncu 3. bölümü bitirince ikisine de 50 🪙
- Oyuna girmeden okunabilen sayfalar: Hakkımızda (`/hakkimizda`), İletişim (`/iletisim`) ve 12 konuda Almanca kelime listeleri (`/almanca-kelimeler`), artikel, çoğul, Türkçe ve örnek cümlelerle; giriş ekranından, Ayarlar'dan ve sitemap'ten bağlantı
- KEL-43 Ayarlar: "Kelime penceresi" anahtarı, bulunan kelimenin ortada çıkan penceresini kapatır (varsayılan açık)
- KEL-46 Skor tablosunda ve günün bulmacası sıralamasında her oyuncunun profil simgesi görünüyor (seçmeyende 👋)
- KEL-84 Dükkâna beş yeni profil simgesi: 🐶 Köpek, 🐱 Kedi, 🐰 Tavşan, 🐝 Arı, 🐺 Kurt
- KEL-123 Kelime paketi 1: günlük hayatta sık kullanılan ve DTZ'de geçen 484 yeni kelime (toplam 4111: A1 736, A2 1694, B1 1028, B2 653)
- KEL-105 ⏱️ Hız bölümü (her 9 bölümde bir): kısa kelimeler ve başlıkta geri sayım; süre bitince ceza yok, ödül sonradan da kazanılabilir
- KEL-81 Kelime ve artikel penceresi artık ekranın tam ortasında açılıyor, saat çubuğuna taşmıyor; ekrana dokununca kapanıyor ve dokunulan karo seçiliyor
- KEL-87 Rozetler: 13 rozet, Hesabım'da liste ve sıradaki rozetin ilerlemesi, kazanınca kutlama ve 25 🪙 (haftalık lig, yeterli oyuncu olunca)
- KEL-88 Sözlükten tekrar turu: zorlanılan ve zamanı gelen 10 kelime, üç soru tipi (Türkçesi, artikeli, dinleme), sonuç aralıklı tekrara işlenir, küçük altın ödülü; sözlükte arama ve konu filtresi
- KEL-83 Konu dünyaları: harita 12 konuya ayrıldı (Ailem ve evim, İş hayatı, Resmî daireler …), kelimelerin çoğu dünyanın konusundan geliyor; dünya bitince özet ve sandık; haritada ve Hesabım'da 🎓 DTZ B1 çubuğu. 1300 kelimeye konu eklendi. Bölüm numaraları ve yıldızlar aynı kaldı
- KEL-85 Üç kademeli günlük hedef (🥉🥈🥇), 3/7/14/30. gün seri kutlaması, 7 günlük seride hediye seri koruma, isteğe bağlı akşam hatırlatma bildirimi (Ayarlar'dan kapanır, Datenschutz'da anlatılır)
- KEL-84 Dükkân: karo takımları, arka planlar, profil simgeleri ve seri koruma (altınla, fiyatlar panelden); dünya başına yıldız sandığı; yeni yıldız kuralı (bitir, ipucu satın alma, en fazla 2 yanlış) ve bölüm sonunda açıklaması; panelde altın ortalaması ve satışlar
- KEL-86 Günün bulmacası: herkese aynı 5 kelime, tek deneme, günün sıralaması, WhatsApp'ta paylaşılabilen sonuç ve doğrudan bulmacayı açan `/gunluk` bağlantısı; panelde günlük sayılar
- KEL-82 Özel bölümler: 🎧 Dinle ve bul, 🎨 Artikel avı (doğru artikel puanı ikiye katlar), 👑 Sınav (son bölümlerde zorlanılan kelimeler ve sandık); haritada simge, sıklık ve ödül panelden, tür bazında istatistik
- Denetim kaydı tablosunda IP sütunu
- KEL-93 Claude için dar yetkili API (`/api/agent`): mesajları oyuncu bilgisi olmadan okur, öneri yazar, onaylı işin durumunu ilerletir; onay veremez. Panelde aç/kapat ayarı (varsayılan kapalı), her çağrı denetim kaydında
- KEL-92 Panelde 💡 İyileştirmeler: oyuncu mesajları (MSJ) ve onlardan çıkan öneriler (IY), Onayla / Ertele / Reddet düğmeleri, durum takibi, notlar ve geçmiş; onaylanan metin değişirse onay düşer
- KEL-75 Geri bildirim: haritada ve Ayarlar'da 💬 "Fikrini yaz", tek metin kutusu; her mesaj `MSJ-12` gibi bir kod alır, günde 5 mesaj, 12 ay sonra silinir; Datenschutz'a "Feedback" bölümü eklendi
- KEL-78 "Hemen oyna": isim sormadan tek dokunuşla başlama, 1. bölümde parmakla gösteren öğretici, isim 3. bölümden sonra; dolu isimde üç öneri; misafirler skor tablosunda görünmez
- KEL-79 Yeni kelimelerin Türkçesi baştan görünür (1–70. bölümler, panelden değişir); tekrar kelimesini ipucusuz bulana "Hatırladın! 💪" bonusu
- KEL-63 Impressum ve Datenschutz sayfaları (`/impressum`, `/datenschutz`): ad, adres ve e-posta panelden girilir (Ayarlar → Impressum), metin Almanca + kısa Türkçe özet; Cloudflare, oyuncu verileri, istatistikler ve (reklam açıksa) Google AdSense/çerez izni anlatılır. Giriş ekranı ve Ayarlar'da bağlantı, sitemap'te kayıt; zorunlu alanlar boşken sayfa `noindex` ve uyarılı.
- KEL-64 Çerez izni (DSGVO): Google'ın TCF 2.2 izin penceresiyle uyumlu; AB'de reklam izin kararından sonra istenir, Ayarlar'da "🍪 Çerez tercihleri" ile tercih değiştirilebilir
- KEL-65 Panelde reklam ayarları (Ayarlar → Reklam): ana anahtar (varsayılan kapalı), test modu (varsayılan açık), AdSense yayıncı kimliği, `/ads.txt` içeriği, sıklık, ödül ve banner ayarları; oyun `/api/config` ile okur
- KEL-66 Reklam katmanı (`js/ads.js`, Google Ad Placement API): kapalıyken Google'a istek gitmez, reklam sırasında ses ve süre durur, reklam engelleyicide oyun devam eder
- Sitenin adresi panel ayarından geliyor (Ayarlar → Site): canonical, paylaşım kartları, JSON-LD, `sitemap.xml` ve `robots.txt` alan adı değişince kod değişmeden güncellenir
- KEL-17 Artikel bonus turu: her 5 bölümde bir, bulunan isimlerle der/die/das testi; doğru cevaba altın ve puan, yanlış bilinen kelime tekrar gelir; cevaplar sunucuda kontrol edilir
- KEL-18 Günlük seri (🔥 art arda oynanan gün) ve günlük hedef (3 bölüm ya da 15 kelime, ödül 30 🪙 + seri bonusu); haritada kart, bölüm sonunda ve Hesabım'da gösterilir; ayarlar panelden değişir
- KEL-51…60 Admin paneli: gösterge paneli ve grafikler, kelime yönetimi (ara, ekle, düzenle, pasife al, toplu işlem, geçmiş), CSV/Excel/kelimeler.txt içe aktarma (önizleme, geri alma) ve dışa aktarma, veritabanı yedeği (içe aktarmadan önce, gece ve elle), oyun ve kelime istatistikleri, oyuncu yönetimi (askıya alma, skor tablosundan gizleme, puan düzeltme, kurtarma kodu, DSGVO silme), denetim kaydı, panelden değiştirilen oyun ayarları (ipucu fiyatları, kelime sayısı, seviye karışımı, duyuru)
- KEL-61 Otomatik testler (xUnit, `tests/KelimeOyunu.Tests`), yayından önce testler çalışır; README'de admin paneli belgeleri ve güvenlik kontrol listesi
- KEL-50 Admin paneli girişi (`/admin`): sunucudaki şifre özeti ile giriş, ayrı cookie oturumu (8 saat), 15 dakikada 5 yanlış denemede kilit, CSRF başlığı, arama motorlarına kapalı
- KEL-56 İstatistik kayıtları: oyun oturumu (süre, puan, ipucu, karıştırma, yanlış deneme, platform, PWA, sürüm), kelime bazında sonuç, yanlış denemeler ve günlük özet; ham kayıtlar 180 gün saklanır, IP / cihaz kimliği tutulmaz
- KEL-45 Kelime listesi 1622'den 3627'ye çıktı (A1 709, A2 1382, B1 884, B2 652); yeni kelimelerde DTZ konusu ve isimlerde çoğul hali var

### Düzeltildi
- KEL-123 Kelimesi kelimesine çevrilmiş ya da yanlış 38 Türkçe anlam düzeltildi (ör. Gemeindehaus "cemaat evi" → "cemaat salonu, toplum merkezi"); Gemeindehaus A2'den B2'ye alındı
- KEL-44 Harf karoları yine en büyük boyutta (büyük iPhone'da 5 kelimelik bölümde 43–48 px yerine 75 px): üstteki kutular küçüldü, Türkçe anlam kutuların yanına geçti, ızgara karoyu en büyük yapan sütun sayısını seçiyor
- KEL-81 Kelime penceresi karoların üstünü kapatmıyor, dokununca kapanıyor; hızlı oynayanı bekletmiyor, son kelime sonuç kartında görünüyor
- KEL-89 Harf düğmesi yeni bölümde sarı kalmıyor, son sıradaki karolar yarım karo kaymıyor, büyük puanlar üst çubukta kısaltılıyor (11,4 B)
- KEL-103 Bölüm açılışı hızlandı: aktif kelimeler bellekte tutuluyor, kelime değişince liste hemen yenileniyor
- KEL-104 Seviye karışımı artık ayardaki yüzdelere uyuyor; 71–85. bölümlerde B2 kelimesi hiç gelmiyordu
- KEL-90 Kayıt sınırı artık gerçek ziyaretçi adresiyle sayılıyor (önceden aynı Cloudflare sunucusundan gelen herkes tek kişi sayılabiliyordu) ve dakikada 10 yerine 60; admin giriş kilidi de gerçek adresi kullanıyor
- KEL-77 İnternet kesilince biten bölümün puanı ve yıldızı kaybolmuyor: sonuç cihazda saklanır, "Tekrar dene" ya da bağlantı gelince gönderilir, iki kez sayılmaz
- KEL-80 Harf sınırı yüzünden eksik kelimeyle gelen bölümler: artık denemelerin en az %95'inde ayardaki kelime sayısı geliyor; 4–6. bölümler 3 yerine 4 kelime. Kısa telefon ekranlarında 6 kelimelik bölümler kaydırmadan sığıyor; üst çubuktaki yazılar çakışmıyor

### Değişti
- KEL-83 61. bölümden sonra bölümde 6 yerine 5 kelime var, uzun DTZ kelimelerine (ör. Bewerbung) yer açıldı; yıldız sandığı 300 yerine 200 🪙, çünkü sandık sayısı 6'dan 12'ye çıktı
- KEL-74 Skor tablosu sadece giriş yapmış oyunculara açık: giriş ekranından kutu kalktı (yerine davet yazısı), `/api/leaderboard` oturumsuz istekte 401 döner ve önbelleğe alınmaz. Diğer oyuncuların adı ve puanı artık girişten önce görünmez.
- Site adı Wordfinde oldu: başlık, açıklama, Open Graph/Twitter, JSON-LD (WebSite + WebApplication), hreflang, manifest adı, logo (WORD + FINDE), paylaşım görseli ve admin paneli başlıkları. Giriş ekranına DTZ B1 ve başlangıç metinleri eklendi.
- A1 ve A2 bölümleri 2 katına çıktı: 1–20 A1, 21–40 A1–A2, 41–70 A2–B1, 71–85 B1, 86–105 B1–B2, 106–135 B2 (toplam 135 bölüm, sonra Sonsuz); kelime uzunluğu ve harf sayısı bu aşamalarda 2 kat yavaş artıyor; skor tablosundaki seviye rozeti yeni sınırlara göre. Mevcut oyuncuların bölüm numarası değişmez, 36–70. bölümler artık daha kolay kelimelerle gelir
- Admin paneli: ağ hatasında ("Failed to fetch") okuma istekleri bir kez daha deneniyor, hata mesajı açıklayıcı
- Asıl adres wordfinde.de: README'de geçiş adımları (DNS, Nginx yönlendirmeleri, Search Console, AdSense), ayar örneği güncellendi; systemd servisi `wordfinde` oldu (deploy.yml `SERVICE`, sudoers ve README güncellendi); uygulama klasörü `/var/www/wordfinde.de`
- KEL-19 Telefon iyileştirmeleri: bölüm başı ipucu bulunan kelimenin üstünü kapatmıyor; yatay ekranda Ayarlar penceresi kesilmiyor (içi kayıyor); dar ekranda (320 px) uzun kelimenin kutuları sığacak kadar küçülüyor, sayfa taşmıyor; kısa ekranlarda karolara daha çok yer; karıştır düğmesinin dokunma alanı büyüdü
- KEL-22 Puan sunucuda hesaplanıyor: bölüm oturumu, harf puanlarından kelime puanı, süre ve ipucu sunucu tarafından sınırlanıyor, her bölüm bir kez kaydediliyor
- KEL-52 Kelimelerin asıl kaynağı veritabanı: panelden düzenlenen kelimeyi `kelimeler.txt` artık ezmiyor; pasif kelime (oyunda çıkmaz, sözlükte kalır); Almanca + artikel benzersizliği (`der See` / `die See`); kelimeye kaynak, konu, çoğul, örnek, tarih alanları

## [1.1.0] - 2026-12-19

### Eklendi
- KEL-23 Harfleri parmakla sürükleyerek birleştirme
- KEL-13 Kelime listesi DTZ konularıyla 1622 kelimeye genişledi
- KEL-16 Aralıklı tekrar: zorlanılan kelimeler daha sık geliyor, sözlükte "Zorlandıklarım" filtresi
- KEL-38 Ses efektleri (Web Audio): harf, doğru/yanlış, bölüm sonu, altın
- KEL-33 PWA: telefona uygulama olarak yükleme, çevrimdışı ekranı, yeni sürüm bildirimi
- KEL-47 Yüklü olmayan mobil oyunculara bölüm sonunda / 2. ziyarette "Uygulamayı yükle" önerisi
- KEL-35 SEO: başlık, açıklama, paylaşım kartı, robots.txt, sitemap.xml
- KEL-24 GitHub Actions ile otomatik yayın, yayın öncesi veritabanı yedeği, `/health`
- KEL-40 Güvenli giriş: gizli cihaz anahtarı, benzersiz isim, kurtarma kodu, 👤 Hesabım sayfası
- KEL-43 ⚙️ Ayarlar: sesli okuma, efektler, okuma hızı, ses testi
- KEL-48 Otomatik sürüm: her yayında son hane artar, etiket ve GitHub Release otomatik
- KEL-46 🏆 Skor tablosu: tüm zamanlar / bu hafta, dil seviyesi rozeti, kendi sıram
- KEL-39 Sürüm numarası, `/api/version`, bu değişiklik günlüğü

### Değişti
- KEL-36, KEL-37, KEL-44 Karolar ekrana sığan en büyük boyutta, ızgarada boşluk kalmıyor, yatay telefonda iki sütun
- KEL-42 Dizilim ve sürükleme sadece yatay/dikey (çapraz yok)
- KEL-43 Alt çubukta sadece Anlam ve Harf ipuçları; Karıştır ızgara köşesinde

### Düzeltildi
- KEL-14 Kelime kontrolü: Türkçe karşılıklar, boşluklu ve uzun kelimeler
- KEL-34 iOS'ta Almanca sesli okuma
- KEL-40 Başkasının adıyla girilebilme açığı
- KEL-41 Sözlükte yıldızların ekrandan taşması

## [1.0.0] - 2026-12-19

İlk sürüm (KEL-1).

### Eklendi
- KEL-5 .NET 10 Minimal API + SQLite (EF Core) proje iskeleti
- KEL-6 ~620 kelimelik A1–B2 listesi (artikel ve Türkçe karşılığıyla)
- KEL-7 Seviyeye göre zorluk karışımıyla bölüm üretici
- KEL-8 Harf karoları, klavye desteği, canlı renkler
- KEL-9 Kelime bulununca artikel + Almanca + Türkçe penceresi
- KEL-10 Puan sistemi: karo puanı, kombo, bölüm/hız/yıldız bonusu, altın
- KEL-11 İpuçları: anlam, harf ve otomatik ücretsiz ipucu
- KEL-12 Oyuncu girişi, öğrenilen kelimeler sözlüğü, liderlik tablosu

[1.1.0]: https://github.com/mhmtcode/KelimeOyunu/releases/tag/v1.1.0
[1.0.0]: https://github.com/mhmtcode/KelimeOyunu/releases/tag/v1.0.0
