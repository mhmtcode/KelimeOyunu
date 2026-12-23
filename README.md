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
- **KURAL: Açılan her pencere ekranın tam ortasındadır**, telefonun saat çubuğuna taşmaz. Bulunan kelime ve artikel penceresi de öyle; ekrana dokununca kelime penceresi kapanır ve dokunulan karo seçilir.
- **KURAL: Harf karoları her zaman ekranın izin verdiği en büyük boyuttadır.** Üstteki boş kutular, yazılar ve düğmeler küçülür, karolar küçülmez. Ekrana yeni bir şey eklenince karo boyutu telefonda yeniden ölçülmeli. 3–7 sütunlu ızgaralardan karoyu en büyük yapan seçilir (`layoutTiles`, `tileSize`; 40–110 px). Türkçe anlam kutuların yanında durur, sığmazsa altına iner (`fitSlots`). Ekran dönünce veya iOS adres çubuğu açılıp kapanınca yeniden hesaplanır. Yatay telefonda kelimeler solda, karolar sağda durur.
- İstersen harflere tek tek dokunarak da seçebilirsin; bilgisayarda klavyeyle de yazabilirsin (⌫ siler).
- Karolar, bölümdeki kelimelerin harflerinin **tamamıdır**. Bir kelimeyi farklı karolarla yazarsan kalan harfler otomatik yeniden yerleştirilir; ızgaranın sağ üst köşesindeki 🔀 da yeni bir yerleşim üretir. Yani oyuncu harf yüzünden asla tıkanmaz.
- Kelimeyi bulunca 2,6 sn'lik bir pencere açılır: **artikel + Almanca** (der mavi, die kırmızı, das yeşil) ve altında **Türkçesi**. Ses açıksa kelime Almanca okunur.
- Yanlış harf dizisi yazınca hemen uyarır ve temizler.

## Ses
- 🔊 **Okuma**: bulunan kelime Almanca okunur (Web Speech API, cihazdaki de-DE sesi seçilir).
- 🎵 **Efekt**: harf seçiminde "pop" sesi (sürüklerken her harfte ton yükselir), geri almada alçak ses, doğru/yanlış/bölüm sonu ve altın sesleri. Web Audio ile üretilir, dosya indirmez. İkisi de oyun ekranındaki ⚙️ **Ayarlar** penceresinden ayrı ayrı açılıp kapanır; okuma hızı (Yavaş/Normal) ve "Sesi test et" de oradadır (`localStorage`). **💬 Kelime penceresi** anahtarı bulunan kelimenin ortada çıkan penceresini kapatır (varsayılan açık; artikel avındaki der/die/das sorusu ve yanlış cevabın doğrusu yine görünür). Ayarlar açıkken süre durur. Alt çubukta sadece 🇹🇷 Anlam ve 💡 Harf ipuçları kalır.
- iPhone/iPad: Safari sesi ilk dokunuşta açılmadan çalmaz; `js/sfx.js` ilk dokunuşta ses motorlarını açar. Ses yine gelmezse telefonun sessiz modu açık olabilir, oyun bunu bir kez hatırlatır.

## Puan sistemi
- Her karonun puanı vardır (sık harf az, Ä/Ö/Ü/ß çok puan). Kelime puanı = karo puanları × 10.
- 12 sn içinde art arda bulunan kelimeler **kombo** çarpanı alır (x1.25 … x2). Kelime penceresinin açık kaldığı 2,6 sn süreye eklenir (toplam 14,6 sn).
- Bölüm sonu: bölüm bonusu (50 + 10×bölüm), hız bonusu, yıldız bonusu.
- Yıldızlar (KEL-84): ⭐ bölümü bitirince, ⭐ ipucu satın almadan bitirince, ⭐ en fazla 2 yanlış denemeyle bitirince. Süre yıldızı etkilemez, ücretsiz otomatik ipucu sayılmaz. Eskiden kazanılan yıldızlar silinmez.
- Altın (🪙) bölüm bitirerek kazanılır, ipuçlarına harcanır.

## İpuçları (tıkanmamak için)
- 🇹🇷 **Anlam** (🪙10): bir kelimenin Türkçesini gösterir.
- 💡 **Harf** (🪙25): bir kelimenin sıradaki harfini açar ve ilgili karoyu parlatır.
- 15 sn ilerleme yoksa ipucu butonu yanıp söner; **25 sn** ilerleme yoksa **ücretsiz** otomatik ipucu gelir, sonra her 20 sn'de bir tekrarlanır.
- İlk 3 bölümde Türkçe anlamlar baştan açıktır (ısınma). Sonra **yeni** kelimelerin Türkçesi baştan görünür, tekrar kelimelerininki gizlidir (KEL-79; ayar: `hint.showNewMeaning`, varsayılan 1–70. bölümler).
- Tekrar kelimesini ipucusuz bulan oyuncu kelime başına +20 "Hatırladın! 💪" bonusu alır (`score.recallBonus`); sunucu hesaplar.

## Aralıklı tekrar (zorlandığın kelimeler daha sık gelir)
- Her kelime için Leitner kutusu tutulur (`LearnedWord.Box`, 0–5).
- Kelimeyi **ipucuyla** (anlam/harf, otomatik ipucu dahil) ya da **45 sn'den uzun sürede** bulursan "zorlandın" sayılır: kutu 0'a düşer ve hemen sonraki bölümde tekrar gelir.
- Kolay bulursan bir üst kutuya çıkar; tekrar aralıkları: 0 → hemen, 1 → 10 dk, 2 → 12 saat, 3 → 2 gün, 4 → 6 gün, 5 → 15 gün.
- Her bölümde zamanı gelmiş 1 tekrar kelimesi (3+ zor kelime varsa 2) seçilir; seviye karışımından bağımsızdır, yani B1 bölümünde zorlandığın bir A1 kelimesi de gelebilir.
- Kelime penceresinde "zorlandığın kelime 💪", bölüm sonunda "🔁 tekrar gelecek" yazar. Sözlükte **🔁 Zorlandıklarım** filtresi var.
- Mantık: `Services/SpacedRepetition.cs`. Eski bir `kelimeoyunu.db` varsa yeni sütunlar açılışta `Data/DbUpgrader.cs` ile eklenir, ilerleme kaybolmaz.

## Özel bölümler (KEL-82)
4. bölümden sonra bazı bölümler farklı oynanır. Haritada simgesi görünür, türü sunucu belirler (`Services/LevelKinds.cs`). Çakışırsa sıra: sınav, artikel avı, dinle, hız.

| Tür | Varsayılan | Kural |
|---|---|---|
| 🎧 Dinle ve bul | her 4 bölümde bir | Anlam yazmaz, 🔊 ile kelimeyi duyarsın. Ses açamıyorsan **Okuyarak oyna** anlamları ücretsiz açar (hatırlama bonusu verilmez). |
| 🎨 Artikel avı | her 7 bölümde bir | Sadece isimler. Kelimeyi bulunca der / die / das seçersin: doğruysa kelimenin puanı iki kat, yanlışsa kelime tekrar listesine girer. |
| ⏱️ Hız bölümü (KEL-105) | her 9 bölümde bir | En fazla 5 harfli kelimeler, anlamları yazar. Kelime başına 15 sn geri sayım başlıkta görünür. Süre bitince ceza yok, sadece ödül kaçar; bölüm yeniden oynanıp bir kez kazanılabilir. |
| 👑 Sınav | her 10 bölümde bir | Son 10 bölümdeki kelimelerden en çok zorlandıkların gelir, bitince sandık açılır. |

İlk bitirişte dinle ve artikel avı, ilk zamanında bitirişte hız bölümü 10, sınav 60 🪙 verir. Sıklıklar ve ödüller panelden değişir (Oyun ayarları → Özel bölümler, 0 = kapalı). Tür bazında oynanma ve yarım bırakma: panel → İstatistik → **Bölüm türleri**.

