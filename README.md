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
- Her kelimenin harfleri ızgarada birbirine komşu (yatay, dikey veya çapraz) bir yol olarak yerleştirilir, yani her kelime tek hamlede sürüklenebilir. Sürüklerken sadece komşu harfe geçilebilir.
- İstersen harflere tek tek dokunarak da seçebilirsin; bilgisayarda klavyeyle de yazabilirsin (⌫ siler).
- Karolar, bölümdeki kelimelerin harflerinin **tamamıdır**. Bir kelimeyi farklı karolarla yazarsan kalan harfler otomatik yeniden yerleştirilir; 🔀 Karıştır da yeni bir yerleşim üretir. Yani oyuncu harf yüzünden asla tıkanmaz.
- Kelimeyi bulunca 2,6 sn'lik bir pencere açılır: **artikel + Almanca** (der mavi, die kırmızı, das yeşil) ve altında **Türkçesi**. Ses açıksa kelime Almanca okunur.
- Yanlış harf dizisi yazınca hemen uyarır ve temizler.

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
Program.cs                 API uç noktaları + başlangıç (DB oluşturma, kelime yükleme)
Models/Entities.cs         Word, Player, LevelResult, LearnedWord
Data/GameDbContext.cs      EF Core SQLite context
Data/WordSeeder.cs         kelimeler.txt → veritabanı
Data/kelimeler.txt         ~620 kelime (A1–B2, DTZ / günlük hayat)
Services/LevelGenerator.cs Bölüm üretimi, zorluk karışımı, karo puanları
wwwroot/                   index.html, css/game.css, js/game.js (oyun arayüzü)
```

## Kelime eklemek
`Data/kelimeler.txt` dosyasına satır ekleyin: `Seviye;Artikel;Kelime;Türkçe;Tür`
```
B1;die;Wohnungssuche;ev arama;N
A2;;schenken;hediye etmek;V
```
Uygulamayı yeniden başlatınca yeni kelimeler veritabanına eklenir (var olanlar tekrar eklenmez).

## API
| Metot | Yol | Açıklama |
|---|---|---|
| POST | /api/players | `{name}` ile giriş / kayıt |
| GET | /api/players/{id} | oyuncu, yıldızlar, açık bölüm |
| GET | /api/players/{id}/words | öğrenilen kelimeler |
| GET | /api/levels/{n}?playerId= | bölüm üret |
| POST | /api/players/{id}/spend | ipucu için altın harca |
| POST | /api/levels/{n}/complete | bölüm sonucu kaydet |
| GET | /api/leaderboard | ilk 10 |