## Artikel bonus turu (KEL-17)
- Her **5 bölümde bir** (5, 10, 15 …) bölüm sonunda **🎁 Bonus tur** düğmesi çıkar: o ana kadar bulduğun isimlerden 5 tanesi için **der / die / das** seçersin.
- Önce o bölümde bulduğun isimler, sonra zorlandığın ve az tekrar ettiğin isimler sorulur. En az 3 isim bilmen gerekir.
- Her doğru cevap **5 🪙 + 10 ⭐**, hepsi doğruysa **+10 🪙** bonus. Cevaptan sonra doğru artikel renkli yazılır ve sesli okunur.
- Yanlış bildiğin kelime aralıklı tekrarda 0. kutuya düşer, yani sonraki bölümlerde tekrar gelir.
- Doğru artikeller tarayıcıya gönderilmez; her cevap sunucuda kontrol edilir, kelime başına bir cevap, bölüm başına bir tur.
- Bilgisayarda **1 / 2 / 3** (ya da **D / I / A**) tuşlarıyla cevaplanır.

## Günlük seri ve günlük hedef (KEL-18)
- **🔥 Seri:** art arda bölüm bitirdiğin gün sayısı. Bir gün atlarsan seri 1'den başlar. Gün Almanya saatine göre değişir (`Stats:TimeZone`).
- **🎯 Günlük hedefler (KEL-85):** 🥉 3 bölüm ya da 15 kelime (30 🪙 + seri günü × 5 🪙, en fazla 7 gün), 🥈 8 bölüm (50 🪙), 🥇 5 tekrar kelimesi (80 🪙). Her ödül günde bir kez, kendiliğinden verilir. Altın kademede, zorlanılan ya da tekrar zamanı gelen kelimeler sayılır; ipucusuz bulunmaları gerekir.
- **Kutlama:** 3, 7, 14 ve 30. günde özel ekran. Her 7 günlük seride bir ❄️ seri koruma hediye (en fazla 2 taşınır).
- **🔔 Seri hatırlatması:** Oyuncu kutlama ekranında ya da Ayarlar'da kendisi açar. O gün oynamadıysa ve serisi varsa akşam (19:00, panelden değişir) günde en fazla bir bildirim gelir; serisi kopana yazılmaz. iPhone'da sadece ana ekrana eklenmiş uygulamada çalışır (iOS 16.4+).
  - Sunucuda ayar gerekmez: gönderici anahtarı ilk kullanımda üretilir ve veritabanında durur (`push.vapidKey`). Bu kayıt silinirse oyuncuların hatırlatmayı yeniden açması gerekir.
  - Sunucunun Google, Apple, Mozilla ve Microsoft bildirim adreslerine 443'ten çıkabilmesi gerekir. Kod: `Services/WebPush.cs`, `Services/Reminders.cs`.
- Haritada seri ve hedef kartı, bölüm sonunda "🔥 Seri: 4 gün!" ve "🎯 Günlük hedef tamam!" yazar. Hesabım sayfasında seri, en uzun seri ve oynanan bonus tur sayısı görünür.
- Sayılar admin panelindeki **Ayarlar**'dan değiştirilebilir (aşağıdaki tabloya bak).

## Dükkân ve yıldız sandıkları (KEL-84)

- Haritadaki **🛍️ Dükkân**: 3 karo takımı, 3 arka plan, 10 profil simgesi ve seri koruma. Hepsi oyunda kazanılan altınla alınır, gerçek para yoktur. Fiyatlar panelden değişir (Oyun ayarları → Dükkân).
- **❄️ Seri koruma:** Oynanmayan her gün için bir tane kendiliğinden kullanılır, seri bozulmaz. En fazla 2 tane saklanır; yetmeyecekse boşa harcanmaz.
- **🎁 Yıldız sandığı:** Bir dünyadaki yıldızların %80'i toplanınca haritada ya da dünya bitince çıkan pencerede açılır ve 200 🪙 verir (`chest.starPercent`, `chest.coins`). Her dünya için bir kez.
- Satın almayı ve sandığı sunucu denetler (`Services/Shop.cs`). Görünümler `wwwroot/css/game.css` içinde `data-tiles` ve `data-bg` ile çizilir; yeni ürün için ikisine birer satır yeter.

## Tekrar turu (KEL-88)
- Sözlükteki **🔁 Tekrar et**: 10 kelimelik kısa tur. Önce tekrar zamanı gelenler (zorlanılanlar en önde), sonra en az öğrenilenler.
- Üç soru tipi dönüşümlü gelir: Türkçesini seç, artikelini seç, dinle ve bul. Sesli okuma kapalıysa dinleme sorusu gelmez.
- Doğru cevap zamanı gelmiş kelimeyi bir üst kutuya çıkarır, yanlış cevap 0. kutuya düşürür. Zamanı gelmemiş kelimeyi bilmek kutuyu değiştirmez.
- Doğru başına 2 🪙, 24 saatte en fazla 3 turda (panel → Oyun ayarları → Tekrar turu). Bilinen tekrar kelimeleri günün 🥇 hedefine sayılır, seriyi etkilemez.
- Cevaplar sunucuda kontrol edilir (`Services/ReviewRounds.cs`, `ReviewRounds` tablosu). Dinleme sorusunda kelime, telefon seslendirebilsin diye istemciye gönderilir.
- Sözlükte arama (umlaut ve Türkçe harf farkı önemsiz) ve konu filtresi vardır.

## Rozetler (KEL-87)
- 13 rozet: kelime sayısı (50, 250, 1000), en uzun seri (7, 30 gün), 5 kusursuz artikel turu, bitirilen konu dünyası (1, 6), zorlanıp sonra öğrenilen 20 kelime, 7 günün bulmacası, 30 bölümde 3 yıldız, zorlanmadan bulunan A1–B1 kelimesi (500, 1500).
- İlerleme var olan kayıtlardan hesaplanır (`Services/Badges.cs`), kazanılan rozet `PlayerItems` tablosunda `badge-…` olarak durur ve geri alınmaz. Rozet başına 25 🪙 (`badge.coins`), bir kez.
- Harita ve Hesabım açılınca kontrol edilir; yeni rozet varsa kutlama penceresi çıkar, oyun sırasında araya girmez. Hesabım'da sıradaki rozetin ilerlemesi yazar.
- Haftalık lig henüz yok: haftada en az 100 etkin oyuncu olunca yapılacak.

## Günün bulmacası (KEL-86)
- Her gün herkese aynı **5 isim** (2 A1, 2 A2, 1 B1), Türkçe anlamlarıyla. Almanya saatiyle gece yarısı değişir; bir kelime 60 gün boyunca tekrar gelmez. Kelimeler günün ilk isteğinde seçilip `DailyPuzzles` tablosuna yazılır.
- **Tek deneme:** süre başlayınca durmaz. Yarıda çıkan aynı bulmacaya geçen süreyle döner. Bağlantı koparsa sonuç cihazda saklanır ve sonra gönderilir.
- Sonuç: ipucusuz bulunan kelime sayısı ve süre. Günün sıralaması da bu sırayla; misafirler sıralamada görünmez.
- Ödül: 25 🪙 ve ipucusuz kelime başına 50 puan (panel → Oyun ayarları → Günün bulmacası). Seri ve günlük hedef için bir bölüm sayılır.
- **Paylaş:** `Wordfinde #42 · 5/5 · 1:38` ve artikel renkleri (🟦 der, 🟥 die, 🟩 das). Telefonun paylaşım menüsü açılır, yoksa metin kopyalanır. Bağlantı `/gunluk`: oturumu olmayan kişi tek dokunuşla misafir olarak aynı bulmacayı oynar.
- Panelde İstatistik → **Günün bulmacası**: başlayan, bitiren, paylaşan, ortalama süre.

## Arkadaşlar ve davet (KEL-139, KEL-140)

- **Davet bağlantısı** `/davet/{InviteCode}`: gönderen onaylamış sayılır, açan kişi kabul edince arkadaş olunur. Sayfayı açmak hiçbir şey kaydetmez; önizlemede isim yazmaz, arama motoruna kapalıdır.
- **Arkadaş kodu** (`ABCD-2345`): elle yazılır, karşı taraf onaylar. İki kod ayrıdır, birlikte yenilenir ve eskileri hemen geçersiz olur.
- Arkadaş sadece ad, profil simgesi, bölüm ve seriyi görür. Oyuncular isimle aranamaz. Engellenen kişiye engellendiği söylenmez.
- Sınırlar: en fazla 100 arkadaş, günde 20 kod denemesi. İki oyuncu arasında tek kayıt vardır (`Friendships`).
- Ödül: davetle gelen **yeni** oyuncu 3. bölümü bitirince ikisi de `invite.coins` (50 🪙) alır; davet eden en fazla 10 kez.

## Düello (KEL-141, KEL-142)

- Önce davet gider (48 saat geçerli). Arkadaş **kabul edince** kelimeler seçilir ve düello başlar; ikisi de 48 saat içinde kendi vaktinde oynar. Reddedilen davet silinir.
- İki oyuncu aynı 5 kelimeyi aynı karo dizilişiyle (`Duel.Seed`) oynar; sonuç ikisi de bitirince açılır. Süre dolarsa düello kapanır, kimse kaybetmez.
- **Kelimeler** (`Duels.PickWords`): en fazla 3 kelime ikisinin de gördüğü ve en az birinin zorlandığı ya da tekrar zamanı gelen kelimelerden, kalanlar ikisi için de yeni. Seviye geride olan oyuncuya göre; KEL-137 kuralı geçerlidir. En fazla 26 harf.
- **Kazanan:** ipucusuz kelime → doğru artikel → süre. Kelime penceresi açıkken süre durur.
- **Hafıza rövanşı** (yine davetle): 3 gün sonra (14. güne kadar) aynı kelimelerle, düello başına bir kez.
- Ödül: bitirene 15 🪙, kazanana +10 🪙, günde 5 düelloya kadar (panel → Düello). Skor tablosuna puan yazmaz; seri ve günlük hedef için bir bölüm sayılır.
- **Bağlantıyla düello** `/davet/{InviteCode}/{Token}`: bağlantıyı ilk açıp kabul eden kişi rakip olur ve düello başlar.
- Arkadaşlık bitince aralarındaki düellolar silinir; hepsi 180 gün sonra silinir.
- Süre ve sonuç kontrolü günün bulmacasıyla ortaktır: `Services/WordRound.cs`.
- **🔔 Bildirimler (KEL-143):** davet, kabul, "Sıra sende", "Sonuç hazır" (kimin kazandığı yazmaz), rövanş zamanı ve arkadaşlık isteği. Oyuncu Ayarlar'da ya da ilk düellosunda sorulunca açar; seri hatırlatmasından bağımsızdır. Almanya saatiyle 9–21 arası, günde en fazla 3; gece ve sınır yüzünden bekleyenler tek bildirimde birleşir. Oyunda zaten görülen olay için yazılmaz. Kod: `Services/DuelNotices.cs` (30 saniyede bir bakar).

## Konu dünyaları (KEL-83)

Harita 24 konu dünyasına bölünür (10–15 bölüm, toplam 300). Bölüm numaraları ve yıldızlar değişmez, sadece gruplama ve kelime seçimi değişir.

| Bölüm | Dünya | Bölüm | Dünya |
|---|---|---|---|
| 1–10 | 🏡 Ailem ve evim | 61–70 | Ev ve komşular |
| 11–20 | 🛒 Yemek ve alışveriş | 71–85 | İş hayatı |
| 21–30 | ⛅ Zaman ve doğa | 86–95 | Resmî daireler |
| 31–40 | 🎒 Okul ve boş zaman | 96–105 | İletişim ve medya |
| 41–50 | Şehir ve yolculuk | 106–120 | Toplum ve çevre |
| 51–60 | Sağlık ve duygular | 121–135 | Kariyer ve eğitim |
| 136–149 | Günlük hayat | 220–233 | Arkadaşlar ve duygular |
| 150–163 | Mutfakta | 234–247 | Kurs ve sınav |
| 164–177 | Doktorda | 248–261 | İş arıyorum |
| 178–191 | Ev arıyorum | 262–274 | Boş zaman ve kutlama |
| 192–205 | Alışveriş ve para | 275–287 | Telefon ve internet |
| 206–219 | Yolda | 288–300 | Hava, doğa, çevre |

- Yeni kelimeler %80 olasılıkla dünyanın konusundan seçilir (panel → `level.topicPercent`). O seviyede uygun kelime kalmadıysa başka konudan gelir; gerçekte dünya başına yaklaşık %50–85 konu içidir. Seviye karışımı değişmez.
- 21. bölümden sonra her bölümde (özel bölümler ve "Sonsuz" dahil) en az 1 A1 ve 1 A2 kelimesi vardır (panel → `level.minA1`, `level.minA2`). Yeni kolay kelime kalmayınca en uzun süredir görülmeyen tekrar gelir.
- Yeni kelimelerin %80'i, uygun adaylar içinde günlük hayatta en çok kullanılanlardan seçilir (panel → `level.frequentPercent`). Sıklık (1–5) `Data/siklik.txt` dosyasındadır; orada olmayan kelime 3 sayılır.
  Kaynak: [wordfreq](https://github.com/rspeer/wordfreq) 3.1.1 (Robyn Speer), veri lisansı [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/). Değerler günlük konular öne alınarak uyarlandı; `Data/siklik.txt` aynı lisansla paylaşılır.
- Konu, kelimenin `Topic` alanıdır (`Data/kelimeler.txt` ya da panel). Dünyaların konuları `Services/Worlds.cs`, ad ve resimleri `wwwroot/js/game.js` → `WORLDS`; ikisinin aynı olduğunu test denetler.
- **🎓 DTZ çubuğu** (harita ve Hesabım): A1–B1 kelimelerinden en son zorlanmadan bulunanların oranı. Sınav puanı tahmini değildir.

## Zorluk artışı
| Bölüm | Seviye | Kelime karışımı | Kelime sayısı |
|---|---|---|---|
| 1–20 | A1 | %100 A1 | 3–4 (4. bölümden sonra 4) |
| 21–60 | A1–A2 | %60 A1, %40 A2 | 4–5 |
| 61–150 | A2 | %30 A1, %70 A2 | 5 |
| 151–300 | A2–B1 | %15 A1, %60 A2, %25 B1 | 5 |
| 301+ | ♾️ Sonsuz | %5 A1, %25 A2, %40 B1, %30 B2 | 5 |

KEL-126 ile harita 135'ten 300 bölüme çıktı ve B1/B2 kelimeleri daha geriye alındı. Kelime uzunluğu ve harf sayısı yaklaşık 45. bölüme kadar artar, sonra aynı kalır (en fazla 15 harfli kelime, bölümde 30 harf). Kelime uzunluğu ve toplam harf sayısı da bölümle birlikte artar. Seçimde öğrenilmemiş kelimelere ve isimlere (artikel öğrenmek için) öncelik verilir; her bölümde 1 adet "tekrar" kelimesi gelebilir.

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
Data/kelimeler.txt         4614 kelime (A1 899, A2 2061, B1 1020, B2 634; DTZ / günlük hayat)
Data/siklik.txt            kelimelerin kullanım sıklığı (1–5)
Services/LevelGenerator.cs Bölüm üretimi, zorluk karışımı, karo puanları
Services/ScoreCalculator.cs sunucu tarafı puan hesabı (KEL-22)
Services/StatsService.cs   istatistik: günlük özet, eski kayıt temizliği (KEL-56)
Services/AdminAuth.cs      admin girişi: şifre özeti, cookie oturumu, deneme sınırı (KEL-50)
AdminUi/                   yönetim paneli sayfaları (wwwroot dışında, sadece admin'e)
wwwroot/                   index.html, css/game.css, js/game.js (oyun arayüzü), js/sfx.js (ses efektleri + sesli okuma)
wwwroot/sw.js              service worker (önbellek, çevrimdışı ekranı); manifest.webmanifest, icons/ (PWA)
wwwroot/js/ads.js          reklam katmanı: Google Ad Placement API, test modu, duraklatma (KEL-66)
wwwroot/icons/og-image.png paylaşım görseli; robots.txt, sitemap.xml, ads.txt Program.cs'de ayardan üretilir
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

**Bellekteki kelime listesi (KEL-103):** Aktif kelimeler `Services/WordCache.cs` içinde bellekte durur, bölüm açılışı `Words` tablosunu okumaz. Panel, içe aktarma ve `kelimeler.txt` değişiklikleri listeyi kendiliğinden yeniler. Veritabanı elle (`sqlite3`) değiştirilirse ya da kodda `Words` için `ExecuteUpdate`/ham SQL kullanılırsa liste yenilenmez: ilkinde servisi yeniden başlat, ikincisinde `WordCache.Invalidate()` çağır.

## Hesap ve giriş

- **Hemen oyna (KEL-78):** tek dokunuşla misafir hesap (`Oyuncu1234`) açılır ve 1. bölüm başlar. İsim 3. bölümden sonra sorulur ("Sonra" denirse 5 bölüm sonra yeniden) ya da Hesabım'dan verilir. Misafirler skor tablosunda görünmez; hiç bölüm bitirmeyen misafir hesap 30 gün sonra gece görevinde silinir. İsim doluysa üç boş isim önerilir.
- "Kendi adımla başla" seçilirse ad **bir kez** sorulur. Sunucu cihaza gizli bir anahtar (token) verir, tarayıcı bunu hatırlar; sayfa yenilense de haritaya dönülse de tekrar isim sorulmaz.
- İsimler benzersizdir (büyük/küçük harf ve boşluk fark etmez). Başkasının adını yazmak o hesaba **girmez**: "Bu isim kullanılıyor" der.
- Kayıtta bir **kurtarma kodu** (`KELI-XXXX-XXXX-XXXX`) gösterilir. Başka cihazda veya tarayıcı verisi silinince giriş ekranındaki "🔑 Hesabım var" ile bu kodla girilir. Kod 👤 Hesabım sayfasında da görünür, istenirse yenisi üretilir (eskisi geçersiz olur).
- 👤 Hesabım: ad değiştirme, puan/altın/bölüm/yıldız, seviyeye göre öğrenilen kelimeler, katılma ve son oynama tarihi, sözlük, kurtarma kodu, çıkış (onaylı; sadece o cihazdan çıkar).
- Sunucuda anahtarların ve kurtarma kodlarının sadece SHA-256 özeti durur. Kayıt / kurtarma denemeleri ziyaretçi IP'si başına dakikada 60 ile sınırlıdır (`RateLimit__AuthPerMinute`).
- Eski sürümden gelen oyuncu (cihazda sadece oyuncu numarası kayıtlı) ilk açılışta bir kez otomatik anahtar ve kurtarma kodu alır. Aynı isimli eski kayıtlar ("Mehmet" / "mehmet") sonuna sayı eklenerek ayrılır.

## API
Oyuncuya ait uçlar `Authorization: Bearer <token>` ister, yoksa `401` döner.

| Metot | Yol | Açıklama |
|---|---|---|
| POST | /api/players | `{name}` yeni oyuncu → `{token, recoveryCode, player}`; isim alınmışsa `409` + `suggestions` (3 boş isim) |
| POST | /api/players/guest | isimsiz başla (misafir) → `{token, recoveryCode, player}` |
| POST | /api/players/recover | `{code}` kurtarma koduyla giriş → `{token, player}` |
| POST | /api/players/claim | `{playerId}` eski sürümden geçiş (hesabın hiç anahtarı yoksa, bir kez) |
| GET | /api/players/me | oyuncu, yıldızlar, açık bölüm |
| GET | /api/players/me/account | Hesabım özeti |
| PUT | /api/players/me/name | `{name}` ad değiştir; misafir hesabı isimli yapar, dolu isimde `409` + `suggestions` |
| POST | /api/players/me/recovery | yeni kurtarma kodu |
| POST | /api/players/me/logout | bu cihazın anahtarını sil |
| GET | /api/players/me/words | öğrenilen kelimeler |
| POST | /api/players/me/spend | ipucu için altın harca |
| GET | /api/players/me/daily | günlük seri ve hedef: `{streak, bestStreak, levels, words, goalLevels, goalWords, reached, claimed, reward}` |
| POST | /api/players/me/quiz | `{level}` artikel bonus turunu başlat → `{quizId, words:[{id, german, turkish}]}` (artikel dönmez) |
| POST | /api/players/me/badges | yeni kazanılan rozetleri kaydet, hepsini ilerlemesiyle döner → `{fresh, coins, badges}` |
| POST | /api/players/me/review | `{listen}` tekrar turu başlat → `{roundId, questions:[{wordId, kind, german, options}]}` |
| POST | /api/players/me/review/{id}/answer | `{wordId, answer}` → `{ok, right, box, finished, correct, total, coins}` |
| POST | /api/players/me/quiz/{id}/answer | `{wordId, article}` → `{ok, article, finished, correct, total, coins, points}` |
| GET | /api/levels/{n} | bölüm üret (kilitli bölüm → `400`) |
| GET | /api/players/me/push | seri hatırlatması (`enabled`) ve düello bildirimi (`duels`) sunucuda açık mı, saat ve gönderici anahtarı (KEL-85, KEL-143) |
| POST | /api/players/me/push | `{endpoint, p256dh, auth, streak, duels}` bu cihazda bildirimi aç; boş bırakılan tür değişmez → `{streak, duels}` |
| POST | /api/players/me/push/off | `{endpoint}` ikisini de kapat ve adresi sil |
| GET | /api/players/me/shop | dükkân ürünleri, fiyatlar ve sahip olunanlar (KEL-84) |
| POST | /api/players/me/shop/buy | `{itemId}` satın al ve kullan |
| POST | /api/players/me/shop/use | `{itemId, type}` sahip olunanı kullan; `itemId` boşsa klasik görünüm |
| GET | /api/players/me/worlds | dünya başına öğrenilen kelime ve yıldız sandığı, DTZ ilerlemesi |
| POST | /api/players/me/worlds/{dünya}/chest | sandığı aç |
| GET | /api/daily-puzzle | günün bulmacasının durumu ve oyuncunun sonucu (KEL-86) |
| POST | /api/daily-puzzle/start | bulmacayı başlat ya da kaldığın yerden sürdür; bitirildiyse `409` |
| POST | /api/daily-puzzle/complete | `{date, durationMs, results}` sonucu kaydet |
| GET | /api/daily-puzzle/ranking | günün ilk 20 oyuncusu |
| POST | /api/daily-puzzle/share | Paylaş düğmesi sayacı |
| GET | /api/friends | kodum, davet yolum, arkadaşlar, gelen ve giden istekler, engellediklerim (KEL-139) |
| GET | /api/friends/count | cevap bekleyen istek sayısı |
| POST | /api/friends/request | `{code}` arkadaş koduyla istek gönder |
| POST | /api/friends/code | kodu ve davet bağlantısını yenile |
| POST | /api/friends/{id}/{işlem} | `accept`, `remove`, `block`, `unblock` |
| GET | /api/friends/invite/{kod} | davet edenin adı ve simgesi (oturum gerekmez, KEL-140) |
| POST | /api/friends/invite | `{code}` daveti kabul et |
| GET | /api/duels | düellolarım: `invited`, `inviting`, `started`, `your_turn`, `waiting`, `done`, `expired` (KEL-141) |
| POST | /api/duels | `{friendId}` düelloya davet et; `friendId` yoksa bağlantı için `token` döner |
| POST | /api/duels/{id}/accept, /decline | daveti kabul et; reddet ya da geri al |
| POST | /api/duels/{id}/start | sıramı oyna; bitirildiyse `409` |
| POST | /api/duels/{id}/complete | `{durationMs, results}` sonucu kaydet |
| GET | /api/duels/{id} | sonuç (sadece kendi turunu bitirene) |
| POST | /api/duels/{id}/rematch | hafıza rövanşına davet et |
| POST | /api/duels/{id}/reaction | `{emoji}` hazır tepki |
| POST | /api/duels/claim | `{token}` bağlantıdaki düelloyu kabul et |
| POST | /api/levels/{n}/complete | bölüm sonucu kaydet; cevapta `daily` (seri ve hedef) ve `quiz` (bonus tur var mı). Aynı sonuç ikinci kez gelirse `409` + `{saved, stars, score}`, puan bir kez yazılır (KEL-77) |
| POST | /api/feedback | `{text, screen, platform}` geri bildirim (5–1000 karakter, oyuncu başına günde 5) → `{code: "MSJ-12"}` (KEL-75) |
| GET | /api/leaderboard?period=all\|week&take=50 | skor tablosu (**sadece giriş yapmış oyuncuya**, oturumsuz 401; KEL-74): `{rank, name, score, level, cefr, learnedCount, stars}`; id, anahtar ve altın dönmez |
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

## Bağlantı koparsa (KEL-77)

Bölüm sonucu önce cihaza (`localStorage: ko-pending`), sonra sunucuya yazılır. Bağlantı yoksa bölüm sonu penceresinde "Bağlantı koptu, sonucun saklandı" ve 🔄 **Tekrar dene** çıkar; internet gelince ya da uygulama yeniden açılınca sonuç kendiliğinden gönderilir.

## Geri bildirim (KEL-75)

Haritadaki 💬 **Fikrini yaz** ya da Ayarlar'daki düğme: tek metin kutusu. Misafirler de yazabilir. Mesaj `Feedbacks` tablosuna `MSJ-<no>` koduyla, bulunulan ekran, bölüm, uygulama sürümü ve platformla kaydedilir; IP saklanmaz, 12 ay sonra ya da oyuncu silinince silinir. Panelde 💡 İyileştirmeler → **Gelen mesajlar** sekmesinde görünür.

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

Haritadaki 🏆 **Skorlar** butonuyla açılır. **Giriş yapmamış biri skor tablosunu göremez (KEL-74):** giriş ekranında sadece "Skor tablosunu görmek için oyuna gir." yazar ve `/api/leaderboard` oturumsuz istekte 401 döner; yanıt `private, no-store` ile gelir. Satırlarda sıra (🥇🥈🥉), profil simgesi (seçmeyende 👋), ad, puan, bölüm ve oyuncunun şu anki dil seviyesi rozeti (bölüm 1–20 A1, 21–70 A2, 71–105 B1, 106+ B2) var.

- **Tüm zamanlar** toplam puana, **Bu hafta** pazartesi 00:00'dan (Almanya saati) beri kazanılan puana göre sıralar. Haftalık puan `ScoreEvents` tablosunda tutulur; tablo ilk açıldığında eski bölüm sonuçlarından doldurulur.
- Eşitlikte: puan ↓, bölüm ↓, kayıt tarihi ↑. Hiç puanı olmayan oyuncu listelenmez.
- Oyuncu ilk 50'de değilse kendi sırası altta sabit satırda, kendi satırı her zaman sarı görünür.
- Sonuç 30 sn önbellekte tutulur, bölüm bitince önbellek temizlenir.
- İsimler giriş yapmış tüm oyunculara görünür olduğu için kayıt ve isim değişikliğinde basit bir küfür filtresi var (`Auth.IsOffensive`).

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

Site adı **Wordfinde** (wordfinde.de). `index.html` başlık, açıklama, canonical, hreflang, Open Graph/Twitter kartı (`icons/og-image.png`, 1200×630) ve JSON-LD (`WebSite` + `WebApplication`) içerir. Giriş ekranındaki "Nasıl bir oyun?", "DTZ B1 sınavına hazırlık" ve "Nasıl başlarım?" metinleri JavaScript olmadan da okunur (arama motorları için anahtar kelimeler: Almanca kelime oyunu, DTZ B1, artikel). Logo `WORD` karoları ve `FINDE` yazısıdır; manifest adı da Wordfinde. `robots.txt` `/api/`'yi kapatır, `sitemap.xml` ana sayfayı listeler.

**Alan adı koda gömülü değil (KEL-62).** Canonical, Open Graph/Twitter, JSON-LD, `sitemap.xml` ve `robots.txt` içindeki adres panelde **Ayarlar → Site → Sitenin adresi** ayarından gelir (`index.html` içinde `{{base}}`). Ayar boşsa isteğin geldiği adres kullanılır.

**Asıl adres: `https://wordfinde.de`.** Eski adres (`wordtiles.mehmetkarahuyuk.de`) yalnızca yönlendirme için kalır. Geçiş adımları:

1. DNS: `wordfinde.de` ve `www.wordfinde.de` için A/AAAA kaydı sunucuya, sonra sertifika (`certbot --nginx -d wordfinde.de -d www.wordfinde.de`).
2. Nginx: `wordfinde.de` asıl site (uygulamaya `proxy_pass http://127.0.0.1:5030`, `Host` ve `X-Forwarded-Proto` başlıklarıyla); `www` ve eski adres `301` ile `https://wordfinde.de` adresine yönlenir (aşağıdaki örnek).
3. Panelde **Ayarlar → Site → Sitenin adresi** = `https://wordfinde.de` (sonunda `/` yok).
4. Search Console'da `wordfinde.de` alan adı mülkünü DNS TXT ile doğrula, `https://wordfinde.de/sitemap.xml` gönder; eski mülkte "Adres değişikliği" aracını kullan.
5. AdSense'te siteyi `wordfinde.de` olarak ekle (KEL-63); `ads.txt` aynı içerikle yeni adreste de açılır, ayardan geldiği için.

Not: systemd servisi **`wordfinde`** (`wordfinde.service`), uygulama klasörü **`/var/www/wordfinde.de`**. Veritabanı klasörü (`/var/lib/wordtiles`) iç addır, kullanıcıya görünmez; taşınmadıkça `deploy.yml` içindeki `DATA_DIR` aynı kalır.

Oyuncu oturumu tarayıcıda alan adına bağlıdır (localStorage): eski adreste oynayanlar yeni adreste **kurtarma koduyla** tekrar girer, ana ekrana eklenmiş eski uygulama da yeni adresten yeniden eklenmeli.

Sunucuda bir kez yapılacaklar:

```nginx
# Asıl site: https://wordfinde.de
server {
    listen 443 ssl http2;
    server_name wordfinde.de;
    # ssl_certificate ...  (certbot ekler)
    location / {
        proxy_pass http://127.0.0.1:5030;
        proxy_set_header Host $host;
        proxy_set_header X-Forwarded-For $proxy_add_x_forwarded_for;
        proxy_set_header X-Forwarded-Proto $scheme;
    }
}
# http, www ve eski adres → https://wordfinde.de (tek adres)
server {
    listen 80;
    server_name wordfinde.de www.wordfinde.de wordtiles.mehmetkarahuyuk.de;
    return 301 https://wordfinde.de$request_uri;
}
server {
    listen 443 ssl http2;
    server_name www.wordfinde.de wordtiles.mehmetkarahuyuk.de;
    # ssl_certificate ...  (her iki ad için geçerli sertifika)
    return 301 https://wordfinde.de$request_uri;
}
```

**Gerçek ziyaretçi adresi (KEL-90):** Site Cloudflare arkasında. Uygulama `X-Forwarded-For` içinden Cloudflare adresini atlayıp ziyaretçinin adresini alır (`Services/ClientIp.cs`), Nginx'te ek ayar gerekmez; yukarıdaki `X-Forwarded-For` satırı yeterlidir. Kayıt sınırı ve admin giriş kilidi bu adresle sayılır. Kontrol: panelde Denetim kaydı → bir giriş kaydındaki IP kendi adresin olmalı. 104.16–31.x, 162.158.x ya da 172.64–71.x görünüyorsa Cloudflare listesi güncellenmeli; `127.0.0.1` görünüyorsa Nginx'te `X-Forwarded-For` satırı eksiktir.

[Google Search Console](https://search.google.com/search-console) adımları yukarıda (4).

## Reklam (KEL-62)

Google AdSense **H5 Games Ads** ([Ad Placement API](https://developers.google.com/ad-placement/apis)) kullanılır. `wwwroot/js/ads.js`:

- Panelde reklam kapalıysa Google'a hiçbir istek gitmez. Açıksa `adsbygoogle.js` sayfa açıldıktan sonra yüklenir; test modunda `data-adbreak-test="on"` eklenir.
- `Ads.interstitial(name)` ve `Ads.rewarded(name)` her zaman bir sonuçla döner (`{shown, status}`), asla hata fırlatmaz. Reklam engelleyici, ağ hatası ya da stok yoksa oyun hemen devam eder; reklam 8 sn içinde açılmazsa beklenmez.
- Reklam açıkken ses efektleri ve sesli okuma susar, bölüm süresi ve otomatik ipucu durur; reklam kapanınca kaldığı yerden devam eder (Ayarlar penceresiyle aynı duraklatma).
- Service worker Google adreslerini önbelleğe almaz (başka alan adındaki istekler hiç yakalanmaz).
- **Çerez izni (DSGVO, KEL-64):** Google'ın kendi, sertifikalı TCF 2.2 izin penceresi kullanılır. Pencereyi `adsbygoogle.js` açar: AB/AEA, İngiltere ve İsviçre'den ilk ziyarette, giriş ekranında. `ads.js` izin kararını IAB `__tcfapi` ile izler ve karar gelmeden reklam istemez (pencere 10 sn içinde gelmezse oyun beklemez). Oyuncu tercihini **Ayarlar → 🍪 Çerez tercihleri** ile değiştirebilir (`googlefc.showRevocationMessage`); bu satır sadece reklamlar açıkken görünür. Oyunun kendi verileri (localStorage: oturum anahtarı, ses ayarı) zorunlu teknik veridir, izin gerektirmez.
- **Reklamları açmadan önce AdSense'te bir kez:** *Gizlilik ve mesajlaşma → Avrupa düzenlemeleri (GDPR)* mesajı oluştur, siteyi seç, dili Türkçe/Almanca yap, "Gizlilik ve çerez ayarları" bağlantısını ekle ve yayınla. Datenschutz sayfası (KEL-63) hazır olunca mesajda gizlilik politikası adresi olarak ver.
- **Herkese açık sayfalar:** `/hakkimizda`, `/iletisim` ve `/almanca-kelimeler` (12 konu) sunucuda üretilir (`Services/ContentPages.cs`). Kelimeler veritabanından gelir, panelde düzeltilen kelime burada da değişir. Yeni konu için `ContentPages.Topics` listesine kayıt eklenir, sitemap kendiliğinden güncellenir. İletişim e-postası *Ayarlar → Impressum* alanından okunur. Bu sayfalara reklam kodu yüklenmez.
- **Impressum ve Datenschutz (KEL-63):** `/impressum` ve `/datenschutz` sayfaları sunucuda üretilir (`Services/LegalPages.cs`), kişisel bilgiler koda yazılmaz: panelde *Ayarlar → Impressum* (ad, adres, e-posta, isteğe bağlı telefon/ek bilgi/hosting). Metin Almancadır, başında kısa Türkçe özet vardır. Reklamlar açıksa Datenschutz'da Google AdSense ve çerez izni bölümü görünür, kapalıysa "reklam yok" yazar. İstatistik saklama süresi `Stats:RetentionDays` değerinden gelir. Giriş ekranının altında ve Ayarlar penceresinde bağlantıları var, sitemap'te listelenir. **Gerçek veri akışı değişirse (yeni veri, yeni servis) `LegalPages.cs` ve `Updated` tarihi de güncellenmeli.** AdSense GDPR mesajında gizlilik politikası adresi olarak `https://wordfinde.de/datenschutz` verilir.
- Reklamların nerede gösterileceği ayrı biletlerde: ara reklam KEL-67, ödüllü reklam KEL-68, banner KEL-69.

## Admin paneli (KEL-49 … KEL-61)

`/admin` adresi sadece yöneticiye açıktır. Kullanıcı adı ve şifre **repoda değil, sunucuda** (servis ayarındaki ortam değişkenlerinde) durur. Uygulama şifreyi PBKDF2-SHA256 ile özetleyerek karşılaştırır.

**Sunucuda bir kez kurulum (root olarak):** servis ayarına (`sudo systemctl edit wordfinde`) iki satır ekle ve servisi yeniden başlat:
```ini
[Service]
Environment="AdminUser__Username=admin"
Environment="AdminUser__Password=<şifre>"
```
Şifre boşluk veya özel karakter içeriyorsa satırı tırnak içinde yaz; `%` karakteri systemd'de `%%` olarak yazılır.

Daha güvenli seçenek: şifrenin kendisi yerine özetini ver. `dotnet /var/www/wordfinde.de/KelimeOyunu.dll --hash-admin-password` ile özeti üret ve `AdminUser__Password` yerine `Environment="Admin__PasswordHash=pbkdf2-sha256.…"` yaz. (Servis ayarlarındaki ortam değişkenleri sunucudaki diğer kullanıcılar tarafından `systemctl show` ile okunabilir; özet okunsa da şifre çıkarılamaz.)

Ayar yoksa admin girişi kapalıdır (giriş 503 döner, log'a uyarı yazılır).

**Yerelde denemek için:** `AdminUser__Username` ve `AdminUser__Password` ortam değişkenleriyle çalıştır (ör. `launchSettings.json` içinde, repoya ekleme). Yerelde cookie anahtarları proje klasöründeki `keys/` klasörüne yazılır (`.gitignore`'da).

**Güvenlik:**
- Giriş ayrı bir cookie ile tutulur (`kel_admin`: HttpOnly, Secure, SameSite=Strict), 8 saat sonra düşer. Cookie anahtarları veritabanı klasöründe (`keys/`) durur, servis yeniden başlayınca giriş düşmez.
- Şifresiz `/admin` → giriş sayfasına yönlendirme, `/api/admin/*` → 401; oyuncu anahtarı (Bearer) ile → 403.
- Yanlış girişte sadece "Bilgiler hatalı." yazar. Bir IP'den 15 dakikada 5 yanlış denemeden sonra 15 dakika kilit (429).
- Yazma isteklerinde `X-Admin-Request: 1` başlığı zorunlu (CSRF koruması).
- `/admin` sayfaları arama motorlarına kapalı (`noindex`, `robots.txt`), önbelleğe alınmaz, service worker'dan geçmez. Sayfalar `AdminUi/` klasöründe, `wwwroot` dışında.
- İsteğe bağlı ek kat: Nginx'te `/admin` ve `/api/admin` için IP izin listesi.

### Panel sayfaları (KEL-51…60)

| Sayfa | Ne yapar |
|---|---|
| 📊 Gösterge paneli | Seçilen dönemde aktif/yeni oyuncu, oynanan bölüm, bitirme oranı, ipucu oranı; bir önceki dönemle karşılaştırma ve grafikler |
| 📚 Kelimeler | Ara (ä/ö/ü/ß olmadan da: `strasse` → Straße), filtrele, ekle, düzenle, pasife al, toplu işlem, kelime geçmişi |
| 📥 İçe aktar | CSV / Excel / `kelimeler.txt` → önizleme → yükle; yükleme geçmişi ve **geri al** |
| 📤 Dışa aktar ve yedek | Excel, CSV, `kelimeler.txt` indir; veritabanı yedeği al ve indir |
| 👥 Oyuncular | Ara, ayrıntı, isim düzelt, puan/altın düzelt (sebep zorunlu), askıya al, skor tablosundan gizle, cihazlardan çıkış, yeni kurtarma kodu, sil (DSGVO), eski hesap temizliği |
| 💡 İyileştirmeler | Oyuncu mesajlarından çıkan öneriler, onay düğmeleri ve gelen mesajlar (aşağıda) |
| 📈 Oyun istatistikleri | Bölüm tablosu (tıkanma noktaları kırmızı), gün/saat ısı haritası, huni, geri dönüş, tekrar kutuları |
| 🔤 Kelime istatistikleri | En zor / en çok ipucu / en kolay / hiç çıkmayan / seviyesi şüpheli kelimeler; oyuncuların denediği ama listede olmayan kelimeler |
| 🗒️ Denetim kaydı | Panelde yapılan her değişiklik: kim, ne zaman, önce → sonra (1 yıl saklanır) |
| ⚙️ Oyun ayarları | Aşağıdaki ayarlar; kaydedince hemen geçerli, yeniden başlatma gerekmez |

### İyileştirmeler ve onay (KEL-92)

- `MSJ-12` bir oyuncunun mesajı, `IY-7` bir ya da daha çok mesajdan çıkan öneridir. Kodlar değişmez ve yeniden kullanılmaz.
- Durumlar: Önerildi → Onaylandı → Yapılıyor → Push bekliyor → Yayında (sürüm yazılır). Yan yollar: Ertelendi (tarihi gelince yeniden "karar bekleyen" olur), Reddedildi.
- **Onay dondurulur:** başlık, gerekçe, yapılacaklar, fikir ve risklerin özeti saklanır. Bu metin sonradan değişirse onay düşer. Öncelik, zaman, not ve Jira kodu onayı etkilemez. Onay, ekranda görülen metne verilir; metin arada değiştiyse sunucu 409 döner.
- Mesajlar: arama, öneriye bağlama, "gereksiz" işareti, silme. Menüde yeni mesaj sayısı görünür. Silinen mesajın metni denetim kaydında da kalmaz.
- Kurallar `Services/Improvements.cs`, uçlar `Admin/AdminImprovementsApi.cs` (`/api/admin/improvements`, `/api/admin/feedback`).

### Claude erişimi (KEL-93)

Claude `/api/agent` adresini `Authorization: Bearer <anahtar>` ile kullanır. Admin oturumundan ayrıdır.

| Metot | Adres | Açıklama |
|---|---|---|
| GET | /api/agent/feedback?status=new | mesajlar (kod, metin, sürüm, bölüm, ekran, platform, tarih; **oyuncu bilgisi yok**) |
| GET | /api/agent/improvements, /improvements/{id} | öneriler, isteyen oyuncu sayısı, `approvalValid` |
| POST / PUT | /api/agent/improvements, /improvements/{id} | öneri ekle; karar bekleyen ya da ertelenen öneriyi güncelle (`rev` zorunlu). Onaylanmışta sadece `jiraKey` ve not |
| POST | /api/agent/improvements/{id}/status | sadece `in_progress`, `awaiting_push`, `released`, o da geçerli onay varsa |
| POST | /api/agent/feedback/{id}/link, /junk | sadece yeni mesajda |

- Yapamadıkları: onay, erteleme, reddetme, mesaj silme, oyuncu, kelime, ayar ve yedek uçları.
- Panelde **Ayarlar → Claude → Claude erişimi** varsayılan olarak kapalıdır; kapalıyken bütün çağrılar 403 alır. Yanlış anahtar 401 alır.
- Her çağrı denetim kaydına "claude" adıyla yazılır. Sınır dakikada 120 istek.

**Kurulum:** sunucuda `dotnet /var/www/wordfinde.de/KelimeOyunu.dll --new-agent-key` bir anahtar ve özetini yazar. `Environment="Agent__KeyHash=…"` satırını servis ayarına ekle (`sudo systemctl edit wordfinde`), servisi yeniden başlat. Anahtarın kendisi repoya, sunucuya ya da sohbete yazılmaz. Yenilemek için aynı adımları tekrarla, eski anahtar geçersiz olur.

### İçe aktarma şablonu

Panelden **⬇ Excel şablonu** ile indirilebilir. Sütunlar (sıra önemli değil, başlıklar Türkçe, Almanca veya İngilizce olabilir):

| Seviye | Artikel | Almanca | Türkçe | Tür | Çoğul | Örnek | Konu |
|---|---|---|---|---|---|---|---|
| A1 | der | Tisch | masa | isim | Tische | Der Tisch ist neu. | Wohnen |
| A2 | | bezahlen | ödemek | fiil | | Ich bezahle mit Karte. | Einkaufen |

- Zorunlu: Seviye (A1–B2), Almanca (2–15 harf, boşluk/tire yok), Türkçe. İsimlerde artikel zorunlu; `der Tisch` tek hücrede de yazılabilir.
- Tür: `isim/fiil/sıfat/diğer` (veya N/V/A/O, Nomen/Verb…). Boşsa artikel varsa isim sayılır.
- CSV: `;` veya `,` ayırıcı, UTF-8 veya Windows-1252 (eski Excel). `.xls` desteklenmez, `.xlsx` olarak kaydet. En fazla 5 MB / 10.000 satır.
- Aynı kelime (Almanca + artikel) zaten varsa: dokunma / güncelle / sadece boş alanları doldur seçilir. Dosya içindeki tekrarlar ve hatalı satırlar önizlemede kırmızı görünür, Excel olarak indirilebilir.
- Her yüklemeden önce otomatik yedek alınır. Yükleme geçmişinden **geri al**: eklenen kelimeler silinir (oyuncuların öğrendikleri pasif yapılır), güncellenenler eski haline döner.
- `=`, `+`, `-`, `@` ile başlayan hücreler dışa aktarmada başına `'` eklenerek metin olarak yazılır (Excel formül enjeksiyonu yok).

### Yedekten geri yükleme

Yedekler `/var/lib/wordtiles/backups/` klasöründedir (her içe aktarmadan önce, her gece ve elle; son 14 yedek). Ayrıca otomatik yayın her deploy'dan önce `/home/github/backups/` içine yedek alır.

```bash
sudo systemctl stop wordfinde
cd /var/lib/wordtiles
sudo cp kelimeoyunu.db kelimeoyunu.db.bozuk-$(date +%F-%H%M)          # mevcut hali sakla
sudo rm -f kelimeoyunu.db-wal kelimeoyunu.db-shm
sudo cp backups/kelimeoyunu-YYYYMMDD-HHMMSS-import.db kelimeoyunu.db    # istenen yedek
sudo chown www-data:www-data kelimeoyunu.db && sudo chmod 660 kelimeoyunu.db
sudo systemctl start wordfinde
curl -s http://127.0.0.1:5030/health    # → Healthy
```

Sadece bir içe aktarmayı geri almak için yedek gerekmez: **İçe aktar → Yükleme geçmişi → geri al**.

### Oyun ayarları ve varsayılanları

| Ayar | Varsayılan | Anlamı |
|---|---|---|
| Başlangıç altını | 150 | Yeni oyuncunun ilk altını |
| Anlam ipucu fiyatı | 10 | 🇹🇷 Anlam düğmesi (altın) |
| Harf ipucu fiyatı | 25 | 💡 Harf düğmesi (altın) |
| Otomatik ipucu | 25 sn | Bu kadar süre ilerleme olmazsa ücretsiz ipucu |
| Otomatik ipucu tekrarı | 20 sn | Sonraki ücretsiz ipuçları arası |
| Bölüm bonusu | 50 + 10 × bölüm | Bölüm bitince verilen puan |
| Yeni kelimenin Türkçesi | A1 ve A2 bölümleri | Baştan gösterilsin mi: Kapalı / A1 ve A2 bölümleri (1–70) / Bütün bölümler (KEL-79) |
| Hatırlama bonusu | 20 | Tekrar kelimesini ipucusuz bulunca verilen puan |
| En yüksek hız bonusu | 120 | Hız bonusu = bu değer − saniye (en az 0) |
| İlk bölümlerde en uzun kelime | 4 | En uzun kelime = bu değer + (zorluk bölümü+1)/2 harf (1. bölümde 5), en fazla 15; zorluk bölümü A1/A2'de bölüm numarasının yarısı gibi artar |
| Toplam harf sınırı | 30 | Bir bölümdeki tüm kelimelerin harf toplamı (12 + zorluk bölümü; kelime sayısı × 4 sığmıyorsa o kadar). 30'un üstünde küçük telefonlarda karolar sığmayabilir |
| Kelime sayısı | `3:3; 24:4; *:5` | "bölüm no'ya kadar: kelime sayısı"; `*` = geri kalan |
| Seviye karışımı | `20:A1=100; 40:A1=65,A2=35; 70:A1=25,A2=50,B1=25; 85:A1=10,A2=30,B1=50,B2=10; 105:A2=20,B1=50,B2=30; *:A2=15,B1=40,B2=45` | Bölüm aralığına göre seviye yüzdeleri; her aralığın toplamı 100 olmalı |
| 🥉 Bronz: bölüm | 3 | Bronz ödül için bitirilecek bölüm sayısı |
| 🥉 Bronz: kelime | 15 | …ya da bulunacak kelime sayısı (hangisi önce olursa) |
| 🥉 Bronz ödülü | 30 | Hedefe ulaşınca verilen altın |
| Seri bonusu | 5 | Bronz ödüle eklenir: seri günü × bu değer (en fazla 7 gün) |
| 🥈 Gümüş: bölüm / ödül | 8 / 50 | Aynı gün bitirilecek toplam bölüm ve altını |
| 🥇 Altın: tekrar kelimesi / ödül | 5 / 80 | İpucusuz tekrar edilecek kelime ve altını |
| 🔔 Seri hatırlatması / saati | açık / 19 | Bildirimi açan oyunculara akşam hatırlatması (Almanya saati) |
| 🔔 Arkadaş ve düello bildirimleri | açık | Kapatınca düello bildirimi kimseye gitmez (KEL-143) |
| Bonus tur sıklığı | 5 | Her N bölümde bir der/die/das turu; 0 = kapalı |
| Turdaki kelime sayısı | 5 | 3–10 |
| Doğru cevap başına altın / puan | 5 / 10 | |
| Hepsi doğru bonusu | 10 | Altın |
| Sitenin adresi | (boş) | `https://alan-adi.de`; canonical, paylaşım kartları, sitemap.xml, robots.txt. Boş = isteğin geldiği adres |
| Reklamlar açık | Kapalı | Ana anahtar (KEL-65). Kapalıyken ya da yayıncı kimliği boşken Google kodu hiç yüklenmez |
| Test modu | Açık | `data-adbreak-test="on"`: Google test reklamı, gelir yok. AdSense onayı gelene kadar açık kalmalı |
| AdSense yayıncı kimliği | (boş) | `ca-pub-` + 16 rakam; girilince sayfaya `google-adsense-account` etiketi de eklenir (site doğrulaması) |
| ads.txt içeriği | (boş) | `/ads.txt` adresinde yayınlanır; boşsa 404 |
| Impressum: ad, adres, e-posta | (boş) | `/impressum` ve `/datenschutz` bu alanlardan üretilir (KEL-63). Üçü dolmadan sayfalarda uyarı görünür ve arama motorlarına kapalıdır (`noindex`) |
| Impressum: telefon, ek bilgiler | (boş) | İsteğe bağlı (USt-IdNr. vb.) |
| Sunucu (hosting) sağlayıcısı | (boş) | Datenschutz'da yazılır |
| Reklamsız ilk bölümler | 10 | Yeni oyuncu bu bölüme kadar ara reklam görmez (KEL-67) |
| Ara reklam sıklığı | 3 | Her N bölümde en fazla bir ara reklam (KEL-67) |
| İki ara reklam arası en az | 4 dk | (KEL-67) |
| Ödüllü reklam | Açık | "İzle, altın kazan" (KEL-68) |
| Ödüllü reklam altını / günlük sınır | 20 / 5 | (KEL-68) |
| Banner | Kapalı | Sadece harita ve sözlükte (KEL-69) |
| Duyuru | (boş) | Oyunun üstünde gösterilen kısa mesaj (en fazla 200 karakter); oyuncu kapatabilir |

Ayarı boş bırakıp kaydetmek (veya **Varsayılana dön**) varsayılan değere döndürür. Fiyat değiştiğinde açık oyunlar eski fiyatla ipucu alamaz, oyun yeni fiyatı kendisi çeker.

### Testler (KEL-61)

```bash
dotnet test tests/KelimeOyunu.Tests
```

xUnit + `WebApplicationFactory`, her çalıştırmada geçici bir SQLite veritabanı. Önemli testler: tüm `/api/admin/*` uçlarının girişsiz 401 / oyuncu anahtarıyla 403 döndüğünü otomatik tarayan test, 5 yanlış girişte kilit, CSRF, kelime kuralları, `kelimeler.txt`'nin panel düzenlemesini ezmemesi, CSV/Windows-1252/XLSX içe aktarma, formül hücreleri, geri alma, dışa aktar → içe aktar = "hepsi aynı", istatistik hesapları, askıya alınan oyuncu 403, silmede anonimleştirme, ayarların oyuna yansıması. Otomatik yayın testler geçmezse deploy etmez.

### Güvenlik kontrol listesi (KEL-61)

- [x] Admin şifresi / özeti repoda yok, sadece sunucudaki servis ayarında (`git grep -i "AdminUser__Password="` sadece README örneğini bulur).
- [x] Cookie `HttpOnly`, `Secure`, `SameSite=Strict`; yazma isteklerinde CSRF başlığı zorunlu.
- [x] Tüm sorgular EF Core / parametreli (yedek dosya yolu dahil); yedek indirmede dosya adı kalıba uymalı (dizin dışına çıkılamaz).
- [x] Panelde kullanıcıdan gelen her metin `textContent` ile yazılır (XSS yok); sıkı CSP (`default-src 'self'`, satır içi script/stil yok).
- [x] Dosya yükleme: 5 MB, 10.000 satır, sadece .csv/.xlsx/.txt, gerçek .xlsx imzası kontrolü; dosya diske yazılmaz.
- [x] `/admin` robots.txt'de kapalı, `noindex`, `no-store`, service worker önbelleğinde yok.
- [x] Production'da hata cevaplarında stack trace yok.
- [ ] Nginx: yükleme için `client_max_body_size 6m;` (varsayılan 1 MB, 5 MB'lık dosyalar için gerekli). İsteğe bağlı: `/admin` ve `/api/admin` için IP izin listesi.

```nginx
location / {
    client_max_body_size 6m;
    proxy_pass http://127.0.0.1:5030;
    # ... mevcut ayarlar
}
```

## Yayınlama (otomatik deploy)

`master` dalına her push'ta GitHub Actions (`.github/workflows/deploy.yml`) oyunu derler ve sunucuya yükler. Actions sekmesinden **Run workflow** ile elle de çalıştırılabilir. Sırasıyla şunları yapar:

1. Testleri çalıştırır (`dotnet test tests/KelimeOyunu.Tests`), biri kırılırsa yayın yapılmaz, sonra `dotnet publish -c Release`
2. Sunucudaki veritabanının yedeğini alır (`/home/github/backups`, son 10 yedek kalır)
3. Dosyaları `rsync` ile `/var/www/wordfinde.de/` klasörüne yükler (`*.db` dosyalarına dokunmaz)
4. `wordfinde` servisini yeniden başlatır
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
sudo systemctl stop wordfinde
sudo mv /var/www/wordfinde.de/kelimeoyunu.db* /var/lib/wordtiles/ 2>/dev/null || true
sudo systemctl edit wordfinde
#   açılan dosyaya ekle:
#   [Service]
#   Environment="ConnectionStrings__Game=Data Source=/var/lib/wordtiles/kelimeoyunu.db"
#   UMask=0007
sudo systemctl daemon-reload && sudo systemctl start wordfinde
curl -s http://127.0.0.1:5030/health   # → Healthy

# 2) GitHub Actions kullanıcısı (sunucuda zaten var: github) → bu uygulama için izin
usermod -aG www-data github             # veritabanı yedeğini okuyabilsin
chmod 660 /var/lib/wordtiles/kelimeoyunu.db*
chown -R github:www-data /var/www/wordfinde.de
chmod -R u=rwX,g=rX,o= /var/www/wordfinde.de
echo 'github ALL=(root) NOPASSWD: /usr/bin/systemctl restart wordfinde' > /etc/sudoers.d/github-wordtiles
chmod 440 /etc/sudoers.d/github-wordtiles
visudo -c
```

Kendi bilgisayarında yeni bir anahtar üret ve açık anahtarı sunucuya koy:

```bash
ssh-keygen -t ed25519 -C "github-actions-wordtiles" -f wordtiles_deploy -N ""
# wordtiles_deploy.pub satırını sunucuda /home/github/.ssh/authorized_keys dosyasının SONUNA ekle (>>)
ssh -i wordtiles_deploy -p <port> github@<sunucu-adresi> "systemctl is-active wordfinde"   # → active
```

GitHub → KelimeOyunu reposu → **Settings → Secrets and variables → Actions → New repository secret** (diğer projelerle aynı adlar):

| Secret | Değer |
|---|---|
| `SSH_HOST` | sunucu adresi |
| `SSH_USER` | `github` |
| `SSH_KEY` | özel anahtar dosyasının tamamı (`-----BEGIN OPENSSH PRIVATE KEY-----` … `END` satırları dahil) |

SSH portu 22 kabul edilir; sunucunun parmak izi her çalışmada `ssh-keyscan` ile alınır.

**Servis adı değişirse:** `deploy.yml` içindeki `SERVICE` değeri ile sunucudaki sudoers satırı aynı olmalı. Servis `wordtiles.mehmetkarahuyuk`, klasör `/var/www/wordtiles.mehmetkarahuyuk.de` iken `wordfinde` ve `/var/www/wordfinde.de` olarak değiştirildi (wordfinde.de geçişi). `APP_DIR` değişirse sudoers satırı değişmez ama klasörün sahibi `github:www-data` olmalı.

**Geri alma:** Hatalı commit'i `git revert <commit>` ile geri alıp push et; workflow eski hâli yeniden yayınlar. Veritabanını geri yüklemek gerekirse:

```bash
sudo systemctl stop wordfinde
sudo cp /home/github/backups/kelimeoyunu-YYYYMMDD-HHMMSS.db /var/lib/wordtiles/kelimeoyunu.db
sudo rm -f /var/lib/wordtiles/kelimeoyunu.db-wal /var/lib/wordtiles/kelimeoyunu.db-shm
sudo chown www-data:www-data /var/lib/wordtiles/kelimeoyunu.db
sudo systemctl start wordfinde
```
