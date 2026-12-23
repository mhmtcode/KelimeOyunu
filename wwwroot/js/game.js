// KelimeOyunu – istemci tarafı oyun mantığı
"use strict";

const $ = (id) => document.getElementById(id);
const el = (tag, cls, text) => {
  const e = document.createElement(tag);
  if (cls) e.className = cls;
  if (text !== undefined) e.textContent = text;
  return e;
};

// İpucu fiyatları ve süreleri admin panelinden değiştirilebilir (KEL-60); açılışta /api/config ile güncellenir.
let HINT_LETTER_COST = 25;
let HINT_MEANING_COST = 10;
const POPUP_MS = 2600;          // bulunan kelime penceresi ekranda kalma süresi
let AUTO_HINT_FIRST = 25000;    // 25 sn ilerleme yoksa otomatik ipucu
let AUTO_HINT_REPEAT = 20000;   // sonra her 20 sn'de bir
const COMBO_WINDOW = 12000 + POPUP_MS;   // pencere açıkken kombo süresi işlemez (KEL-81; sunucuda ScoreCalculator ile aynı)
let RECALL_BONUS = 20;          // anlamı gizli gelen tekrar kelimesini ipucusuz bulma bonusu (KEL-79)

// KEL-83: konu dünyaları. Sınır ve adlar Services/Worlds.cs ile aynı olmalı (test denetler).
const WORLDS = [
  { from: 1, to: 10, name: "Ailem ve evim", icon: "🏡", art: "👨‍👩‍👧🏡🛋️", cefr: "A1" },
  { from: 11, to: 20, name: "Yemek ve alışveriş", icon: "🛒", art: "🍞🛒👗", cefr: "A1" },
  { from: 21, to: 30, name: "Zaman ve doğa", icon: "⛅", art: "⏰⛅🌳", cefr: "A1–A2" },
  { from: 31, to: 40, name: "Okul ve boş zaman", icon: "🎒", art: "📚🎒⚽", cefr: "A1–A2" },
  { from: 41, to: 50, name: "Şehir ve yolculuk", icon: "🚆", art: "🏙️🚆🧳", cefr: "A1–A2" },
  { from: 51, to: 60, name: "Sağlık ve duygular", icon: "🩺", art: "💊🩺😊", cefr: "A1–A2" },
  { from: 61, to: 70, name: "Ev ve komşular", icon: "🏘️", art: "🔑🏘️♻️", cefr: "A2" },
  { from: 71, to: 85, name: "İş hayatı", icon: "💼", art: "🧑‍🔧💼📈", cefr: "A2" },
  { from: 86, to: 95, name: "Resmî daireler", icon: "🏛️", art: "📄🏛️🖋️", cefr: "A2" },
  { from: 96, to: 105, name: "İletişim ve medya", icon: "📰", art: "💬📰📺", cefr: "A2" },
  { from: 106, to: 120, name: "Toplum ve çevre", icon: "🌍", art: "🤝🌍🗳️", cefr: "A2" },
  { from: 121, to: 135, name: "Kariyer ve eğitim", icon: "🎓", art: "🚀🎓🏆", cefr: "A2" },
  { from: 136, to: 149, name: "Günlük hayat", icon: "☀️", art: "☕☀️📅", cefr: "A2" },
  { from: 150, to: 163, name: "Mutfakta", icon: "🍳", art: "🍲🍳🥕", cefr: "A2–B1" },
  { from: 164, to: 177, name: "Doktorda", icon: "🏥", art: "🤒🏥💉", cefr: "A2–B1" },
  { from: 178, to: 191, name: "Ev arıyorum", icon: "🔑", art: "📦🔑🏢", cefr: "A2–B1" },
  { from: 192, to: 205, name: "Alışveriş ve para", icon: "🛍️", art: "💶🛍️👟", cefr: "A2–B1" },
  { from: 206, to: 219, name: "Yolda", icon: "🚗", art: "🚦🚗✈️", cefr: "A2–B1" },
  { from: 220, to: 233, name: "Arkadaşlar ve duygular", icon: "🥰", art: "👭🥰🎈", cefr: "A2–B1" },
  { from: 234, to: 247, name: "Kurs ve sınav", icon: "✏️", art: "🗣️✏️💯", cefr: "A2–B1" },
  { from: 248, to: 261, name: "İş arıyorum", icon: "🧰", art: "📝🧰🤝", cefr: "A2–B1" },
  { from: 262, to: 274, name: "Boş zaman ve kutlama", icon: "🎉", art: "🎸🎉🎭", cefr: "A2–B1" },
  { from: 275, to: 287, name: "Telefon ve internet", icon: "📱", art: "📱💻📡", cefr: "A2–B1" },
  { from: 288, to: 300, name: "Hava, doğa, çevre", icon: "🌦️", art: "🌦️🦊🌱", cefr: "A2–B1" },
];
const LAST_WORLD_LEVEL = WORLDS[WORLDS.length - 1].to;
const worldIndex = (n) => WORLDS.findIndex((w) => n >= w.from && n <= w.to);

// KEL-82: özel bölümler. Sıklıklar panelden gelir (/api/config), türü sunucu belirler; buradaki sadece harita simgesi için.
const KINDS = {
  listen: { icon: "🎧", short: "Dinle", name: "Dinle ve bul", intro: "🎧 Dinle ve bul: 🔊 işaretine dokun, duyduğun kelimeyi yaz." },
  article: { icon: "🎨", short: "Artikel", name: "Artikel avı", intro: "🎨 Artikel avı: kelimeyi bul, sonra der, die ya da das seç. Doğruysa puan iki kat!" },
  puzzle: { icon: "📅", short: "Günün bulmacası", name: "Günün bulmacası", intro: "📅 Bugün herkese aynı 5 kelime. Tek deneme, süre işliyor!" },   // KEL-86
  duel: { icon: "⚔️", short: "Düello", name: "Düello", intro: "⚔️ İpucusuz bul, artikelini bil! Kelime penceresi açıkken süre durur." },   // KEL-142
  speed: { icon: "⏱️", short: "Hız", name: "Hız bölümü", intro: "⏱️ Hız bölümü: süre bitmeden kelimeleri bul, ödülü kap. Süre biterse ceza yok!" },   // KEL-105
  exam: { icon: "👑", short: "Sınav", name: "Sınav", intro: "👑 Sınav: son bölümlerde zorlandığın kelimeler. Bitirince sandık senin!" },
};
let KIND_EVERY = { listen: 0, article: 0, exam: 0, speed: 0, from: 4 };
function kindOf(n) {
  if (n < KIND_EVERY.from) return null;
  return ["exam", "article", "listen", "speed"].find((k) => KIND_EVERY[k] > 0 && n % KIND_EVERY[k] === 0) || null;
}

// Üst çubukta büyük sayılar başlığın yerini kaplamasın: 11 432 → "11,4 B" (bin), 1 250 000 → "1,2 M" (KEL-89)
function shortNum(n) {
  if (n < 10000) return String(n);
  const [v, unit] = n < 1e6 ? [n / 1000, "B"] : [n / 1e6, "M"];
  return (Math.floor(v * 10) / 10).toLocaleString("tr-TR", { maximumFractionDigits: v >= 100 ? 0 : 1, useGrouping: false }) + " " + unit;
}
function setPill(id, n) {
  $(id).textContent = shortNum(n);
  $(id).title = n.toLocaleString("tr-TR");
}

let player = null;
let soundOn = localStorage.getItem("ko-sound") !== "off";
let popupOn = localStorage.getItem("ko-popup") !== "off";   // bulunan kelime penceresi (KEL-81), Ayarlar'dan kapanır
let G = null; // aktif bölüm durumu

// ---------------- API ----------------
// Oturum: sunucunun verdiği gizli cihaz anahtarı (KEL-40). İsim şifre değildir.
const TOKEN_KEY = "ko-token", CODE_KEY = "ko-recovery", LEGACY_KEY = "ko-player";
let token = localStorage.getItem(TOKEN_KEY);

async function api(path, opts = {}) {
  const headers = { "Content-Type": "application/json" };
  if (token) headers.Authorization = "Bearer " + token;
  let res;
  try {
    res = await fetch("/api" + path, {
      ...opts,
      headers,
      body: opts.body ? JSON.stringify(opts.body) : undefined,
    });
  } catch {
    throw new Error("Bağlantı yok. İnternetini kontrol edip tekrar dene.");   // err.status yok = sunucuya ulaşılamadı
  }
  if (!res.ok) {
    const text = await res.text();
    let msg = text, data = null;
    try { const j = JSON.parse(text); data = j; msg = typeof j === "string" ? j : j.error || j.title || text; } catch { /* düz metin */ }
    if (res.status === 429 && !data?.error) msg = "Çok fazla deneme. Bir dakika sonra tekrar dene.";
    const e = new Error(msg || "Bir hata oluştu");
    e.status = res.status;
    e.data = data;
    if (res.status === 401 && token && !opts.noAuthReset) signedOut();
    if (res.status === 403 && /askıya/i.test(msg)) { e.banned = true; if (token && !opts.noAuthReset) onBanned(msg); }
    throw e;
  }
  return res.status === 204 ? null : res.json();
}

function saveSession(r) {
  token = r.token;
  localStorage.setItem(TOKEN_KEY, token);
  localStorage.removeItem(LEGACY_KEY);
  if (r.recoveryCode) localStorage.setItem(CODE_KEY, r.recoveryCode);
  player = r.player;
}

// Anahtar geçersizse (başka cihazdan çıkış vb.) giriş ekranına dön
function signedOut(msg) {
  token = null;
  player = null;
  localStorage.removeItem(TOKEN_KEY);
  Push.forget();   // seçim hesaba aittir
  stopGame?.();
  setTheme(0);
  showLoginForm("start");
  show("login");
  if (msg) toast(msg, 3000);
}

// Hesap yönetici tarafından askıya alındıysa (KEL-59): anahtar silinmez, askı kalkınca oyuncu kaldığı yerden devam eder
function onBanned(msg) {
  player = null;
  stopGame?.();
  setTheme(0);
  showLoginForm("start");
  show("login");
  toast("⛔ " + msg, 6000);
}

// Panelden değiştirilen ipucu fiyatları/süreleri ve duyuru (KEL-60)
async function loadConfig() {
  try {
    const c = await api("/config", { noAuthReset: true });
    RECALL_BONUS = c.recallBonus ?? RECALL_BONUS;
    HINT_MEANING_COST = c.hintMeaningCost; HINT_LETTER_COST = c.hintLetterCost;
    AUTO_HINT_FIRST = c.autoHintSeconds * 1000; AUTO_HINT_REPEAT = c.autoHintRepeatSeconds * 1000;
    const m = document.querySelector("#btn-meaning small"), l = document.querySelector("#btn-letter small");
    if (m) m.textContent = "🪙" + HINT_MEANING_COST;
    if (l) l.textContent = "🪙" + HINT_LETTER_COST;
    if (c.kinds) KIND_EVERY = c.kinds;
    showAnnouncement(c.announcement);
    Ads.init(c.ads);
  } catch { /* varsayılanlarla devam */ }
}
function showAnnouncement(text) {
  document.getElementById("announce")?.remove();
  text = (text || "").trim();
  if (!text || localStorage.getItem("ko-announce-closed") === text) return;
  const bar = el("div", "announce");
  bar.id = "announce";
  bar.setAttribute("role", "status");
  bar.append(el("span", "", "📢 " + text));
  const x = el("button", "announce-x", "✕");
  x.setAttribute("aria-label", "Kapat");
  x.addEventListener("click", () => { localStorage.setItem("ko-announce-closed", text); bar.remove(); });
  bar.append(x);
  document.body.prepend(bar);
}

// ---------------- Ekranlar ----------------
function show(screen) {
  document.querySelectorAll(".screen").forEach((s) => s.classList.remove("active"));
  $("screen-" + screen).classList.add("active");
  window.scrollTo(0, 0);
}

function toast(msg, ms = 2200) {
  const t = $("toast");
  t.textContent = msg;
  t.classList.remove("hidden");
  clearTimeout(toast._t);
  toast._t = setTimeout(() => t.classList.add("hidden"), ms);
}

function bump(id) {
  const p = $(id).parentElement;
  p.classList.remove("bump");
  void p.offsetWidth;
  p.classList.add("bump");
}

function setTheme(i) {
  document.body.className = "theme-" + i;
  applyLook();
}
// KEL-84: dükkândan seçilen karo takımı ve arka plan (renkleri game.css'te)
function applyLook() {
  document.body.dataset.tiles = player?.tileSkin || "";
  document.body.dataset.bg = player?.background || "";
}

// ---------------- Giriş ----------------
// KEL-74: giriş ekranında skor tablosu yok; diğer oyuncuların adı ve puanı sadece giriş yapınca görünür.

// ---------------- Skor tablosu (KEL-46) ----------------
let lbPeriod = "all";
const MEDALS = ["🥇", "🥈", "🥉"];
// Sıralamalarda profil simgesi: seçmeyen oyuncuda haritadaki gibi 👋
function nameWithAvatar(cls, avatar, name) {
  const box = el("span", cls), icon = el("span", "row-avatar", avatar || "👋");
  icon.setAttribute("aria-hidden", "true");
  box.append(icon, el("span", "row-name", name));
  return box;
}
function lbRow(r, mine) {
  const li = el("li", "lb-row" + (mine ? " mine" : ""));
  li.append(
    el("span", "lb-rank", r.rank == null ? "–" : r.rank <= 3 ? MEDALS[r.rank - 1] : String(r.rank)),
    nameWithAvatar("lb-name", r.avatar, r.name),
    el("span", "cefr-badge " + r.cefr.toLowerCase(), r.cefr),
    el("span", "lb-level", "Bölüm " + r.level),
    el("b", "lb-score", r.score.toLocaleString("tr-TR") + " ⭐"),
  );
  return li;
}
async function renderLeaderboard() {
  const list = $("lb-list"), meBar = $("lb-me");
  list.replaceChildren(el("li", "empty", "Yükleniyor…"));
  meBar.classList.add("hidden");
  try {
    const [rows, me] = await Promise.all([
      api(`/leaderboard?period=${lbPeriod}&take=50`),
      player ? api(`/leaderboard/me?period=${lbPeriod}`).catch(() => null) : null,
    ]);
    list.replaceChildren();
    if (!rows.length) list.append(el("li", "empty", lbPeriod === "week" ? "Bu hafta henüz kimse puan almadı. İlk sen ol! 🚀" : "Henüz kimse yok."));
    const myName = player?.name;
    rows.forEach((r) => list.append(lbRow(r, r.name === myName)));
    // Kendi sıram listede yoksa altta sabit satır
    if (me && !rows.some((r) => r.name === myName)) {
      meBar.replaceChildren(...lbRow(me, true).childNodes);
      meBar.prepend(el("span", "lb-you", "Sen"));
      if (me.rank == null) meBar.querySelector(".lb-score").textContent = player.isGuest ? "Görünmek için 👤 Hesabım'da isim seç" : lbPeriod === "week" ? "Bu hafta puanın yok" : "Henüz puanın yok";
      meBar.classList.remove("hidden");
    }
  } catch (err) {
    if (err.status === 401) { show("login"); return; }   // oturum yok ya da doldu: sessizce girişe dön
    list.replaceChildren(el("li", "empty", "Skor tablosu yüklenemedi: " + err.message));
  }
}
function openLeaderboard() {
  show("lb");
  renderLeaderboard();
}
$("btn-lb").addEventListener("click", () => openLeaderboard());
$("btn-lb-back").addEventListener("click", () => (!player ? show("login") : openMap()));
document.querySelectorAll("#lb-period .chip").forEach((c) => c.addEventListener("click", () => {
  lbPeriod = c.dataset.p;
  document.querySelectorAll("#lb-period .chip").forEach((x) => {
    x.classList.toggle("active", x === c);
    x.setAttribute("aria-selected", x === c);
  });
  renderLeaderboard();
}));

function showLoginForm(which) {
  $("start-card").classList.toggle("hidden", which !== "start");
  $("login-form").classList.toggle("hidden", which !== "new");
  $("recover-form").classList.toggle("hidden", which !== "recover");
}
$("btn-show-recover").addEventListener("click", () => {
  showLoginForm("recover");
  // Bu cihazda önceki hesabın kodu duruyorsa yazılı gelsin
  if (!$("recover-code").value) $("recover-code").value = localStorage.getItem(CODE_KEY) || localStorage.getItem(OLD_CODE_KEY) || "";
  $("recover-code").focus();
});
$("btn-show-name").addEventListener("click", () => { showLoginForm("new"); $("name").focus(); });
document.querySelectorAll("[data-start]").forEach((b) => b.addEventListener("click", () => showLoginForm("start")));

// ---------------- Hemen oyna ve isim seçme (KEL-78) ----------------
const OLD_CODE_KEY = "ko-recovery-old", NAME_ASKED_KEY = "ko-name-asked";
const ASK_NAME_FROM = 3, ASK_NAME_AGAIN = 5;   // 3. bölümden sonra sorulur, "Sonra" denirse 5 bölümde bir
async function startGuest() {
  const r = await api("/players/guest", { method: "POST" });
  const old = localStorage.getItem(CODE_KEY);   // oturumu kapanmış eski hesabın kodu kaybolmasın
  if (old) localStorage.setItem(OLD_CODE_KEY, old);
  localStorage.removeItem(CODE_KEY);
  localStorage.removeItem(NAME_ASKED_KEY);
  saveSession(r);
}
$("btn-guest").addEventListener("click", async (e) => {
  const btn = e.currentTarget;
  btn.disabled = true;
  try {
    await startGuest();
    await enterGame(async () => { if (!(await startLevel(1))) openMap(); });
  } catch (err) { toast(err.message || "Oyun başlatılamadı", 3500); }
  finally { btn.disabled = false; }
});

// Dolu isim için boş öneriler: dokununca kutuya yazılır
function showSuggestions(box, input, names) {
  box.replaceChildren(...(names || []).map((n) => {
    const b = el("button", null, n);
    b.type = "button";
    b.addEventListener("click", () => { input.value = n; box.classList.add("hidden"); });
    return b;
  }));
  box.classList.toggle("hidden", !names?.length);
}

// Adı kaydeder; hesabın kurtarma kodu yoksa oluşturur ve döner
async function saveName(name) {
  player = await api("/players/me/name", { method: "PUT", body: { name } });
  if (localStorage.getItem(CODE_KEY)) return null;
  try {
    const r = await api("/players/me/recovery", { method: "POST" });
    localStorage.setItem(CODE_KEY, r.recoveryCode);
    return r.recoveryCode;
  } catch { return null; }   // ad kaydedildi; kod Hesabım sayfasından da oluşturulabilir
}

let afterName = null;
const NAME_TEXT = [$("nd-title").textContent, $("nd-text").textContent];
function askName(next) {
  const done = player ? player.unlockedLevel - 1 : 0;
  const last = +(localStorage.getItem(NAME_ASKED_KEY) || 0);
  if (!player?.isGuest || done < ASK_NAME_FROM || (last && done < last + ASK_NAME_AGAIN)) return next();
  localStorage.setItem(NAME_ASKED_KEY, done);
  openNameDialog(next, ...NAME_TEXT);
}
function openNameDialog(next, title, text) {
  $("nd-title").textContent = title;
  $("nd-text").textContent = text;
  afterName = next;
  $("install-prompt").classList.add("hidden");
  $("nd-err").classList.add("hidden");
  $("nd-suggest").classList.add("hidden");
  $("name-dialog").classList.remove("hidden");
  $("nd-name").focus();
}
function closeNameDialog(code) {
  $("name-dialog").classList.add("hidden");
  const next = afterName;
  afterName = null;
  if (code) showCodeDialog(code, next); else next?.();
}
$("btn-nd-later").addEventListener("click", () => closeNameDialog());
$("nd-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const btn = e.submitter; if (btn) btn.disabled = true;
  try {
    closeNameDialog(await saveName($("nd-name").value));
  } catch (err) {
    if (!player) { $("name-dialog").classList.add("hidden"); return; }   // oturum kapandı
    $("nd-err").textContent = err.message;
    $("nd-err").classList.remove("hidden");
    showSuggestions($("nd-suggest"), $("nd-name"), err.data?.suggestions);
  } finally { if (btn) btn.disabled = false; }
});

$("login-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const btn = e.submitter; if (btn) btn.disabled = true;
  try {
    const r = await api("/players", { method: "POST", body: { name: $("name").value } });
    saveSession(r);
    if (fromPuzzleLink || inviteCode) showCodeDialog(r.recoveryCode, () => enterGame(openMap));   // süre, kod kapatılınca başlasın
    else { openMap(); showCodeDialog(r.recoveryCode); }
  } catch (err) {
    toast(err.message || "Giriş yapılamadı", 3500);
    if (err.status === 409) $("name").select();
    showSuggestions($("login-suggest"), $("name"), err.data?.suggestions);
  } finally { if (btn) btn.disabled = false; }
});

$("recover-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const btn = e.submitter; if (btn) btn.disabled = true;
  const code = $("recover-code").value.trim().toUpperCase();
  try {
    const r = await api("/players/recover", { method: "POST", body: { code } });
    r.recoveryCode = code;
    saveSession(r);
    await enterGame(openMap);
    toast("👋 Tekrar hoş geldin, " + player.name + "!");
  } catch (err) {
    toast(err.message || "Kod kabul edilmedi", 3500);
  } finally { if (btn) btn.disabled = false; }
});

// ---------------- Kurtarma kodu penceresi ----------------
async function copyText(text, done = "📋 Kopyalandı") {
  try { await navigator.clipboard.writeText(text); toast(done); }
  catch { toast("Seçip kopyala: " + text, 6000); }
}
let afterCode = null;
function showCodeDialog(code, next = null) {
  if (!code) return;
  afterCode = next;
  $("code-dialog-code").textContent = code;
  $("code-dialog").classList.remove("hidden");
}
$("btn-code-copy").addEventListener("click", () => copyText($("code-dialog-code").textContent));
$("btn-code-ok").addEventListener("click", () => {
  $("code-dialog").classList.add("hidden");
  const next = afterCode;
  afterCode = null;
  next?.();
});

// ---------------- Hesabım ----------------
const fmtDate = (d) => d ? new Date(d.endsWith?.("Z") ? d : d + "Z").toLocaleDateString("tr-TR", { day: "numeric", month: "long", year: "numeric" }) : "–";

async function openAccount() {
  let a;
  try { a = await api("/players/me/account"); } catch (err) { if (err.status !== 401) toast(err.message); return; }
  player = a.player;
  $("acc-name").value = player.name;
  $("acc-guest").classList.toggle("hidden", !player.isGuest);
  $("acc-suggest").classList.add("hidden");
  $("acc-score").textContent = player.score;
  $("acc-coins").textContent = player.coins;
  $("acc-level").textContent = player.unlockedLevel;
  $("acc-stars").textContent = a.totalStars;
  $("acc-learned").textContent = player.learnedCount;
  $("acc-streak").textContent = a.streak;
  $("acc-best-streak").textContent = a.bestStreak;
  $("acc-quizzes").textContent = a.articleQuizzes;
  $("acc-hard").textContent = player.hardCount;
  const box = $("acc-cefr");
  box.replaceChildren();
  const max = Math.max(1, ...a.learned.map((x) => x.count));
  a.learned.forEach((x) => {
    const row = el("div", "row");
    const bar = el("div", "bar");
    const fill = el("i");
    fill.style.width = Math.round((x.count / max) * 100) + "%";
    bar.append(fill);
    row.append(el("span", null, x.cefr), bar, el("span", null, String(x.count)));
    box.append(row);
  });
  api("/players/me/worlds").then((d) => renderDtz(d.dtz)).catch(() => {});
  loadBadges();
  $("acc-dates").textContent = `Katılma: ${fmtDate(a.createdAt)} · Son oynama: ${fmtDate(a.lastPlayedAt)}` +
    (a.devices > 1 ? ` · ${a.devices} cihazda açık` : "");
  const code = localStorage.getItem(CODE_KEY);
  $("acc-code").textContent = code || "";
  $("btn-copy-code").classList.toggle("hidden", !code);
  $("btn-new-code").textContent = code ? "🔄 Yeni kod oluştur" : "🔑 Kurtarma kodu oluştur";
  show("account");
}

$("btn-account").addEventListener("click", openAccount);
$("btn-account-back").addEventListener("click", openMap);
$("btn-acc-dict").addEventListener("click", () => $("btn-dict").click());
$("btn-copy-code").addEventListener("click", () => copyText($("acc-code").textContent));

$("name-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  try {
    const code = await saveName($("acc-name").value);
    await openAccount();
    toast("✅ Adın güncellendi");
    showCodeDialog(code);
  } catch (err) {
    toast(err.message, 3500);
    showSuggestions($("acc-suggest"), $("acc-name"), err.data?.suggestions);
  }
});

$("btn-new-code").addEventListener("click", async () => {
  const had = !!localStorage.getItem(CODE_KEY);
  try {
    const r = await api("/players/me/recovery", { method: "POST" });
    localStorage.setItem(CODE_KEY, r.recoveryCode);
    await openAccount();
    showCodeDialog(r.recoveryCode);
    if (had) toast("Eski kod artık geçersiz.", 3000);
  } catch (err) { toast(err.message); }
});

$("btn-logout").addEventListener("click", () => {
  const code = localStorage.getItem(CODE_KEY);
  $("logout-code").textContent = code || "";
  $("logout-text").textContent = code
    ? "Kurtarma kodunu kaydettin mi? Kod olmadan bu hesaba tekrar giremezsin."
    : "Bu cihazda kayıtlı kurtarma kodun yok. Kodsuz çıkarsan bu hesaba bir daha giremezsin. Önce bu sayfadan bir kod oluştur.";
  $("logout-dialog").classList.remove("hidden");
});
$("btn-logout-cancel").addEventListener("click", () => $("logout-dialog").classList.add("hidden"));
$("btn-logout-ok").addEventListener("click", async () => {
  $("logout-dialog").classList.add("hidden");
  await Push.off();   // bu cihaza artık bu hesabın hatırlatması gelmesin
  try { await api("/players/me/logout", { method: "POST", noAuthReset: true }); } catch { /* yine de çık */ }
  localStorage.removeItem(CODE_KEY);
  signedOut("Çıkış yapıldı.");
});

// ---------------- Harita ----------------
function levelGrid(from, to) {
  const grid = el("div", "stage-grid");
  for (let n = from; n <= to; n++) {
    const b = el("button", "lvl");
    b.type = "button";
    const stars = player.stars[n] || 0;
    const kind = KINDS[kindOf(n)];
    if (kind) { b.classList.add("lvl-special"); b.title = kind.name; }
    if (n > player.unlockedLevel) {
      b.classList.add("locked");
      b.textContent = kind ? kind.icon : "🔒";
    } else {
      if (n === player.unlockedLevel) b.classList.add("lvl-current");
      const wrap = el("div");
      wrap.append(el("div", null, String(n)), el("small", null, "★".repeat(stars) + "☆".repeat(3 - stars)));
      b.append(wrap);
      if (kind) b.append(el("span", "lvl-kind", kind.icon));
      b.addEventListener("click", () => startLevel(n));
    }
    grid.append(b);
  }
  return grid;
}
const worldStars = (w) => { let s = 0; for (let n = w.from; n <= w.to; n++) s += player.stars[n] || 0; return s; };

// KEL-83: bulunulan dünya açık, bitenler tek satır (dokununca açılır), sıradaki kapalı bir resim
function renderWorlds() {
  const map = $("level-map");
  const level = player.unlockedLevel;
  const here = worldIndex(level);
  const parts = [];
  WORLDS.forEach((w, i) => {
    if (w.from > level) return;
    const block = el("details", "world" + (i === here ? " here" : ""));
    block.open = i === here;
    const head = el("summary");
    head.append(el("span", "world-icon", w.icon));
    const title = el("div");
    title.append(el("b", null, w.name), el("small", null, `${w.cefr} · Bölüm ${w.from}–${w.to}`));
    head.append(title, el("span", "world-state", i === here ? `${level - w.from}/${w.to - w.from + 1}` : `⭐ ${worldStars(w)}/${(w.to - w.from + 1) * 3}`));
    const chest = el("div", "chest-row hidden");
    chest.dataset.world = i;
    block.append(head);
    if (i === here) block.append(el("div", "world-art", w.art));
    block.append(el("p", "world-words"), chest, levelGrid(w.from, w.to));
    parts.push(block);
  });
  if (here < 0) {
    const block = el("div", "world here");
    block.append(el("h3", null, "♾️ Sonsuz"), levelGrid(LAST_WORLD_LEVEL + 1, level));
    parts.push(block);
  } else if (WORLDS[here + 1]) {
    const next = WORLDS[here + 1];
    const teaser = el("div", "world-next theme-" + (here + 1));
    const text = el("div");
    text.append(el("small", null, "Sıradaki dünya"), el("b", null, next.name), el("small", null, "🔒 Önce bu dünyayı bitir"));
    teaser.append(el("div", "world-art", next.art), text);
    parts.push(teaser);
    const rest = WORLDS.length - here - 2;
    if (rest > 0) parts.push(el("p", "world-rest", `… ve ${rest} dünya daha`));
  }
  map.replaceChildren(...parts);
}

function renderDtz(d) {
  const pct = d.total ? (d.known / d.total) * 100 : 0;
  const text = pct.toLocaleString("tr-TR", { maximumFractionDigits: pct < 10 ? 1 : 0 });
  document.querySelectorAll(".dtz").forEach((box) => {
    const bar = el("div", "bar"), fill = el("i");
    fill.style.width = Math.max(pct, d.known ? 1.5 : 0) + "%";
    bar.append(fill);
    const top = el("div", "dtz-top");
    top.append(el("b", null, "🎓 DTZ B1 kelimeleri"), el("b", null, `%${text}`));
    box.replaceChildren(top, bar, el("small", null, `${d.total.toLocaleString("tr-TR")} kelimenin ${d.known.toLocaleString("tr-TR")} tanesini zorlanmadan buldun`));
    box.classList.remove("hidden");
  });
}
function openMap() {
  if (celebrating()) setTimeout(celebrate, 400);
  else setTimeout(() => window.offerInstall?.("map"), 1200);
  const here = worldIndex(player.unlockedLevel);
  setTheme(here >= 0 ? here : (player.unlockedLevel - 1) % WORLDS.length);
  $("map-name").textContent = (player.avatar || "👋") + " " + player.name;
  setPill("map-score", player.score);
  setPill("map-coins", player.coins);
  $("learned-count").textContent = player.learnedCount + (player.hardCount ? ` · 🔁 ${player.hardCount}` : "");
  const nextKind = KINDS[kindOf(player.unlockedLevel)];
  $("btn-continue").textContent = `${nextKind ? nextKind.icon + " " : ""}Bölüm ${player.unlockedLevel} ▶`;
  loadDaily();
  Push.sync();
  loadPuzzle();
  loadFriendCount();
  loadDuelCard();
  loadWorlds();
  flushPending().finally(loadBadges);   // bekleyen bölüm sonucu da rozete sayılsın

  renderWorlds();
  show("map");
  const cur = $("level-map").querySelector(".lvl.lvl-current");
  if (cur) setTimeout(() => cur.scrollIntoView({ block: "center", inline: "nearest", behavior: "smooth" }), 50);
}

$("btn-continue").addEventListener("click", () => startLevel(player.unlockedLevel));
$("btn-back").addEventListener("click", () => {
  stopGame();
  hidePopup();
  if (G?.done && !G.finishing) G.offline = true;   // son kelimenin penceresindeyken çıkıldı: haritadaki gönderim devralsın
  openMap();
});

// ---------------- Günlük seri ve hedef (KEL-18) ----------------
const TIERS = {
  silver: { icon: "🥈", name: "Gümüş", text: (n) => `${n} bölüm` },
  gold: { icon: "🥇", name: "Altın", text: (n) => `Zorlandığın ${n} kelimeyi tekrar et` },
};
// Bölüm ya da bulmaca sonunda verilen kademe ödülleri ve hediye
function goalLines(d) {
  const lines = [];
  if (d.rewardGranted) lines.push(el("div", "goal-hit", `🥉 Bronz hedef tamam! +${d.rewardGranted} 🪙`));
  (d.tiers || []).filter((t) => t.granted).forEach((t) => lines.push(el("div", "goal-hit", `${TIERS[t.key].icon} ${TIERS[t.key].name} hedef tamam! +${t.granted} 🪙`)));
  if (d.giftShield) lines.push(el("div", "streak-up", "🎁 7 günlük seri hediyesi: ❄️ seri koruma"));
  return lines;
}
async function loadDaily() {
  try { renderDaily(await api("/players/me/daily")); } catch { $("daily-card").classList.add("hidden"); }
}
function renderDaily(d) {
  const card = $("daily-card");
  const st = $("daily-streak");
  st.replaceChildren();
  st.classList.toggle("cold", !d.streak);
  st.append(el("span", null, d.streak ? "🔥" : "❄️"), el("b", null, String(d.streak)), el("small", null, "gün seri"));
  if (d.shields) st.append(el("small", "shields", "❄️".repeat(d.shields)));
  st.title = `Art arda oynadığın gün sayısı · en uzun: ${d.bestStreak}`;
  // KEL-85: bronz (bölüm ya da kelime, hangisi yakınsa), gümüş ve altın kademe
  const byWords = d.words / d.goalWords > d.levels / d.goalLevels;
  const tiers = [
    { icon: "🥉", have: byWords ? d.words : d.levels, need: byWords ? d.goalWords : d.goalLevels,
      text: `${d.goalLevels} bölüm ya da ${d.goalWords} kelime`, reward: d.reward, claimed: d.claimed },
    ...(d.tiers || []).map((t) => ({ ...t, icon: TIERS[t.key].icon, text: TIERS[t.key].text(t.need) })),
  ];
  $("daily-tiers").replaceChildren(...tiers.map((t) => {
    const row = el("div", "daily-tier" + (t.claimed ? " done" : ""));
    const mid = el("div"), bar = el("div", "bar"), fill = el("i");
    fill.style.width = t.claimed ? "100%" : Math.min(100, Math.round((t.have / t.need) * 100)) + "%";
    bar.append(fill);
    mid.append(el("span", null, t.text), bar);
    row.append(el("b", null, t.icon), mid, el("span", "gain", t.claimed ? "✅" : `${t.reward} 🪙`));
    return row;
  }));
  const all = tiers.every((t) => t.claimed);
  card.classList.toggle("done", all);
  $("daily-title").textContent = all ? "✅ Bugünün bütün hedefleri tamam!" : "🎯 Bugünün hedefleri";
  $("daily-reward").textContent = all ? "Yarın yine gel, serin devam etsin!" : d.streak ? "" : "Bugün oyna, seri başlasın!";
  card.classList.remove("hidden");
}
function renderDoneDaily(d) {
  const box = $("done-daily");
  box.replaceChildren();
  if (!d) { box.classList.add("hidden"); return; }
  box.append(...goalLines(d));
  if (d.shieldsUsed) box.append(el("div", "streak-up", `❄️ Seri koruma serini kurtardı (${d.shieldsUsed} gün)`));
  if (d.streakUp) box.append(el("div", "streak-up", d.streak > 1 ? `🔥 Seri: ${d.streak} gün!` : "🔥 Seri başladı: 1 gün"));
  if (!d.claimed) {
    box.append(el("div", "muted", `🥉 için ${d.goalLevels - d.levels} bölüm ya da ${d.goalWords - d.words} kelime kaldı (ödül ${d.reward} 🪙)`));
  } else {
    const t = (d.tiers || []).find((x) => !x.claimed);
    if (t) box.append(el("div", "muted", `${TIERS[t.key].icon} için ${t.need - t.have} ${t.key === "gold" ? "tekrar kelimesi" : "bölüm"} kaldı (ödül ${t.reward} 🪙)`));
  }
  box.classList.toggle("hidden", !box.childElementCount);
}

// ---------------- Seri kutlaması ve hatırlatma (KEL-85) ----------------
let milestone = null;   // gösterilmeyi bekleyen kutlama: sonuç ekranından çıkınca açılır
let afterMilestone = null;
const celebrating = () => !!milestone || worldDone !== null;
const MILESTONE_TEXT = {
  3: "Üç gün üst üste! Alışkanlık böyle başlar.",
  7: "Tam bir hafta! Kelimeler artık yerleşiyor.",
  14: "İki hafta, hiç ara yok. Harikasın!",
  30: "Bir ay boyunca her gün Almanca. Bu gerçekten büyük iş!",
};
function noteMilestone(d) {
  if (d?.milestone) milestone = { streak: d.streak, gift: d.giftShield };
}
async function celebrate(next) {
  const m = milestone;
  if (!m && worldDone !== null) { const i = worldDone; worldDone = null; return showWorldDone(i, next); }
  if (!m) return next?.();
  milestone = null;
  afterMilestone = next || null;
  $("install-prompt").classList.add("hidden");
  $("streak-title").textContent = `${m.streak} günlük seri!`;
  $("streak-text").textContent = MILESTONE_TEXT[m.streak] || "Böyle devam!";
  $("streak-gift").classList.toggle("hidden", !m.gift);
  const ask = await Push.canAsk("streak");
  $("streak-ask").classList.toggle("hidden", !ask);
  $("btn-streak-push").classList.toggle("hidden", !ask);
  $("btn-streak-ok").textContent = ask ? "Şimdi değil" : "Devam";
  $("streak-dialog").classList.remove("hidden");
  confetti();
  Sfx.levelUp();
}
function closeMilestone() {
  $("streak-dialog").classList.add("hidden");
  const next = afterMilestone;
  afterMilestone = null;
  celebrate(next);   // sırada dünya özeti olabilir
}
$("btn-streak-ok").addEventListener("click", closeMilestone);
$("btn-streak-push").addEventListener("click", async (e) => {
  e.currentTarget.disabled = true;
  const on = await Push.set("streak", true);
  $("btn-streak-push").disabled = false;
  if (on) toast("🔔 Tamam, serin biteceği akşam haber vereceğiz.", 3000);
  closeMilestone();
});

const Push = (() => {
  const supported = "serviceWorker" in navigator && "PushManager" in window && "Notification" in window;
  const ios = /iphone|ipad|ipod/i.test(navigator.userAgent) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
  // Bu cihazda açık olan türler (KEL-143): { streak, duels }. Eski kayıtta yoktur, eşitlemede sunucudan gelir.
  const KEY = "ko-push";
  const TEXT = {
    streak: { on: "🔔 Hatırlatma açık", off: "🔕 Hatırlatma kapalı", unavailable: "Hatırlatma şu an kapalı.", row: "set-push", hint: "Serin o gece bitecekse akşam bir bildirim" },
    duels: { on: "🔔 Düello bildirimleri açık", off: "🔕 Düello bildirimleri kapalı", unavailable: "Düello bildirimleri şu an kapalı.", row: "set-push-duel", hint: "Davet, sıra ve sonuç: günde en fazla 3 bildirim" },
  };
  let synced = false;
  const stored = () => { try { return JSON.parse(localStorage.getItem(KEY)); } catch { return null; } };
  const forget = () => { synced = false; localStorage.removeItem(KEY); };
  const send = async (sub, kinds) => localStorage.setItem(KEY, JSON.stringify(await api("/players/me/push", { method: "POST", body: { ...body(sub), ...kinds } })));
  /** Şu an gerçekten gelen türler. */
  async function active() {
    if (!supported || Notification.permission !== "granted" || !(await current())) return { streak: false, duels: false };
    return stored() || { streak: true, duels: false };
  }
  const canAsk = async (kind) => supported && Notification.permission !== "denied" && !(await active())[kind];
  const registration = () => navigator.serviceWorker.getRegistration();
  async function current() {
    if (!supported) return null;
    try { return (await (await registration())?.pushManager.getSubscription()) || null; } catch { return null; }
  }
  function body(sub) {
    const j = sub.toJSON();
    return { endpoint: sub.endpoint, p256dh: j.keys?.p256dh, auth: j.keys?.auth };
  }
  const bytes = (s) => Uint8Array.from(atob(s.replace(/-/g, "+").replace(/_/g, "/")), (c) => c.charCodeAt(0));

  /** İzin ister ve bu türü açar (diğeri değişmez); açıldıysa true. Dokunuşla çağrılmalı (iPhone başka türlü izin sormaz). */
  async function on(kind) {
    try {
      if ((await Notification.requestPermission()) !== "granted") {
        toast("Bildirim izni verilmedi. Tarayıcının site ayarlarından açabilirsin.", 4000);
        return false;
      }
      const before = await active();
      const info = await api("/players/me/push");
      if (!(kind === "duels" ? info.duels : info.enabled)) { toast(TEXT[kind].unavailable, 3000); return false; }
      const reg = await registration();
      if (!reg) throw new Error("no service worker");
      const options = { userVisibleOnly: true, applicationServerKey: bytes(info.publicKey) };
      let sub;
      try { sub = await reg.pushManager.subscribe(options); }
      catch (err) {
        if (err.name !== "InvalidStateError") throw err;   // eski bir sunucu anahtarıyla açılmış kayıt
        await (await reg.pushManager.getSubscription())?.unsubscribe();
        sub = await reg.pushManager.subscribe(options);
      }
      await send(sub, { ...before, [kind]: true });
      return true;
    } catch (err) {
      console.warn("Bildirim açılamadı", err);
      toast("Bu cihazda bildirim açılamadı.", 3000);
      return false;
    }
  }
  /** Bir türü açar ya da kapatır; ikisi de kapanınca adres silinir. */
  async function set(kind, value) {
    if (value) return on(kind);
    const kinds = { ...(await active()), [kind]: false }, sub = await current();
    if (!sub || (!kinds.streak && !kinds.duels)) { await off(); return true; }
    try { await send(sub, kinds); return true; }
    catch (err) { toast(err.message, 3000); return false; }
  }
  async function off() {
    forget();
    const sub = await current();
    if (!sub) return;
    try { await api("/players/me/push/off", { method: "POST", body: { endpoint: sub.endpoint }, noAuthReset: true }); } catch { /* adres artık çalışmayınca sunucu da siler */ }
    try { await sub.unsubscribe(); } catch { /* yok say */ }
  }
  /** Sunucu kaydı kaybolduysa ya da hesap değiştiyse yeniden bağla (açılışta bir kez, sormadan). */
  async function sync() {
    if (synced || !supported || Notification.permission !== "granted") return;
    synced = true;
    const sub = await current();
    if (sub) send(sub, stored()).catch(() => {});
  }
  async function renderSwitch() {
    const needsInstall = !supported && ios;   // iPhone'da sadece ana ekrandaki uygulamada çalışır
    const on = await active();
    for (const [kind, { row, hint }] of Object.entries(TEXT)) {
      $(row + "-row").classList.toggle("hidden", !supported && !needsInstall);
      $(row).disabled = !supported;
      $(row + "-text").textContent = needsInstall ? "iPhone'da önce oyunu ana ekrana ekle (📲 Yükle), sonra buradan aç" : hint;
      $(row).checked = on[kind];
    }
  }
  for (const [kind, text] of Object.entries(TEXT))
    $(text.row).addEventListener("change", async (e) => {
      const value = e.target.checked;
      for (const t of Object.values(TEXT)) $(t.row).disabled = true;   // iki tür aynı anda değişmesin
      if (await set(kind, value)) toast(value ? text.on : text.off, 2000);
      renderSwitch();
    });
  return { canAsk, set, off, forget, sync, renderSwitch };
})();

// ---------------- Yıldız sandıkları ve dükkân (KEL-84) ----------------
async function loadWorlds() {
  let data;
  try { data = await api("/players/me/worlds"); } catch { return; }   // satırlar gizli kalır
  if (!player) return;
  renderDtz(data.dtz);
  document.querySelectorAll("#level-map .chest-row").forEach((row) => {
    const w = WORLDS[row.dataset.world], c = data.worlds[row.dataset.world];
    const have = worldStars(w);
    if (c.words) row.parentElement.querySelector(".world-words").textContent = `📚 Bu konularda ${c.words} kelime öğrendin`;
    const bar = el("div", "bar"), fill = el("i");
    fill.style.width = Math.min(100, Math.round((have / c.need) * 100)) + "%";
    bar.append(fill);
    row.replaceChildren(el("span", null, `⭐ ${have}/${c.need}`), bar);
    if (c.opened) row.append(el("span", null, "✅ Sandık açıldı"));
    else if (have < c.need) row.append(el("span", null, "🎁"));
    else {
      row.append(chestButton(c.no, loadWorlds));
      row.parentElement.querySelector(".world-state").textContent = "🎁 Sandık";   // kapalı satırda da görünsün
    }
    row.classList.remove("hidden");
  });
}
function chestButton(no, after) {
  const b = el("button", "btn small primary", "🎁 Sandığı aç");
  b.type = "button";
  b.addEventListener("click", async () => {
    b.disabled = true;
    try {
      const r = await api(`/players/me/worlds/${no}/chest`, { method: "POST" });
      player = r.player;
      setPill("map-coins", player.coins);
      confetti();
      Sfx.levelUp();
      toast(`🎁 Sandıktan ${r.coins} altın çıktı!`, 3000);
    } catch (err) { toast(err.message, 3000); }
    after();
  });
  return b;
}

// ---------------- Rozetler (KEL-87) ----------------
let newBadges = [], newBadgeCoins = 0;   // kutlanmayı bekleyenler
let badgeTimer = 0;
function badgeTile(b) {
  const t = el("button", "badge" + (b.earned ? "" : " off"));
  t.type = "button";
  t.setAttribute("aria-label", `${b.name}: ${b.text}${b.earned ? ", kazanıldı" : `, ${b.have} / ${b.need}`}`);
  t.append(el("span", "badge-ico", b.icon), el("small", null, b.name));
  return t;
}
async function loadBadges() {
  let d;
  try { d = await api("/players/me/badges", { method: "POST" }); } catch { return; }   // rozet yüklenmese de oyun sürer
  if (!player) return;
  if (d.fresh.length) {
    newBadges.push(...d.badges.filter((b) => d.fresh.includes(b.id)));
    newBadgeCoins += d.coins;
    player.coins = d.total;
    setPill("map-coins", player.coins);
    $("acc-coins").textContent = player.coins;
  }
  const done = d.badges.filter((b) => b.earned).length;
  $("acc-badges-count").textContent = `${done} / ${d.badges.length}`;
  $("acc-badges").replaceChildren(...d.badges.map((b) => {
    const t = badgeTile(b);
    t.addEventListener("click", () => ($("badge-info").textContent = `${b.icon} ${b.text} ${b.earned ? "✅" : `(${b.have} / ${b.need})`}`));
    return t;
  }));
  const next = d.badges.filter((b) => !b.earned).sort((a, b) => b.have / b.need - a.have / a.need)[0];
  $("badge-next").classList.toggle("hidden", !next);
  if (next) {
    const bar = el("div", "bar"), fill = el("i");
    fill.style.width = (100 * next.have) / next.need + "%";
    bar.append(fill);
    $("badge-next").replaceChildren(el("b", null, `Sıradaki: ${next.icon} ${next.name}`), el("span", null, `${next.have} / ${next.need}`), bar, el("small", null, next.text));
  }
  $("acc-badges-box").classList.remove("hidden");
  showNewBadges();
}
// Başka bir pencere açıksa bekler; oyun sırasında araya girmez
function showNewBadges() {
  clearTimeout(badgeTimer);
  if (!newBadges.length) return;
  const calm = ["map", "account"].some((s) => $("screen-" + s).classList.contains("active"));
  if (!calm) return;   // haritaya dönünce yeniden denenir
  if (celebrating() || document.querySelector(".overlay:not(.hidden)")) { badgeTimer = setTimeout(showNewBadges, 800); return; }
  $("install-prompt").classList.add("hidden");
  $("badge-title").textContent = newBadges.length > 1 ? `${newBadges.length} yeni rozet kazandın!` : "Yeni rozet kazandın!";
  $("badge-new").replaceChildren(...newBadges.map((b) => { const t = badgeTile(b); t.append(el("small", "badge-text", b.text)); t.tabIndex = -1; return t; }));
  $("badge-coins").textContent = `+${newBadgeCoins} 🪙`;
  $("badge-coins").classList.toggle("hidden", !newBadgeCoins);
  $("btn-badge-list").classList.toggle("hidden", $("screen-account").classList.contains("active"));
  shownBadges = { list: newBadges, coins: newBadgeCoins };
  newBadges = []; newBadgeCoins = 0;
  $("badge-dialog").classList.remove("hidden");
  confetti();
  Sfx.levelUp();
}
// Bölüm yüklenirken açıldıysa oyunun üstünde kalmasın: haritaya dönünce yeniden çıkar
let shownBadges = null;
function postponeBadges() {
  if ($("badge-dialog").classList.contains("hidden")) return;
  $("badge-dialog").classList.add("hidden");
  newBadges = [...shownBadges.list, ...newBadges];
  newBadgeCoins += shownBadges.coins;
}
$("btn-badge-ok").addEventListener("click", () => $("badge-dialog").classList.add("hidden"));
$("btn-badge-list").addEventListener("click", () => { $("badge-dialog").classList.add("hidden"); openAccount().then(() => $("acc-badges-box").scrollIntoView({ block: "center" })); });

// Dünya bitti (son bölümü ilk kez bitirilince): özet ve sandık
let worldDone = null;
async function showWorldDone(i, next) {
  const w = WORLDS[i], after = WORLDS[i + 1];
  let c = null;
  try { c = (await api("/players/me/worlds")).worlds[i]; } catch { /* sayısız gösterilir */ }
  if (!player) return;
  $("install-prompt").classList.add("hidden");
  $("world-art").textContent = w.art;
  $("world-title").textContent = `“${w.name}” bitti!`;
  $("world-text").textContent = c ? `Bu konularda ${c.words} kelime öğrendin.` : "Bu dünyanın bütün bölümlerini tamamladın.";
  const box = $("world-chest");
  const have = worldStars(w);
  const redraw = (opened) => box.replaceChildren(...(!c ? [] : opened ? [el("p", null, "✅ Sandık açıldı")]
    : have >= c.need ? [chestButton(c.no, () => redraw(true))]
    : [el("p", null, `🎁 Sandık için ${c.need - have} yıldız daha topla (⭐ ${have}/${c.need}). Eksik yıldızlı bölümleri haritadan tekrar oynayabilirsin.`)]));
  redraw(c?.opened);
  $("world-nexttext").textContent = after ? `Sıradaki dünya: ${after.icon} ${after.name}` : "Bütün dünyaları bitirdin! Oyun sonsuz bölümlerle sürüyor. 🏆";
  $("world-dialog").classList.remove("hidden");
  $("btn-world-ok").onclick = () => { $("world-dialog").classList.add("hidden"); celebrate(next); };
  confetti();
  Sfx.levelUp();
}

const SHOP_GROUPS = [
  { type: "shield", title: "Seri koruma", text: "Bir gün oynamazsan serin bozulmaz. Kendiliğinden kullanılır." },
  { type: "tiles", title: "Karo takımları" },
  { type: "bg", title: "Arka planlar" },
  { type: "avatar", title: "Profil simgeleri", text: "Adının yanında ve skor tablosunda görünür." },
];
async function openShop() {
  try { renderShop(await api("/players/me/shop")); show("shop"); }
  catch (err) { if (player) toast(err.message, 3000); }
}
function renderShop(s) {
  setPill("shop-coins", s.coins);
  $("shop-list").replaceChildren(...SHOP_GROUPS.map((g) => {
    const box = el("section", "shop-group");
    box.append(el("h3", null, g.title));
    if (g.text) box.append(el("p", null, g.text));
    const grid = el("div", "shop-grid");
    const items = s.items.filter((i) => i.type === g.type);
    if (g.type !== "shield") grid.append(shopCard({ type: g.type, name: "Klasik", icon: { tiles: "🔤", bg: "🎨", avatar: "👋" }[g.type], owned: true, active: !items.some((i) => i.active) }, s));
    items.forEach((i) => grid.append(shopCard(i, s)));
    box.append(grid);
    return box;
  }));
}
function shopCard(i, s) {
  const card = el("div", "shop-card" + (i.active ? " active" : ""));
  const pic = el("div", "shop-pic", i.type === "tiles" || i.type === "bg" ? "" : i.icon);
  // Karo ve arka plan alınmadan görünsün: önizleme oyundaki stille çizilir
  if (i.type === "tiles") { pic.dataset.tiles = i.id || ""; ["A", "ß"].forEach((c) => pic.append(el("span", "tile sample", c))); }
  if (i.type === "bg") { pic.classList.add("shop-bg"); if (i.id) pic.dataset.bg = i.id; }
  card.append(pic, el("b", null, i.name));

  const b = el("button", "btn small", "");
  b.type = "button";
  const shield = i.type === "shield";
  if (shield) card.append(el("small", null, `Sende: ${s.shields}/${s.maxShields}`));
  const full = shield && s.shields >= s.maxShields;
  if (i.owned) {
    b.textContent = i.active ? "✓ Seçili" : "Kullan";
    b.disabled = i.active;
    b.addEventListener("click", () => shopCall("use", { itemId: i.id || null, type: i.type }, b));
  } else {
    const missing = i.price - s.coins;
    b.textContent = full ? "Dolu" : `${i.price} 🪙`;
    b.disabled = full || missing > 0;
    if (!b.disabled) b.classList.add("primary");
    else if (!full) card.append(el("small", null, `${missing} 🪙 daha`));
    // Yanlış dokunuş altın harcamasın: ilk dokunuş sorar, ikincisi alır
    b.addEventListener("click", () => {
      if (b.dataset.sure) return shopCall("buy", { itemId: i.id }, b);
      b.dataset.sure = "1";
      b.textContent = "Alınsın mı?";
      setTimeout(() => { delete b.dataset.sure; if (!b.disabled) b.textContent = `${i.price} 🪙`; }, 3000);
    });
  }
  card.append(b);
  return card;
}
async function shopCall(action, body, btn) {
  btn.disabled = true;
  try {
    player = await api("/players/me/shop/" + action, { method: "POST", body });
    applyLook();
    if (action === "buy") { Sfx.coin(); toast("🛍️ Senin oldu!", 1800); }
  } catch (err) { toast(err.message, 3000); }
  if (player) openShop();
}
$("btn-shop").addEventListener("click", openShop);
$("btn-shop-back").addEventListener("click", openMap);

// Bölüm sonu: hangi yıldız neden geldi ya da gelmedi
const MAX_WRONG_FOR_STAR = 2;   // sunucuda ScoreCalculator.MaxWrongForStar
function starRules(r) {
  const row = (ok, text) => el("li", ok ? "ok" : "", (ok ? "⭐ " : "☆ ") + text);
  return [
    row(true, "Bölümü bitirdin"),
    row(!r.hintsUsed, r.hintsUsed ? `İpucu satın almadan bitir (${r.hintsUsed} aldın)` : "İpucu satın almadın"),
    row(r.wrongTries <= MAX_WRONG_FOR_STAR, r.wrongTries <= MAX_WRONG_FOR_STAR ? "En fazla 2 yanlış deneme" : `En fazla 2 yanlış denemeyle bitir (${r.wrongTries} yaptın)`),
  ];
}

// ---------------- Günün bulmacası (KEL-86) ----------------
// Herkese aynı 5 kelime, günde tek deneme. Süre başlayınca durmaz: yarıda çıkan aynı bulmacaya geçen süreyle döner.
const PUZZLE_PATH = "/gunluk", PUZZLE_KEY = "ko-puzzle-pending";
let puzzle = null;   // /api/daily-puzzle cevabı

const clock = (ms) => `${Math.floor(ms / 60000)}:${String(Math.floor(ms / 1000) % 60).padStart(2, "0")}`;
const ARTICLE_SQUARES = { der: "🟦", die: "🟥", das: "🟩" };
// Kelimeleri açık etmez: sadece kaçını ipucusuz bulduğun, süre ve artikel renkleri
function puzzleText() {
  const r = puzzle.result;
  return `Wordfinde #${puzzle.no} · ${r.unaided}/${r.total} · ${clock(r.durationMs)}\n${r.articles.map((a) => ARTICLE_SQUARES[a] || "⬜").join("")}\n${location.origin}${PUZZLE_PATH}`;
}
async function sharePuzzle() {
  if (!puzzle?.result) return;
  const text = puzzleText();
  let ok = false;
  if (navigator.share) {
    try { await navigator.share({ text }); ok = true; }
    catch (err) { if (err.name === "AbortError") return; }   // oyuncu menüyü kapattı
  }
  if (!ok) await copyText(text, "Sonuç kopyalandı, grubuna yapıştır 📋");
  api("/daily-puzzle/share", { method: "POST" }).catch(() => {});
}

const readPuzzlePending = () => { try { return JSON.parse(localStorage.getItem(PUZZLE_KEY)); } catch { return null; } };
async function sendPuzzle() {
  const entry = readPuzzlePending();
  if (!entry || entry.playerId !== player?.id) return {};
  try {
    const r = await api("/daily-puzzle/complete", { method: "POST", body: entry.body });
    localStorage.removeItem(PUZZLE_KEY);
    player = r.player;
    return { r };
  } catch (err) {
    if (err.status === 400 || err.status === 409) { localStorage.removeItem(PUZZLE_KEY); return { rejected: err.message }; }
    return { offline: true };
  }
}

async function loadPuzzle() {
  const card = $("puzzle-card");
  try {
    const late = await sendPuzzle();   // bağlantı koptuğu için bekleyen sonuç
    if (late.r) { toast("✅ Günün bulmacası kaydedildi", 2600); setPill("map-score", player.score); setPill("map-coins", player.coins); }
    puzzle = await api("/daily-puzzle");
  } catch { card.classList.add("hidden"); return; }
  const { state, result: r } = puzzle;
  $("puzzle-title").textContent = `📅 Günün bulmacası #${puzzle.no}`;
  const h = Math.floor(puzzle.secondsLeft / 3600), m = Math.floor(puzzle.secondsLeft / 60) % 60;
  $("puzzle-text").textContent = state === "done"
    ? `${r.unaided}/${r.total} · ${clock(r.durationMs)} · Yenisi ${h ? h + " sa " : ""}${m} dk sonra`
    : state === "started" ? "Başladın, süre işliyor. Bitir!"
    : "Bugün herkese aynı 5 kelime" + (puzzle.finishers ? ` · ${puzzle.finishers} kişi çözdü` : "");
  $("btn-puzzle").textContent = state === "done" ? "Sonuç" : state === "started" ? "Devam ▶" : "Oyna ▶";
  card.classList.toggle("done", state === "done");
  card.classList.remove("hidden");
}
$("btn-puzzle").addEventListener("click", () => (puzzle?.state === "done" ? showPuzzleDone() : startPuzzle()));

async function startPuzzle() {
  let data;
  try {
    await sendPuzzle();
    data = await api("/daily-puzzle/start", { method: "POST" });
  } catch (err) {
    if (err.data?.done) {   // bugün zaten çözülmüş (başka cihaz ya da bağlantıya ikinci kez dokunma)
      puzzle = await api("/daily-puzzle").catch(() => null);
      openMap();
      if (puzzle?.result) showPuzzleDone();
      return true;
    }
    toast(err.message || "Bulmaca açılamadı", 3000);
    return false;
  }
  data.sessionId = "puzzle";   // ipucu alınca sunucu bulmacaya yazar
  beginGame(data, 0);
  G.puzzleStart = Date.now() - data.elapsedMs;
  $("g-stage").textContent = "⏱️ " + clock(data.elapsedMs);
  return true;
}

async function finishPuzzle() {
  const g = G;
  localStorage.setItem(PUZZLE_KEY, JSON.stringify({
    playerId: player.id,
    body: { date: g.data.date, durationMs: Date.now() - g.puzzleStart,
            results: g.words.map((w) => ({ wordId: w.id, hinted: w.hinted, seconds: w.seconds })) },
  }));
  const res = await sendPuzzle();
  const wait = (g.introUntil || 0) - Date.now();
  if (wait > 0) await new Promise((ok) => setTimeout(ok, wait));
  $("level-done").classList.add("hidden");
  if (G !== g || !player) return;
  if (res.r) {
    puzzle = await api("/daily-puzzle").catch(() => null);
    if (!puzzle?.result) puzzle = { no: g.data.no, result: res.r.result };
    showPuzzleDone(res.r);
    confetti();
    Sfx.levelUp();
    return;
  }
  openMap();
  toast(res.rejected ? "Bulmaca kaydedilemedi: " + res.rejected : "📡 Bağlantı yok. Sonucun saklandı, internet gelince kaydedilir.", 5000);
}

// r: az önce biten bulmacanın ödülleri; haritadan açılınca yok
async function showPuzzleDone(r) {
  const res = puzzle.result;
  $("pz-title").textContent = `Günün bulmacası #${puzzle.no}`;
  $("pz-big").textContent = `${res.unaided}/${res.total} · ${clock(res.durationMs)}`;
  $("pz-note").textContent = res.unaided === res.total ? "Hepsini ipucusuz buldun! 💪" : `${res.unaided} kelimeyi ipucusuz buldun`;
  $("pz-squares").replaceChildren(...res.articles.map((a) => el("span", a || "O")));
  const gain = $("pz-gain");
  gain.replaceChildren();
  if (r?.coins || r?.points) gain.append(el("div", null, `+${r.points} ⭐  +${r.coins} 🪙`));
  if (r?.daily?.shieldsUsed) gain.append(el("div", "streak-up", "❄️ Seri koruma serini kurtardı"));
  if (r?.daily?.streakUp) gain.append(el("div", "streak-up", `🔥 Seri: ${r.daily.streak} gün`));
  if (r?.daily) { gain.append(...goalLines(r.daily)); noteMilestone(r.daily); }
  gain.classList.toggle("hidden", !gain.childElementCount);
  $("pz-words").replaceChildren(...res.words.map((w) => {
    const li = el("li"), de = el("span");
    if (w.article) de.append(el("b", "art " + w.article, w.article + " "));
    de.append(el("b", null, w.german));
    li.append(de, el("span", "tr", w.turkish));
    li.addEventListener("click", () => speak(w));
    return li;
  }));
  $("btn-pz-level").textContent = `Bölüm ${player.unlockedLevel} ▶`;
  $("puzzle-done").classList.remove("hidden");
  document.querySelector("#puzzle-done .card").scrollTop = 0;

  const list = $("pz-ranking");
  list.replaceChildren(el("li", "muted", "Yükleniyor…"));
  try {
    const rows = await api("/daily-puzzle/ranking");
    list.replaceChildren(...rows.map((x) => pzRow(x.rank, x.avatar, x.name, x.unaided, x.durationMs, x.me)));
    if (!rows.some((x) => x.me)) {
      if (player.isGuest) list.append(el("li", "muted", "Sıralamada görünmek için 👤 Hesabım'da adını seç."));
      else if (rows.length) list.append(pzRow(res.rank, player.avatar, player.name, res.unaided, res.durationMs, true));
    }
  } catch { list.replaceChildren(el("li", "muted", "Sıralama yüklenemedi.")); }
}
function pzRow(rank, avatar, name, unaided, ms, mine) {
  const li = el("li", mine ? "mine" : "");
  li.append(el("span", "pz-rank", MEDALS[rank - 1] || String(rank)), nameWithAvatar("pz-name", avatar, name), el("b", null, `${unaided}/5 · ${clock(ms)}`));
  return li;
}
$("btn-pz-share").addEventListener("click", sharePuzzle);
$("btn-pz-map").addEventListener("click", () => { $("puzzle-done").classList.add("hidden"); openMap(); });
$("btn-pz-level").addEventListener("click", () => { $("puzzle-done").classList.add("hidden"); askName(() => goLevel(player.unlockedLevel)); });

// Paylaşılan bağlantı (/gunluk): oturum varsa bulmaca hemen açılır, yoksa giriş ekranındaki düğme misafir olarak başlatır
let fromPuzzleLink = location.pathname === PUZZLE_PATH;
if (fromPuzzleLink) {
  $("btn-guest").textContent = "📅 Günün bulmacasını oyna ▶";
  document.querySelector("#start-card .login-hint").textContent = "Kayıt gerekmez. Bugün herkese aynı 5 kelime.";
}
// Oturum açıldıktan sonra gidilecek yer; bağlantı bir kez kullanılır
async function enterGame(otherwise) {
  if (inviteCode) return showInvite(otherwise);   // KEL-140
  if (!fromPuzzleLink) return otherwise();
  fromPuzzleLink = false;
  history.replaceState(null, "", "/");
  $("btn-guest").textContent = "Hemen oyna ▶";
  if (!(await startPuzzle())) otherwise();
}

// ---------------- Arkadaşlar ve davet (KEL-139, KEL-140) ----------------
const personRow = (f, sub, ...buttons) => {
  const li = el("li", "friend-row"), info = el("div", "friend-info");
  info.append(nameWithAvatar("friend-name", f.avatar, f.name));
  if (sub) info.append(el("small", null, sub));
  li.append(info, ...buttons);
  return li;
};
function smallBtn(text, cls, label, onClick) {
  const b = el("button", "btn small " + cls, text);
  b.type = "button";
  b.setAttribute("aria-label", label);
  b.addEventListener("click", onClick);
  return b;
}

let friends = null;   // /api/friends cevabı
async function openFriends() {
  if (await loadFriends()) show("friends");
}
async function loadFriends() {
  try { [friends, duels] = await Promise.all([api("/friends"), api("/duels")]); }
  catch (err) { if (player) toast(err.message, 3000); return false; }
  const { list, inviteCoins } = friends;
  $("friend-code").textContent = list.code;
  $("invite-note").textContent = inviteCoins ? `Arkadaşın 3. bölümü bitirince ikiniz de ${inviteCoins} 🪙 kazanırsınız.` : "";
  const group = (title, rows) => {
    const box = el("section", "friend-group"), ul = el("ul");
    ul.append(...rows);
    box.append(el("h3", null, title), ul);
    return box;
  };
  const boxes = [];
  if (list.incoming.length) boxes.push(group("📩 Seni eklemek isteyenler", list.incoming.map((f) => personRow(f, null,
    smallBtn("Kabul", "primary", `${f.name}: isteği kabul et`, (e) => friendAction(f, "accept", e.currentTarget, `🎉 ${f.name} artık arkadaşın`)),
    smallBtn("✕", "", `${f.name}: isteği reddet`, () => askFriend(f, "İsteği reddet", `${f.name} arkadaşın olmak istiyor. Reddettiğin ona söylenmez.`))))));
  boxes.push(group(`Arkadaşların (${list.friends.length})`, list.friends.length
    ? list.friends.map((f) => personRow(f, duelText(duelWith(f.id)) || `Bölüm ${f.level}` + (f.streak ? ` · 🔥 ${f.streak} gün` : ""),
        duelButton(f, duelWith(f.id)),
        duelWith(f.id)?.state === "invited" ? smallBtn("✕", "", `${f.name}: düello davetini reddet`, () => declineDuel(duelWith(f.id))) : smallBtn("⋯", "", `${f.name}: seçenekler`, () => askFriend(f, "Arkadaşlıktan çıkar", "Çıkarırsan birbirinizin listesinden silinirsiniz. Engellersen sana yeniden istek de gönderemez."))))
    : [el("li", "empty", "Henüz arkadaşın yok. İlk daveti gönder! 👆")]));
  const links = duels.filter((d) => d.token);
  if (links.length) boxes.push(group("⚔️ Rakip bekleyen davetlerin", links.map((d) => personRow({ name: "Bağlantıyla düello", avatar: "⚔️" }, `${d.hoursLeft} saat açık`,
    smallBtn("📤 Gönder", "primary", "Düello davetini gönder", () => shareDuel(d.token)),
    ...(d.state === "inviting" ? [smallBtn("✕", "", "Düello davetini geri al", () => declineDuel(d))] : [])))));
  if (list.outgoing.length) boxes.push(group("⏳ Cevap bekleyenler", list.outgoing.map((f) => personRow(f, "Henüz cevap vermedi",
    smallBtn("Geri al", "", `${f.name}: isteği geri al`, (e) => friendAction(f, "remove", e.currentTarget))))));
  if (list.blocked.length) boxes.push(group("🚫 Engellediklerin", list.blocked.map((f) => personRow(f, null,
    smallBtn("Engeli kaldır", "", `${f.name}: engeli kaldır`, (e) => friendAction(f, "unblock", e.currentTarget))))));
  $("friend-lists").replaceChildren(...boxes);
  return true;
}
async function friendAction(f, action, btn, done) {
  btn.disabled = true;
  try { await api(`/friends/${f.id}/${action}`, { method: "POST" }); if (done) toast(done, 2600); }
  catch (err) { if (!player) return; toast(err.message, 3000); }
  await loadFriends();
  btn.disabled = false;
}
function openFriendDialog(title, text, okText, onOk, onBlock) {
  $("fd-title").textContent = title;
  $("fd-text").textContent = text;
  $("btn-fd-ok").textContent = okText;
  $("btn-fd-block").classList.toggle("hidden", !onBlock);
  const close = (then) => async (e) => { const b = e.currentTarget; await then?.(b); $("friend-dialog").classList.add("hidden"); };
  $("btn-fd-ok").onclick = close(onOk);
  $("btn-fd-block").onclick = close(onBlock);
  $("btn-fd-cancel").onclick = close();
  $("friend-dialog").classList.remove("hidden");
}
const askFriend = (f, okText, text) => openFriendDialog(f.name, text, okText,
  (b) => friendAction(f, "remove", b), (b) => friendAction(f, "block", b, `🚫 ${f.name} engellendi`));

async function loadFriendCount() {
  const dot = $("friends-count");
  try {
    const { incoming } = await api("/friends/count");
    dot.textContent = incoming;
    dot.classList.toggle("hidden", !incoming);
  } catch { dot.classList.add("hidden"); }
}

const shareInvite = () => shareText(`Benimle Almanca kelime öğren! 🇩🇪 Kayıt gerekmez:\n${location.origin}${friends.list.invitePath}`);
async function shareText(text) {
  if (navigator.share) {
    try { await navigator.share({ text }); return; }
    catch (err) { if (err.name === "AbortError") return; }   // vazgeçti
  }
  copyText(text, "📋 Davet kopyalandı, arkadaşına gönder");
}
$("btn-friends").addEventListener("click", openFriends);
$("btn-friends-back").addEventListener("click", () => openMap());
// Misafirin adı "Oyuncu4821": arkadaşı onu tanısın diye önce isim sorulur
const withName = (then, saved) => (player.isGuest
  ? openNameDialog(() => { if (!player.isGuest && saved) toast(saved, 3000); else then(); }, "👋 Adın ne?", "Arkadaşın davetin kimden geldiğini bilsin diye bir isim seç.")
  : then());
$("btn-invite").addEventListener("click", () => withName(shareInvite, "Şimdi davetini gönderebilirsin 📤"));   // paylaşma penceresi yeni bir dokunuş ister
$("btn-duel-link").addEventListener("click", () => withName(() => sendDuelInvite("/duels", {}), "Şimdi düello davetini gönderebilirsin ⚔️"));
$("btn-friend-copy").addEventListener("click", () => copyText($("friend-code").textContent));
$("btn-friend-renew").addEventListener("click", () => openFriendDialog("Kodun yenilensin mi?",
  "Eski kodun ve daha önce gönderdiğin davet bağlantıları artık çalışmaz. Arkadaşların listende kalır.", "🔄 Yenile", async () => {
    try { await api("/friends/code", { method: "POST" }); await loadFriends(); toast("🔄 Yeni kodun hazır"); }
    catch (err) { if (player) toast(err.message, 3000); }
  }));
$("friend-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const btn = e.submitter; if (btn) btn.disabled = true;
  $("friend-err").classList.add("hidden");
  try {
    const r = await api("/friends/request", { method: "POST", body: { code: $("friend-input").value } });
    $("friend-input").value = "";
    toast(r.status === "friends" ? `🎉 ${r.name} artık arkadaşın` : `📨 İstek gönderildi: ${r.name}`, 3000);
    await loadFriends();
  } catch (err) {
    if (!player) return;
    $("friend-err").textContent = err.message;
    $("friend-err").classList.remove("hidden");
  } finally { if (btn) btn.disabled = false; }
});

// Davet bağlantısı (/davet/KOD). Açılması hiçbir şey kaydetmez; hesap ve arkadaşlık "Kabul et" ile oluşur.
// İkinci parça varsa düello davetidir: kabul edilince düello başlar (KEL-142).
let [, inviteCode, inviteDuel] = location.pathname.match(/^\/davet\/([\w-]{1,20})(?:\/([\w-]{1,20}))?\/?$/i) || [null, null, null];
let invite = null, afterInvite = null;
async function showInvite(next) {
  if (!invite) {
    try { invite = await api("/friends/invite/" + encodeURIComponent(inviteCode), { noAuthReset: true }); }
    catch (err) { closeInvite(); toast(err.message, 4500); return next?.(); }
  }
  if (invite.relation === "self" || (invite.relation && !inviteDuel)) {   // kendi bağlantısı ya da zaten arkadaş
    toast(invite.relation === "self" ? "Bu senin davet bağlantın. Arkadaşına gönder 📤" : `👥 ${invite.name} zaten arkadaşın`, 3500);
    closeInvite();
    return next?.();
  }
  afterInvite = next;
  $("inv-avatar").textContent = invite.avatar || "👋";
  $("inv-title").textContent = inviteDuel ? `${invite.name} seni kelime düellosuna çağırıyor ⚔️` : `${invite.name} seni arkadaş olarak eklemek istiyor`;
  $("inv-text").textContent = (inviteDuel ? "Aynı 5 kelime, kim daha iyi hatırlar? " : "") + "Kabul edersen birbirinizin adını, bölümünü ve serisini görürsünüz.";
  $("inv-code").textContent = invite.code;
  $("inv-new").classList.toggle("hidden", !!player);
  $("btn-inv-yes").textContent = player && !inviteDuel ? "Kabul et ▶" : "Kabul et ve oyna ▶";
  $("invite-dialog").classList.remove("hidden");
}
function closeInvite() {
  inviteCode = inviteDuel = invite = null;
  $("invite-dialog").classList.add("hidden");
  if (location.pathname !== "/") history.replaceState(null, "", "/");
}
$("btn-inv-yes").addEventListener("click", async (e) => {
  const btn = e.currentTarget;
  btn.disabled = true;
  try {
    const isNew = !player;
    if (isNew) await startGuest();
    const r = await api("/friends/invite", { method: "POST", body: { code: inviteCode } });
    const token = inviteDuel, otherwise = isNew ? async () => { if (!(await startLevel(1))) openMap(); } : afterInvite || openMap;
    const next = token ? async () => { if (!(await claimDuel(token))) otherwise(); } : otherwise;
    closeInvite();
    if (!token || r.status !== "friends") toast(r.status === "friends" ? `🎉 ${r.name} artık arkadaşın` : `📨 İstek gönderildi: ${r.name}`, 3000);
    if (player.isGuest) openNameDialog(next, "👋 Adın ne?", `${r.name} seni tanısın diye bir isim seç.`);
    else next?.();
  } catch (err) {
    toast(err.message || "Davet kabul edilemedi", 3500);
    if (player && err.status) { const next = afterInvite || openMap; closeInvite(); next(); }
  } finally { btn.disabled = false; }
});
$("btn-inv-no").addEventListener("click", () => { const next = afterInvite; closeInvite(); next?.(); });
// Hesabına girince davet yeniden sorulur (enterGame)
$("btn-inv-recover").addEventListener("click", () => { invite = null; $("invite-dialog").classList.add("hidden"); $("btn-show-recover").click(); });

// ---------------- Düello (KEL-141, KEL-142) ----------------
// İki arkadaş aynı 5 kelimeyi aynı karolarla oynar. Kelimeyi hatırlayan kazanır, en hızlı parmak değil.
const DUEL_KEY = "ko-duels-pending";
let duels = [];   // /api/duels cevabı, yeniden eskiye

// Düelloda kelime penceresinin açık kaldığı süre sayılmaz; bulmacada readMs hep 0'dır
const roundClock = (g) => Date.now() - g.puzzleStart - g.readMs - (g.readSince ? Date.now() - g.readSince : 0);

const readDuels = () => { try { return JSON.parse(localStorage.getItem(DUEL_KEY)) || []; } catch { return []; } };
const writeDuels = (list) => { try { localStorage.setItem(DUEL_KEY, JSON.stringify(list.slice(-10))); } catch { /* depolama dolu: sonuç yine de hemen gönderilir */ } };
const duelEntry = (g) => ({ playerId: player.id, duelId: g.data.duelId, body: { durationMs: g.duelMs, results: g.words.map((w) => ({ wordId: w.id, hinted: w.hinted, seconds: w.seconds, article: w.articlePick })) } });
const storeDuel = (g) => { const e = duelEntry(g); writeDuels([...readDuels().filter((x) => x.duelId !== e.duelId), e]); };

async function sendDuel(entry) {
  const drop = () => writeDuels(readDuels().filter((x) => x.duelId !== entry.duelId));
  try {
    const r = await api(`/duels/${entry.duelId}/complete`, { method: "POST", body: entry.body });
    drop();
    player = r.player;
    return { r };
  } catch (err) {
    if ([400, 404, 409].includes(err.status)) { drop(); return { rejected: err.message }; }
    return { offline: true };
  }
}
// İnternetsiz biten düellolar. Şu an ekranda biten düelloyu kendi akışı gönderir.
async function flushDuels() {
  if (!player) return;
  for (const entry of readDuels().filter((x) => x.playerId === player.id)) {
    if (G?.data.duelId === entry.duelId && !G.sent) continue;
    const res = await sendDuel(entry);
    if (!player || res.offline) return;
    toast(res.r ? "✅ Düello sonucun kaydedildi" : "Düello kaydedilemedi: " + res.rejected, 3000);
  }
}

async function playDuel(path, body) {
  let data;
  try {
    await flushDuels();
    data = await api(path, { method: "POST", body });
  } catch (err) {
    if (err.data?.done) return openDuel(err.data.id);
    if (player) toast(err.message || "Düello açılamadı", 3500);
    return false;
  }
  data.sessionId = "duel-" + data.duelId;   // ipucu alınca sunucu düelloya yazar
  beginGame(data, 0);
  G.puzzleStart = Date.now() - data.elapsedMs;
  $("g-stage").textContent = "⏱️ " + clock(data.elapsedMs);
  return true;
}
// Önce davet gider, düello kabul edilince başlar. Arkadaşı da davet ettiyse ya da açık düello varsa hemen oynanır.
async function sendDuelInvite(path, body, name) {
  try {
    const r = await api(path, { method: "POST", body });
    if (r.state === "open") return await playDuel(`/duels/${r.id}/start`);
    if (r.token) await shareDuel(r.token);
    else toast(`⚔️ Davet gönderildi. ${name} kabul edince düello başlar`, 3500);
    askDuelPush(`${name || "Arkadaşın"} kabul edince haber verelim mi?`);
  } catch (err) { if (player) toast(err.message, 3500); }
  await refreshDuels();
}
// KEL-143: bildirim izni bir kez sorulur; sonra Ayarlar'dan açılır
const DUEL_ASK_KEY = "ko-duel-ask";
async function askDuelPush(title) {
  if (localStorage.getItem(DUEL_ASK_KEY) || !(await Push.canAsk("duels"))) return;
  localStorage.setItem(DUEL_ASK_KEY, "1");
  $("duel-ask-title").textContent = title;
  $("duel-ask").classList.remove("hidden");
}
$("btn-duel-ask-no").addEventListener("click", () => $("duel-ask").classList.add("hidden"));
$("btn-duel-ask-yes").addEventListener("click", async (e) => {
  const b = e.currentTarget;
  b.disabled = true;
  if (await Push.set("duels", true)) toast("🔔 Tamam, haber vereceğiz.", 3000);
  b.disabled = false;
  $("duel-ask").classList.add("hidden");
});
async function acceptDuel(d) {
  try { await api(`/duels/${d.id}/accept`, { method: "POST" }); toast("✅ Düello başladı! Hazır olunca Oyna'ya dokun, 48 saatin var", 3500); }
  catch (err) { if (player) toast(err.message, 3500); }
  await refreshDuels();
}
async function declineDuel(d) {
  try { await api(`/duels/${d.id}/decline`, { method: "POST" }); }
  catch (err) { if (player) toast(err.message, 3000); }
  await refreshDuels();
}
// Açık ekran kendiliğinden yenilenir: davet ve sonuç, oyunu kapatıp açmadan görünür
async function refreshDuels() {
  if (!player) return;
  if ($("screen-friends").classList.contains("active")) await loadFriends();
  else if ($("screen-map").classList.contains("active")) await loadDuelCard();
}
setInterval(() => { if (!document.hidden) refreshDuels(); }, 20000);
document.addEventListener("visibilitychange", () => { if (!document.hidden) refreshDuels(); });

async function claimDuel(token) {
  try { return await playDuel(`/duels/${(await api("/duels/claim", { method: "POST", body: { token } })).id}/start`); }
  catch (err) { if (player) toast(err.message, 3500); return false; }
}

async function finishDuel() {
  const g = G;
  g.finishing = true;
  const res = await sendDuel(duelEntry(g));
  g.sent = true;
  const wait = (g.introUntil || 0) - Date.now();
  if (wait > 0) await new Promise((ok) => setTimeout(ok, wait));
  $("level-done").classList.add("hidden");
  if (G !== g || !player) return;
  if (res.r) {
    showDuel(res.r.result, res.r);
    if (res.r.result.outcome !== "lose") { confetti(); Sfx.levelUp(); }
    return;
  }
  openMap();
  toast(res.rejected ? "Düello kaydedilemedi: " + res.rejected : "📡 Bağlantı yok. Sonucun saklandı, internet gelince gönderilir.", 5000);
}

async function openDuel(id) {
  try { showDuel(await api("/duels/" + id)); return true; }
  catch (err) { if (player) toast(err.message, 3000); return false; }
}

const DUEL_REACTIONS = ["👏", "😄", "💪", "🔥"];
// r: az önce biten turun ödülleri; listeden açılınca yok
function showDuel(d, r) {
  const { mine, theirs } = d, name = d.opponent?.name;
  $("du-title").textContent = d.state === "waiting" ? (name ? "✅ Sıra arkadaşında" : "✅ Şimdi arkadaşını çağır")
    : d.state === "expired" ? "⌛ Cevap gelmedi" : { win: "🏆 Kazandın!", draw: "🤝 Berabere!" }[d.outcome] || `${name} bu sefer önde`;
  const learned = d.newWords ? `${d.newWords} yeni kelime öğrendin 💪` : `${mine.unaided} kelimeyi ipucusuz buldun 💪`;
  $("du-note").textContent = d.before != null ? `🧠 İlk seferde ${d.before}/${d.total}, şimdi ${mine.unaided}/${d.total} kelimeyi hatırladın`
    : d.state === "waiting" ? (name ? `${name} oynayınca sonuç ikinize de açılır.` : "Bağlantıyı gönder. Açan kişi aynı 5 kelimeyi oynar, sonuç ikinize de açılır.")
    : d.state === "expired" ? "Kimse kaybetmedi. " + learned : learned;

  const cell = (text, best) => el("td", best ? "best" : "", text);
  const row = (label, f, better) => {
    const tr = el("tr");
    tr.append(el("th", null, label), cell(f(mine), theirs && better(mine, theirs)));
    if (theirs) tr.append(cell(f(theirs), better(theirs, mine)));
    return tr;
  };
  const head = el("tr");
  head.append(el("td"), el("th", null, "Sen"));
  if (theirs) head.append(el("th", null, name + (theirs.reaction ? " " + theirs.reaction : "")));
  $("du-table").replaceChildren(head,
    row("İpucusuz", (s) => `${s.unaided}/${d.total}`, (a, b) => a.unaided > b.unaided),
    ...(d.nouns ? [row("Artikel", (s) => `${s.articlesRight}/${d.nouns}`, (a, b) => a.articlesRight > b.articlesRight)] : []),
    row("Süre", (s) => clock(s.durationMs), (a, b) => a.durationMs < b.durationMs));

  const gain = $("du-gain");
  gain.replaceChildren();
  if (r?.coins) gain.append(el("div", null, `+${r.coins} 🪙`));
  if (r?.daily?.streakUp) gain.append(el("div", "streak-up", `🔥 Seri: ${r.daily.streak} gün`));
  if (r?.daily) { gain.append(...goalLines(r.daily)); noteMilestone(r.daily); }
  gain.classList.toggle("hidden", !gain.childElementCount);

  const mark = (c, who) => { const s = el("span", "du-mark", c.ok ? "✅" : "🔁"); s.title = `${who}: ${c.ok ? "bildi" : "zorlandı"}`; return s; };
  $("du-words").replaceChildren(...d.words.map((w) => {
    const li = el("li"), de = el("span"), marks = el("span", "du-marks");
    if (w.article) de.append(el("b", "art " + w.article, w.article + " "));
    de.append(el("b", null, w.german), el("small", "tr", w.turkish));
    marks.append(mark(w.mine, "Sen"));
    if (w.theirs) marks.append(mark(w.theirs, name));
    li.append(de, marks);
    li.addEventListener("click", () => speak(w));
    return li;
  }));
  const hard = d.words.filter((w) => !w.mine.ok).map((w) => w.id);
  $("btn-du-practice").textContent = `🔁 Zorlandığım ${hard.length} kelimeyi çalış`;
  $("btn-du-practice").classList.toggle("hidden", !hard.length);
  $("btn-du-practice").onclick = () => startReview(hard);

  $("du-react").classList.toggle("hidden", !theirs);
  $("du-react").replaceChildren(...DUEL_REACTIONS.map((emoji) => {
    const b = el("button", mine.reaction === emoji ? "on" : "", emoji);
    b.type = "button";
    b.setAttribute("aria-label", "Tepki gönder: " + emoji);
    b.addEventListener("click", async () => {
      try { await api(`/duels/${d.id}/reaction`, { method: "POST", body: { emoji } }); document.querySelectorAll("#du-react button").forEach((x) => x.classList.toggle("on", x === b)); }
      catch (err) { toast(err.message, 2500); }
    });
    return b;
  }));
  $("du-later").classList.toggle("hidden", !d.rematchLater);

  const close = () => $("duel-done").classList.add("hidden");
  const next = (text, go) => { $("btn-du-next").textContent = text; $("btn-du-next").onclick = go; };
  if (d.state === "waiting" && d.token) next("📤 Daveti gönder", () => shareDuel(d.token));
  else if (d.rematchReady) next("🧠 Hafıza rövanşı", () => { closeDuel(); sendDuelInvite(`/duels/${d.id}/rematch`, null, name); });
  else if (d.state !== "waiting" && d.friendId) next("Bir daha ⚔️", () => { closeDuel(); sendDuelInvite("/duels", { friendId: d.friendId }, name); });
  else next(`Bölüm ${player.unlockedLevel} ▶`, () => { close(); askName(() => goLevel(player.unlockedLevel)); });
  $("duel-done").dataset.state = d.state;
  $("duel-done").classList.remove("hidden");
  document.querySelector("#duel-done .card").scrollTop = 0;
}
function closeDuel() {
  $("duel-done").classList.add("hidden");
  if ($("screen-friends").classList.contains("active")) loadFriends(); else openMap();
}
$("btn-du-close").addEventListener("click", () => {
  const waiting = $("duel-done").dataset.state === "waiting";
  closeDuel();
  if (waiting) askDuelPush("Sonuç hazır olunca haber verelim mi?");
});

async function shareDuel(token) {
  if (!friends) { try { friends = await api("/friends"); } catch (err) { return toast(err.message, 3000); } }
  shareText(`Seni Almanca kelime düellosuna çağırıyorum! ⚔️ Aynı 5 kelime, kim daha iyi hatırlar? Kayıt gerekmez:\n${location.origin}${friends.list.invitePath}/${token}`);
}

// Bir arkadaşla ilgili en önemli düello: önce açık olan, sonra görülmemiş sonuç, sonra rövanş
const DUEL_ORDER = [(d) => d.state === "invited" || d.state === "started" || d.state === "your_turn", (d) => d.state === "waiting" || d.state === "inviting", (d) => d.isNew, (d) => d.rematchReady];
const duelWith = (friendId) => DUEL_ORDER.map((test) => duels.find((d) => d.friendId === friendId && test(d))).find(Boolean);
function duelText(d) {
  if (!d) return "";
  if (d.state === "invited") return d.isRematch ? "🧠 Seni hafıza rövanşına çağırıyor" : "⚔️ Seni düelloya çağırıyor";
  if (d.state === "inviting") return `📨 Davet gitti, kabul bekleniyor · ${d.hoursLeft} saat`;
  if (d.state === "started") return "⚔️ Başladın, süre işliyor";
  if (d.state === "your_turn") return `⚔️ Sıra sende · ${d.hoursLeft} saat kaldı`;
  if (d.state === "waiting") return `⏳ Oynaması bekleniyor · ${d.hoursLeft} saat`;
  return d.isNew ? (d.state === "expired" ? "⌛ Düelloya cevap gelmedi" : "🏁 Düello sonucu hazır") : "🧠 Hafıza rövanşı zamanı";
}
function duelAction(d) {
  if (d.state === "invited") return ["Kabul et", () => acceptDuel(d)];
  if (d.state === "inviting") return ["Geri al", () => declineDuel(d)];
  if (d.state === "started" || d.state === "your_turn") return ["Oyna ▶", () => playDuel(`/duels/${d.id}/start`)];
  if (d.state === "waiting" || d.isNew) return ["Sonuç", () => openDuel(d.id)];
  return ["Rövanş", () => sendDuelInvite(`/duels/${d.id}/rematch`, null, d.name)];
}
function duelButton(f, d) {
  const [text, go] = d ? duelAction(d) : ["⚔️ Düello", () => sendDuelInvite("/duels", { friendId: f.id }, f.name)];
  return smallBtn(text, ["waiting", "inviting"].includes(d?.state) ? "" : "primary", `${f.name}: ${text}`, async (e) => { const b = e.currentTarget; b.disabled = true; await go(); b.disabled = false; });
}

// Haritadaki kart: oyuncudan bir şey bekleyen düello varsa görünür
async function loadDuelCard() {
  const card = $("duel-card");
  try { await flushDuels(); duels = await api("/duels"); } catch { card.classList.add("hidden"); return; }
  const todo = [DUEL_ORDER[0], DUEL_ORDER[2], DUEL_ORDER[3]].flatMap((test) => duels.filter(test));
  const d = todo[0];
  card.classList.toggle("hidden", !d);
  if (!d) return;
  $("duel-title").textContent = d.name || "Bağlantıyla düello";
  $("duel-text").textContent = duelText(d) + (todo.length > 1 ? ` · +${todo.length - 1} düello` : "");
  const [text, go] = duelAction(d);
  $("btn-duel").textContent = text;
  $("btn-duel-no").classList.toggle("hidden", d.state !== "invited");
  $("btn-duel-no").onclick = () => declineDuel(d);
  $("btn-duel").onclick = async () => { $("btn-duel").disabled = true; await go(); $("btn-duel").disabled = false; };
}

// ---------------- Artikel bonus turu (KEL-17) ----------------
let Q = null;   // aktif tur: { id, level, words, i, correct, results, busy }
async function startQuiz(level) {
  let r;
  try { r = await api("/players/me/quiz", { method: "POST", body: { level } }); }
  catch (err) { toast(err.message, 3000); return false; }
  Q = { id: r.quizId, level: r.level, words: r.words, i: 0, correct: 0, results: [], busy: false };
  $("quiz-play").classList.remove("hidden");
  $("quiz-result").classList.add("hidden");
  $("quiz-dialog").classList.remove("hidden");
  showQuizWord();
  return true;
}
function showQuizWord() {
  const w = Q.words[Q.i];
  $("quiz-step").textContent = `${Q.i + 1} / ${Q.words.length}`;
  $("quiz-score").textContent = `✅ ${Q.correct}`;
  const word = $("quiz-word");
  word.replaceChildren(el("span", "art-q", "___ "), document.createTextNode(w.german));
  $("quiz-tr").textContent = w.turkish;
  document.querySelectorAll("#quiz-answers .qa").forEach((b) => { b.disabled = false; b.classList.remove("right", "wrong-pick"); });
  Q.busy = false;
}
async function answerQuiz(article) {
  if (!Q || Q.busy) return;
  Q.busy = true;
  Sfx.unlock();
  const w = Q.words[Q.i];
  let r;
  try {
    r = await api(`/players/me/quiz/${Q.id}/answer`, { method: "POST", body: { wordId: w.id, article } });
  } catch (err) { toast(err.message, 3000); Q.busy = false; return; }
  document.querySelectorAll("#quiz-answers .qa").forEach((b) => {
    b.disabled = true;
    if (b.dataset.a === r.article) b.classList.add("right");
    else if (b.dataset.a === article) b.classList.add("wrong-pick");
  });
  const word = $("quiz-word");
  word.replaceChildren(el("span", "art " + r.article, r.article + " "), document.createTextNode(w.german));
  if (r.ok) { Q.correct++; Sfx.correct(); } else Sfx.wrong();
  $("quiz-score").textContent = `✅ ${Q.correct}`;
  speak({ article: r.article, german: w.german });
  Q.results.push({ ...w, article: r.article, chosen: article, ok: r.ok });
  setTimeout(() => {
    if (r.finished) finishQuiz(r);
    else { Q.i++; showQuizWord(); }
  }, r.ok ? 1100 : 1900);
}
function finishQuiz(r) {
  if (r.player) { player = r.player; }
  $("quiz-play").classList.add("hidden");
  $("quiz-result").classList.remove("hidden");
  const perfect = r.correct === r.total;
  $("quiz-big").textContent = perfect ? `🏆 ${r.correct}/${r.total} hepsi doğru!` : `${r.correct}/${r.total} doğru`;
  $("quiz-gain").textContent = r.coins || r.points ? `+${r.coins} 🪙 · +${r.points} ⭐` : "Bu sefer ödül yok, ama yanlışlar tekrar gelecek 💪";
  const ul = $("quiz-list");
  ul.replaceChildren();
  Q.results.forEach((w) => {
    const li = el("li");
    const de = el("span");
    de.append(el("b", "art " + w.article, w.article + " "), el("b", null, w.german));
    const right = el("span", w.ok ? "ok" : "bad", w.ok ? "✓" : `✗ ${w.chosen} değil · 🔁`);
    li.append(de, right);
    li.addEventListener("click", () => speak(w));
    ul.append(li);
  });
  if (r.coins) setTimeout(() => Sfx.coin(), 300);
  if (perfect) confetti();
}
function closeQuiz() { $("quiz-dialog").classList.add("hidden"); Q = null; }
$("quiz-answers").addEventListener("click", (e) => {
  const b = e.target.closest("button[data-a]");
  if (b && !b.disabled) answerQuiz(b.dataset.a);
});
$("btn-quiz").addEventListener("click", async () => {
  const level = G.level;
  if (await startQuiz(level)) $("level-done").classList.add("hidden");
  else { $("btn-quiz").classList.add("hidden"); $("btn-next").classList.remove("hidden"); }
});
$("btn-quiz-next").addEventListener("click", () => { const l = Q.level; closeQuiz(); askName(() => goLevel(l + 1)); });
$("btn-quiz-map").addEventListener("click", () => { closeQuiz(); askName(openMap); });
// Bilgisayarda 1 / 2 / 3 veya D / I / A tuşlarıyla da cevaplanır
document.addEventListener("keydown", (e) => {
  if (!Q || $("quiz-dialog").classList.contains("hidden") || !$("quiz-result").classList.contains("hidden")) return;
  const map = { 1: "der", 2: "die", 3: "das", d: "der", i: "die", a: "das" };
  const a = map[e.key.toLowerCase()];
  if (a) { e.preventDefault(); e.stopImmediatePropagation(); answerQuiz(a); }
}, true);

// ---------------- Tekrar turu (KEL-88) ----------------
// Doğru cevap istemcide yoktur, her cevap sunucuda kontrol edilir ve kelimenin kutusunu değiştirir.
let R = null;   // aktif tur: { id, questions, i, correct, results, busy, timer }
const RV_ASK = { meaning: "Türkçesi hangisi?", article: "der, die oder das?", listen: "Hangi kelimeyi duydun?" };
async function startReview(wordIds) {
  if (R?.busy) return;
  Sfx.unlock();
  const btns = [$("btn-review"), $("btn-rv-again")];
  btns.forEach((b) => (b.disabled = true));
  try {
    const r = await api("/players/me/review", { method: "POST", body: { listen: soundOn && Speech.available, wordIds: Array.isArray(wordIds) ? wordIds : null } });
    R = { id: r.roundId, questions: r.questions, i: 0, correct: 0, results: [], busy: false };
    $("rv-play").classList.remove("hidden");
    $("rv-result").classList.add("hidden");
    $("btn-rv-done").textContent = Array.isArray(wordIds) ? "Geri" : "Sözlük";
    $("review-dialog").classList.remove("hidden");
    showReviewQuestion();
  } catch (err) { toast(err.message, 3000); }
  finally { btns.forEach((b) => (b.disabled = false)); }
}
function showReviewQuestion() {
  const q = R.questions[R.i];
  $("rv-step").textContent = `${R.i + 1} / ${R.questions.length}`;
  $("rv-score").textContent = `✅ ${R.correct}`;
  $("rv-fill").style.width = (100 * R.i) / R.questions.length + "%";
  $("rv-ask").textContent = RV_ASK[q.kind];
  $("rv-note").textContent = "";
  $("rv-note").className = "rv-note";
  const word = $("rv-word"), box = $("rv-options");
  $("rv-sub").textContent = q.turkish || "";
  if (q.kind === "listen") {
    const b = el("button", "rv-say", "🔊");
    b.type = "button";
    b.setAttribute("aria-label", "Kelimeyi tekrar dinle");
    b.addEventListener("click", () => Speech.speak(sayText(q)));
    word.replaceChildren(b);
    Speech.speak(sayText(q));
  } else if (q.kind === "article") word.replaceChildren(el("span", "art-q", "___ "), document.createTextNode(q.german));
  else word.replaceChildren(...(q.article ? [el("span", "art " + q.article, q.article + " ")] : []), document.createTextNode(q.german));
  word.classList.toggle("long", q.kind !== "listen" && (q.german.length + (q.article ? 4 : 0)) > 13);
  box.classList.toggle("three", q.kind === "article");
  const opts = q.kind === "article" ? ["der", "die", "das"].map((a) => ({ id: a, text: a })) : q.options;
  box.replaceChildren(...opts.map((o) => {
    const b = el("button", q.kind === "article" ? "qa " + o.id : "rv-opt", o.text);
    b.type = "button";
    b.dataset.id = o.id;
    return b;
  }));
  R.busy = false;
}
const sayText = (q) => (q.article ? q.article + " " : "") + q.german;
async function answerReview(answer) {
  if (!R || R.busy) return;
  const round = R, q = R.questions[R.i];
  R.busy = true;
  let r;
  try { r = await api(`/players/me/review/${R.id}/answer`, { method: "POST", body: { wordId: q.wordId, answer: String(answer) } }); }
  catch (err) { toast(err.message, 3000); if (R === round) R.busy = false; return; }
  if (r.player) player = r.player;
  if (R !== round) return;   // cevap beklerken tur kapatıldı
  document.querySelectorAll("#rv-options button").forEach((b) => {
    b.disabled = true;
    if (b.dataset.id === r.right) b.classList.add("right");
    else if (b.dataset.id === String(answer)) b.classList.add("wrong-pick");
  });
  const w = r.word;
  $("rv-word").replaceChildren(...(w.article ? [el("span", "art " + w.article, w.article + " ")] : []), document.createTextNode(w.german));
  $("rv-word").classList.toggle("long", w.german.length + (w.article ? 4 : 0) > 13);
  $("rv-sub").textContent = w.turkish;
  if (r.ok) { R.correct++; Sfx.correct(); } else Sfx.wrong();
  $("rv-score").textContent = `✅ ${R.correct}`;
  $("rv-fill").style.width = (100 * (R.i + 1)) / R.questions.length + "%";
  const note = $("rv-note");
  note.classList.add(r.ok ? "ok" : "bad");
  note.textContent = !r.ok ? "Bu kelime yakında tekrar gelecek 🔁" : r.box > r.before ? `Doğru! ${"★".repeat(r.box)}${"☆".repeat(5 - r.box)}` : "Doğru! 👍";
  if (q.kind !== "listen") speak(w);
  R.results.push({ ...w, ok: r.ok });
  R.gold = (R.gold || 0) + r.goldReward;
  R.timer = setTimeout(() => {
    if (R !== round) return;
    if (r.finished) finishReview(r);
    else { R.i++; showReviewQuestion(); }
  }, r.ok ? 1200 : 2400);
}
function finishReview(r) {
  R.busy = false;
  $("rv-play").classList.add("hidden");
  $("rv-result").classList.remove("hidden");
  const perfect = r.correct === r.total;
  $("rv-big").textContent = perfect ? `🏆 ${r.correct}/${r.total} hepsi doğru!` : `${r.correct}/${r.total} doğru`;
  $("rv-gain").replaceChildren(el("div", null, r.coins ? `+${r.coins} 🪙` : r.paid ? "Yanlışlar tekrar gelecek 💪" : "Bugünün tekrar altınlarını aldın, çalışmak serbest 💪"),
    ...(R.gold ? [el("div", "goal-hit", `🥇 Altın hedef tamam! +${R.gold} 🪙`)] : []));
  $("rv-list").replaceChildren(...R.results.map((w) => {
    const li = el("li"), de = el("span");
    if (w.article) de.append(el("b", "art " + w.article, w.article + " "));
    de.append(el("b", null, w.german), document.createTextNode(" " + w.turkish));
    li.append(de, el("span", w.ok ? "ok" : "bad", w.ok ? "✓" : "🔁"));
    li.addEventListener("click", () => speak(w));
    return li;
  }));
  $("review-dialog").querySelector(".card").scrollTop = 0;
  if (r.coins || R.gold) setTimeout(() => Sfx.coin(), 300);
  if (perfect) confetti();
}
async function closeReview() {
  clearTimeout(R?.timer);
  R = null;
  $("review-dialog").classList.add("hidden");
  try { await loadDict(); } catch { /* liste eski haliyle kalır */ }
}
$("btn-review").addEventListener("click", startReview);
$("btn-rv-again").addEventListener("click", startReview);
$("btn-rv-done").addEventListener("click", closeReview);
$("btn-rv-close").addEventListener("click", closeReview);
$("rv-options").addEventListener("click", (e) => {
  const b = e.target.closest("button[data-id]");
  if (b && !b.disabled) answerReview(b.dataset.id);
});
// Bilgisayarda 1–4 ile cevap, Esc ile çıkış
document.addEventListener("keydown", (e) => {
  if (!R || $("review-dialog").classList.contains("hidden")) return;
  if (e.key === "Escape") { e.stopImmediatePropagation(); return closeReview(); }
  const b = $("rv-play").classList.contains("hidden") ? null : $("rv-options").children[+e.key - 1];
  if (b && !b.disabled) { e.preventDefault(); e.stopImmediatePropagation(); answerReview(b.dataset.id); }
}, true);

// ---------------- Sözlük ----------------
const TOPICS = {
  Alltag: "Günlük hayat", Arbeit: "İş", "Behörden": "Resmî daireler", Einkaufen: "Alışveriş", Essen: "Yemek", Familie: "Aile",
  Feste: "Bayram ve kutlama", Freizeit: "Boş zaman", "Gefühle": "Duygular", Gesellschaft: "Toplum", Gesundheit: "Sağlık", Kleidung: "Giyim",
  Kommunikation: "İletişim", Kultur: "Kültür", "Körper": "Vücut", Medien: "Medya", Natur: "Doğa", Reisen: "Seyahat", Schule: "Okul",
  Stadt: "Şehir", Umwelt: "Çevre", Verkehr: "Ulaşım", Wetter: "Hava durumu", Wohnen: "Ev", Zahlen: "Sayılar", Zeit: "Zaman",
};
const DICT_PAGE = 100;   // binlerce kelimede arama takılmasın
let dictWords = [];
let dictFilter = "all";
let dictShown = DICT_PAGE;
// Arama: büyük/küçük harf, umlaut ve Türkçe harf farkı önemsiz ("grun" → grün, "isik" → ışık)
const plain = (s) => s.replace(/[Iİı]/g, "i").toLowerCase().replace(/ß/g, "ss").normalize("NFD").replace(/[\u0300-\u036f]/g, "");
async function loadDict() {
  dictWords = await api("/players/me/words");
  dictWords.forEach((w) => (w.find = plain(`${w.article || ""} ${w.german} ${w.turkish}`)));
  const count = new Map();
  dictWords.forEach((w) => w.topic && count.set(w.topic, (count.get(w.topic) || 0) + 1));
  const sel = $("dict-topic"), keep = sel.value;
  sel.replaceChildren(new Option("Bütün konular", ""), ...[...count].map(([t, n]) => [TOPICS[t] || t, t, n])
    .sort((a, b) => a[0].localeCompare(b[0], "tr")).map(([name, t, n]) => new Option(`${name} (${n})`, t)));
  sel.value = count.has(keep) ? keep : "";
  const due = dictWords.filter((w) => w.due).length;
  $("review-card").classList.toggle("hidden", dictWords.length < 3);
  $("review-title").textContent = due ? "🔁 Tekrar zamanı" : "🔁 Kısa tekrar";
  $("review-info").textContent = due ? `${due} kelime tekrar bekliyor · 2 dakika` : "Bekleyen kelime yok, yine de çalışabilirsin";
  renderDict();
}
$("btn-dict").addEventListener("click", async () => {
  $("dict-search").value = "";
  dictShown = DICT_PAGE;
  try { await loadDict(); } catch (err) { return toast(err.message, 3000); }
  show("dict");
  window.scrollTo(0, 0);
});
$("dict-search").addEventListener("input", () => { dictShown = DICT_PAGE; renderDict(); });
$("dict-topic").addEventListener("change", () => { dictShown = DICT_PAGE; renderDict(); });
$("btn-dict-back").addEventListener("click", openMap);
$("dict-filter").addEventListener("click", (e) => {
  const f = e.target.dataset?.f;
  if (!f) return;
  dictFilter = f;
  dictShown = DICT_PAGE;
  document.querySelectorAll("#dict-filter .chip").forEach((c) => c.classList.toggle("active", c.dataset.f === f));
  renderDict();
});

function articleClass(w) {
  if (w.article) return w.article;
  return w.type === "V" ? "verb" : "adj";
}
function typeLabel(w) {
  return { V: "fiil", A: "sıfat/zarf", O: "kelime" }[w.type] || "";
}

function renderDict() {
  const list = $("dict-list");
  list.replaceChildren();
  const find = plain($("dict-search").value.trim()), topic = $("dict-topic").value;
  const items = dictWords.filter((w) => (dictFilter === "all" || (dictFilter === "hard" ? w.hard : w.cefr === dictFilter))
    && (!topic || w.topic === topic) && (!find || w.find.includes(find)));
  if (!items.length) {
    list.append(el("div", "empty", find || topic ? "Bu aramaya uyan kelime yok. 🔍" : dictFilter === "hard" ? "Zorlandığın kelime yok, harika! 🎉" : "Henüz kelime yok. Oynadıkça burası dolacak! 🎮"));
    return;
  }
  items.slice(0, dictShown).forEach((w) => {
    const row = el("div", "dict-item");
    const left = el("div");
    const len = (w.article ? w.article.length + 1 : 0) + w.german.length;
    const de = el("div", "de" + (len > 22 ? " xlong" : len > 15 ? " long" : ""));
    if (w.article) { de.append(el("span", "art " + w.article, w.article + " ")); }
    de.append(document.createTextNode(w.german));
    left.append(de, el("div", "tr", w.turkish));
    const meta = el("div", "meta");
    meta.append(el("div", null, w.cefr + (typeLabel(w) ? " · " + typeLabel(w) : "")), el("div", null, `${w.timesFound}× bulundu`),
      el("div", w.hard ? "hard" : "stars", w.hard ? "🔁 zorlandın" : "★".repeat(w.box) + "☆".repeat(Math.max(0, 5 - w.box))));
    row.append(left, meta);
    row.addEventListener("click", () => speak(w));
    list.append(row);
  });
  if (items.length > dictShown) {
    const more = el("button", "btn", `Daha fazla göster (${items.length - dictShown})`);
    more.type = "button";
    more.addEventListener("click", () => { dictShown += DICT_PAGE; renderDict(); });
    list.append(more);
  }
}

// ---------------- Ses ----------------
// Sesli okuma: ayrıntılar (iOS kilidi, de-DE ses seçimi) js/sfx.js içinde
function speak(w) {
  if (!soundOn) return;
  Speech.speak((w.article ? w.article + " " : "") + w.german);
}
// ---------------- Ayarlar (KEL-43) ----------------
// Açıkken bölüm duraklar (süre, otomatik ipucu); kapanınca kaldığı yerden devam eder.
function openSettings() {
  $("toast").classList.add("hidden"); // bölüm başı ipucu pencerenin üstünü kapatmasın
  $("set-sound").checked = soundOn;
  $("set-sfx").checked = Sfx.enabled;
  $("set-popup").checked = popupOn;
  document.querySelectorAll("#set-rate button").forEach((b) => {
    const on = Math.abs(+b.dataset.rate - Speech.rate) < 0.01;
    b.classList.toggle("active", on);
    b.setAttribute("aria-checked", on ? "true" : "false");
  });
  Push.renderSwitch();
  $("set-privacy").classList.toggle("hidden", !Ads.canChangeConsent);   // sadece reklam ve izin penceresi varken (KEL-64)
  pauseGame("settings");
  $("settings-dialog").classList.remove("hidden");
}
function closeSettings() {
  $("settings-dialog").classList.add("hidden");
  resumeGame("settings");
}
// ---------------- Geri bildirim (KEL-75) ----------------
const FB_DRAFT_KEY = "ko-feedback-draft";
function openFeedback() {
  $("fb-form").classList.remove("hidden");
  $("fb-done").classList.add("hidden");
  $("fb-err").classList.add("hidden");
  $("fb-text").value = localStorage.getItem(FB_DRAFT_KEY) || "";   // gönderilememiş yazı kaybolmaz
  pauseGame("feedback");
  $("feedback-dialog").classList.remove("hidden");
  $("fb-text").focus();
}
function closeFeedback() {
  $("feedback-dialog").classList.add("hidden");
  resumeGame("feedback");
}
$("btn-feedback").addEventListener("click", openFeedback);
$("btn-set-feedback").addEventListener("click", () => { openFeedback(); closeSettings(); });
$("btn-fb-cancel").addEventListener("click", closeFeedback);
$("btn-fb-ok").addEventListener("click", closeFeedback);
$("fb-text").addEventListener("input", (e) => localStorage.setItem(FB_DRAFT_KEY, e.target.value));
$("fb-form").addEventListener("submit", async (e) => {
  e.preventDefault();
  const btn = $("btn-fb-send");
  btn.disabled = true;
  try {
    const screen = document.querySelector(".screen.active")?.id.replace("screen-", "");
    const r = await api("/feedback", { method: "POST", body: { text: $("fb-text").value, screen, platform: platformName() } });
    localStorage.removeItem(FB_DRAFT_KEY);
    $("fb-code").textContent = r.code;
    $("fb-form").classList.add("hidden");
    $("fb-done").classList.remove("hidden");
  } catch (err) {
    if (!player) { closeFeedback(); return; }   // oturum kapandı: giriş ekranı açıldı, yazı saklı
    $("fb-err").textContent = err.message;
    $("fb-err").classList.remove("hidden");
  } finally { btn.disabled = false; }
});

// Bölümü duraklatma: Ayarlar ve reklam (KEL-66) aynı anda açık olabilir, ikisi de kapanınca devam edilir.
const pauseReasons = new Set();
function pauseGame(reason) {
  pauseReasons.add(reason);
  if (G && !G.done && $("screen-game").classList.contains("active") && !G.pausedAt) G.pausedAt = Date.now();
}
function resumeGame(reason) {
  pauseReasons.delete(reason);
  if (pauseReasons.size || !G?.pausedAt) return;
  const d = Date.now() - G.pausedAt;
  G.start += d; G.lastProgress += d; G.nextAutoHint += d;
  if (G.lastSolve) G.lastSolve += d;
  G.pausedAt = 0;
}
// Reklam sırasında ses ve süre durur (KEL-66)
Ads.onPause(() => { Sfx.hold(true); Speech.hold(true); pauseGame("ad"); });
Ads.onResume(() => { Sfx.hold(false); Speech.hold(false); resumeGame("ad"); });
$("btn-settings").addEventListener("click", openSettings);
$("btn-acc-settings").addEventListener("click", openSettings);
$("btn-settings-close").addEventListener("click", closeSettings);
$("btn-privacy").addEventListener("click", () => {
  closeSettings();   // Google penceresi Ayarlar'ın üstünde değil, sayfanın üstünde açılır
  if (!Ads.showPrivacyOptions()) toast("Çerez tercihleri şu an açılamadı.", 3000);
});
$("settings-dialog").addEventListener("click", (e) => { if (e.target === e.currentTarget) closeSettings(); });
$("set-sound").addEventListener("change", (e) => {
  soundOn = e.target.checked;
  localStorage.setItem("ko-sound", soundOn ? "on" : "off");
});
$("set-popup").addEventListener("change", (e) => {
  popupOn = e.target.checked;
  localStorage.setItem("ko-popup", popupOn ? "on" : "off");
});
$("set-sfx").addEventListener("change", (e) => {
  Sfx.setEnabled(e.target.checked);
  if (Sfx.enabled) Sfx.tap(4);
});
$("set-rate").addEventListener("click", (e) => {
  const b = e.target.closest("button[data-rate]");
  if (!b) return;
  Speech.setRate(+b.dataset.rate);
  openSettings();   // seçimi güncelle
  Speech.speak("der Tisch");
});
$("btn-sound-test").addEventListener("click", () => {
  Sfx.unlock();
  if (Sfx.enabled) Sfx.correct();
  setTimeout(() => Speech.speak("Guten Tag! Das ist ein Test."), 350);
  if (!soundOn) toast("Sesli okuma kapalı, üstten açabilirsin.", 2500);
});

// ---------------- Oyun ----------------
// Bölümü açar; açılamazsa oyuncu biten bölümün boş ekranında kalmasın diye haritaya döner (KEL-77)
async function goLevel(n) {
  if (celebrating()) return celebrate(() => goLevel(n));
  if (!(await startLevel(n)) && player) openMap();
}

/** Bölüm açıldıysa true döner. */
async function startLevel(n) {
  $("install-prompt").classList.add("hidden");
  await flushPending();   // bekleyen sonuç varsa önce o gitsin (sonraki bölümün kilidi onunla açılır)
  let data;
  try {
    data = await api(`/levels/${n}${statsQuery()}`);
  } catch (err) {
    toast(err.message || "Bölüm yüklenemedi", 3000);
    return false;
  }
  beginGame(data, n);
  return true;
}

// Bölüm ve günün bulmacası aynı ekranda oynanır; n = 0: bulmaca
function beginGame(data, n) {
  stopGame();
  hidePopup();
  postponeBadges();
  $("level-done").classList.add("hidden");
  $("btn-letter").classList.remove("attention");   // önceki bölümden sarı kalmasın (KEL-89)
  G = {
    level: n,
    kind: data.kind || "normal",
    data,
    sessionId: data.sessionId,   // sunucu puanı bu oturumdaki kelimelerden hesaplar (KEL-22)
    words: data.words.map((w, i) => ({ ...w, idx: i, key: w.letters.join(""), solved: false, revealed: new Set(), clue: w.showMeaning, hinted: false, seconds: 0 })),
    tiles: data.tiles.map((t) => ({ ...t, used: false })),
    pos: {}, plan: {}, rows: 1, cols: 1,
    selected: [],
    hintsUsed: 0,
    wordPoints: 0,
    // İstatistik (KEL-56): yanlış denemeler, karıştırma sayısı
    wrongSinceSolve: 0,
    wrongGuesses: new Set(),
    shuffles: 0,
    start: Date.now(),
    lastProgress: Date.now(),
    nextAutoHint: Date.now() + AUTO_HINT_FIRST,
    lastSolve: 0,
    readMs: 0, readSince: 0,   // düello: kelime penceresinin açık kaldığı süre
    combo: 0,
    popupQueue: [],
    popupBusy: false,
    done: false,
    guide: (n === 1 || data.kind === "duel") && !player.stars[1],   // ilk kelimenin üzerinden geçen parmak (KEL-78)
  };
  if (data.seed) G.rand = seededRandom(data.seed);   // düelloda iki oyuncunun karoları aynı dizilsin
  setTheme(data.themeIndex);
  document.querySelector("#screen-game .lvl-word").textContent = n ? "Bölüm " : G.kind === "duel" ? "Düello " : "Günlük ";
  $("g-level").textContent = n || (G.kind === "duel" ? "⚔️" : "#" + data.no);
  $("current").dataset.hint = n <= 5 ? "1" : "0"; // yönlendirme yazısı sadece ilk bölümlerde
  const kind = KINDS[G.kind];
  $("g-stage").textContent = kind ? `${kind.icon} ${kind.short}` : data.stage;
  $("screen-game").classList.toggle("listen", G.kind === "listen");
  $("g-stage").classList.remove("hurry");
  $("g-stage").classList.toggle("count", !!data.timeLimit);
  showCountdown();
  setPill("g-coins", player.coins);
  updateScore();
  show("game");
  window.scrollTo(0, 0);
  renderSlots();
  layoutTiles();   // ekran görünür ve kutular çizilmiş olmalı: ızgara ve karo boyutu kalan yere göre seçilir
  renderTiles();
  renderCurrent();
  G.timer = setInterval(tick, 1000);
  if (kind) toast(kind.intro, 4200);
  if (G.kind === "listen") {
    if (!Speech.available) readInstead();
    else setTimeout(() => { if (G?.data === data) sayNext(); }, 700);
  }
}

// ---- 1. bölümde hareketli öğretici (KEL-78) ----
// Parmak, en üstteki kelimenin harfleri üzerinden geçer; ilk kelime bulununca kaybolur.
const REDUCED_MOTION = matchMedia("(prefers-reduced-motion: reduce)");
function showFinger() {
  const box = $("tiles");
  box.querySelector(".finger")?.remove();
  if (!G?.guide || G.done) return;
  const path = (G.plan[G.words[0].idx] || []).map((id) => box.querySelector(`.tile[data-id="${id}"]`)).filter(Boolean);
  if (path.length < 2) return;
  if (REDUCED_MOTION.matches) { path.forEach((b) => b.classList.add("guide")); return; }
  path[0].classList.add("guide");
  const f = el("div", "finger", "👆");
  f.setAttribute("aria-hidden", "true");
  if (drag) f.classList.add("away");
  box.append(f);
  const at = path.map((b) => `translate(${b.offsetLeft + b.offsetWidth / 2 - f.offsetWidth * 0.45}px, ${b.offsetTop + b.offsetHeight * 0.45}px)`);
  const total = path.length * 450 + 1100;
  const frames = [{ transform: at[0], opacity: 0, offset: 0 }, { transform: at[0], opacity: 1, offset: 300 / total }];
  at.slice(1).forEach((t, i) => frames.push({ transform: t, opacity: 1, offset: (300 + (i + 1) * 450) / total }));
  frames.push({ transform: at.at(-1), opacity: 0, offset: Math.min(1, (700 + path.length * 450) / total) }, { transform: at[0], opacity: 0, offset: 1 });
  f.animate(frames, { duration: total, iterations: Infinity, easing: "linear" });
}

function stopGame() {
  if (G?.timer) clearInterval(G.timer);
}

function updateScore() {
  setPill("g-score", player.score + (G ? G.wordPoints : 0));
  const solved = G ? G.words.filter((w) => w.solved).length : 0;
  $("g-progress").style.width = G ? (100 * solved) / G.words.length + "%" : "0";
}

function renderSlots() {
  const box = $("slots");
  box.replaceChildren();
  const maxLen = Math.max(...G.words.map((w) => w.letters.length));
  // KEL-80: kısa ekranda 5–6 kelimelik bölüm: kutular küçülür, karolar ve ipucu düğmeleri ekrana sığar
  const dense = G.words.length >= 5 && window.innerHeight <= 700 && !LANDSCAPE.matches;
  // Türkçe anlam kutuların yanında durur, altında ayrı satır açmaz: yer karolara kalır. Sığmayan fitSlots'ta alta iner.
  box.classList.toggle("side", G.words.some((w) => w.clue));
  box.classList.toggle("small", !dense && maxLen > 7 && maxLen <= 9);
  box.classList.toggle("tiny", maxLen <= 12 && (dense || maxLen > 9));
  box.classList.toggle("micro", maxLen > 12);
  box.classList.remove("fit");
  box.style.removeProperty("--bw");

  G.words.forEach((w) => {
    const slot = el("div", "slot");
    const hideArt = w.asking;   // artikel avı: seçilene kadar renk ve artikel belli olmaz
    if (w.solved) slot.classList.add("solved", hideArt ? "O" : w.article || w.type);
    const row = el("div", "slot-row");
    // Çözülen isimlerin solunda artikel görünür
    const art = el("span", "slot-art", w.solved && w.article ? (hideArt ? "?" : w.article) : "");
    if (w.solved && w.article && !hideArt) art.classList.add("art", w.article);
    if (G.kind === "listen" && !w.solved && !G.muted) {
      const say = el("button", "slot-say", "🔊");
      say.type = "button";
      say.setAttribute("aria-label", `${w.idx + 1}. kelimeyi dinle`);
      say.addEventListener("click", () => sayWord(w));
      art.append(say);
    }
    row.append(art);
    w.letters.forEach((l, i) => {
      const b = el("div", "box");
      if (w.solved) { b.textContent = l; b.style.animationDelay = i * 0.05 + "s"; }
      else if (w.revealed.has(i)) { b.textContent = l; b.classList.add("hint"); }
      row.append(b);
    });
    row.append(el("span", "slot-tag", w.cefr));
    slot.append(row);
    if (w.clue && !w.solved) {
      const c = el("div", "slot-clue", "🇹🇷 " + w.turkish);
      if (w.clueNew) { c.classList.add("new"); w.clueNew = false; }
      row.append(c);
    }
    box.append(slot);
  });
  fitSlots();
}

// ---- Karo yerleşimi ----
// Her kelimenin harfleri ızgarada birbirine yatay/dikey komşu bir yol olarak yerleştirilir (çapraz yok, KEL-42).
// Böylece kelime, parmağı başka harflerin üzerinden geçirmeden tek hamlede sürüklenebilir.
function seededRandom(a) {   // mulberry32
  return () => {
    a = (a + 0x6D2B79F5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
function shuffleArr(a) {
  const rand = G?.rand || Math.random;
  for (let i = a.length - 1; i > 0; i--) {
    const j = Math.floor(rand() * (i + 1));
    [a[i], a[j]] = [a[j], a[i]];
  }
  return a;
}

function layoutTiles() {
  const open = G.words.filter((w) => !w.solved);
  // Kalan karoları açık kelimelere dağıt (kalan harfler her zaman tam olarak bu kelimelerin harfleridir)
  const pool = G.tiles.filter((t) => !t.used).map((t) => t.id);
  const words = open.map((w) => ({
    idx: w.idx,
    tiles: w.letters.map((l) => {
      const k = pool.findIndex((id) => G.tiles[id].letter === l);
      return pool.splice(k, 1)[0];
    }),
  }));
  const n = words.reduce((s, w) => s + w.tiles.length, 0);
  if (!n) { G.pos = {}; G.plan = {}; G.rows = 0; G.cols = 0; return; }

  // Boşluksuz ızgara: eksik hücreler sadece son sırada (ortalanmış). KURAL: karolar her zaman ekranın izin
  // verdiği en büyük boyutta. Bu yüzden 3–7 sütun arasından karoyu en büyük yapan ızgara önce denenir.
  const base = Math.min(6, Math.max(n < 3 ? n : 3, Math.ceil(Math.sqrt(n))));
  $("tiles").style.display = "";   // gizliyken ölçülemez
  const sizes = new Map([3, 4, 5, 6, 7].filter((c) => c <= Math.max(3, n)).map((c) => [c, tileSize(c, Math.ceil(n / c)).tw]));
  if (n < 3) { sizes.clear(); sizes.set(n, 1); }
  const colOptions = [...sizes.keys()].sort((a, b) => sizes.get(b) - sizes.get(a) || Math.abs(a - base) - Math.abs(b - base)).slice(0, 3);
  for (let attempt = 0; attempt < 120; attempt++) {
    const C = colOptions[Math.floor(attempt / 40)] ?? colOptions[0];
    const pos = solveGapless(shuffleArr([...words]), n, C);
    if (pos) {
      G.cols = C; G.rows = Math.ceil(n / C); G.pos = pos;
      G.plan = Object.fromEntries(words.map((w) => [w.idx, w.tiles]));
      return;
    }
  }
  // Garanti yedek: "yılan" sırası. Satırlar sırayla soldan sağa / sağdan sola gezilir, kelimeler
  // art arda dizilir; ardışık hücreler hep yatay/dikey komşu olduğu için her kelime yazılabilir.
  const C = base, R = Math.ceil(n / C);
  const cells = snakeCells(n, C);
  G.cols = C; G.rows = R; G.pos = {};
  const order = shuffleArr([...words]);
  let i = 0;
  order.forEach((w) => w.tiles.forEach((id) => (G.pos[id] = cells[i++])));
  G.plan = Object.fromEntries(words.map((w) => [w.idx, w.tiles]));
}

// Yılan sırası: son sıra eksikse, yılanın bittiği kenara yaslanır (bağlantı kopmasın)
function snakeCells(n, C) {
  const R = Math.ceil(n / C);
  const cells = [];
  for (let r = 0; r < R; r++) {
    const ltr = r % 2 === 0;
    for (let k = 0; k < C; k++) {
      if (cells.length >= n) break;
      cells.push({ r, c: ltr ? k : C - 1 - k });
    }
  }
  return cells;
}

// Kullanılabilir hücreler: tam sıralar + son sırada ortalanmış k hücre
function gridCells(n, C) {
  const R = Math.ceil(n / C);
  const k = n - (R - 1) * C;
  const off = Math.floor((C - k) / 2);
  const cells = [];
  for (let r = 0; r < R; r++)
    for (let c = 0; c < C; c++)
      if (r < R - 1 || (c >= off && c < off + k)) cells.push({ r, c });
  return cells;
}

// Hücreleri kelime yollarına tam olarak bölen geri izlemeli (backtracking) çözücü.
// Her adımda okuma sırasındaki ilk boş hücreden bir kelime yolu başlatılır; bu, iç boşluk
// kalmasını engeller. Ayrıca kalan boş bölgelerin boyutu kalan kelime uzunluklarıyla
// doldurulabilir değilse dal erkenden budanır.
function solveGapless(words, n, C) {
  const R = Math.ceil(n / C);
  const free = new Array(R * C).fill(false);
  gridCells(n, C).forEach(({ r, c }) => (free[r * C + c] = true));
  const owner = new Array(R * C).fill(-1);
  const pos = {};
  let budget = 6000;

  // Sadece 4 yön: sağ, sol, yukarı, aşağı (KEL-42)
  const DIRS = [[0, 1], [0, -1], [1, 0], [-1, 0]];
  const neighbors = (cell) => {
    const r = Math.floor(cell / C), c = cell % C, out = [];
    for (const [dr, dc] of DIRS) {
      const nr = r + dr, nc = c + dc;
      if (nr < 0 || nc < 0 || nr >= R || nc >= C) continue;
      out.push({ cell: nr * C + nc });
    }
    return out;
  };
  const isEmpty = (cell) => free[cell] && owner[cell] < 0;

  // Kalan boş bölgeler kalan kelimelerle doldurulabilir mi? (alt küme toplamı kontrolü)
  function regionsOk(lengths) {
    const seen = new Set();
    for (let i = 0; i < R * C; i++) {
      if (!isEmpty(i) || seen.has(i)) continue;
      let size = 0;
      const stack = [i];
      seen.add(i);
      while (stack.length) {
        const x = stack.pop(); size++;
        for (const { cell } of neighbors(x)) if (isEmpty(cell) && !seen.has(cell)) { seen.add(cell); stack.push(cell); }
      }
      let sums = 1; // bit maskesi ile alt küme toplamları
      for (const L of lengths) sums |= sums << L;
      if (!((sums >> size) & 1)) return false;
    }
    return true;
  }

  // start hücresinden L uzunluğunda yollar üret (rastgele sırayla, en fazla birkaç tane)
  function* paths(start, L) {
    const path = [start];
    const inPath = new Set(path);
    let found = 0;
    function* rec() {
      if (budget-- <= 0) return;
      if (path.length === L) { found++; yield path.slice(); return; }
      const nb = shuffleArr(neighbors(path[path.length - 1]).filter((x) => isEmpty(x.cell) && !inPath.has(x.cell)));
      for (const { cell } of nb) {
        path.push(cell); inPath.add(cell);
        yield* rec();
        path.pop(); inPath.delete(cell);
        if (found >= 6 || budget <= 0) return;
      }
    }
    yield* rec();
  }

  function solve(remaining) {
    if (!remaining.length) return true;
    if (budget <= 0) return false;
    let start = -1;
    for (let i = 0; i < R * C; i++) if (isEmpty(i)) { start = i; break; }
    if (start < 0) return false;
    const tried = new Set();
    for (const w of shuffleArr([...remaining])) {
      const L = w.tiles.length;
      if (tried.has(L)) continue; // aynı uzunluk aynı yolları dener
      tried.add(L);
      const rest = remaining.filter((x) => x !== w);
      for (const path of paths(start, L)) {
        path.forEach((cell, k) => (owner[cell] = w.tiles[k]));
        if (regionsOk(rest.map((x) => x.tiles.length)) && solve(rest)) {
          path.forEach((cell, k) => (pos[w.tiles[k]] = { r: Math.floor(cell / C), c: cell % C }));
          return true;
        }
        path.forEach((cell) => (owner[cell] = -1));
        if (budget <= 0) return false;
      }
    }
    return false;
  }

  return solve(words) ? pos : null;
}

function isAdjacent(a, b) {
  const p = G.pos[a], q = G.pos[b];
  return p && q && Math.abs(p.r - q.r) + Math.abs(p.c - q.c) === 1;   // sadece yatay/dikey
}

// Hızlı sürüklemede bir karo atlandıysa (aynı satır/sütunda iki uzakta) aradaki karoyu bul
function tileBetween(a, b) {
  const p = G.pos[a], q = G.pos[b];
  if (!p || !q) return null;
  const dr = q.r - p.r, dc = q.c - p.c;
  if (!((Math.abs(dr) === 2 && dc === 0) || (Math.abs(dc) === 2 && dr === 0))) return null;
  const mr = p.r + dr / 2, mc = p.c + dc / 2;
  const mid = G.tiles.find((t) => !t.used && G.pos[t.id] && G.pos[t.id].r === mr && G.pos[t.id].c === mc);
  return mid ? mid.id : null;
}

// Karo boyutu (KEL-44): sayfa genişliğine ve kalan ekran yüksekliğine sığan en büyük boyut.
// Aralık ve yazı boyutu karoyla orantılı. Çok büyümesin diye 110 px tavan, rahat dokunulsun diye 40 px taban.
const TILE_MAX = 110, TILE_MIN = 40, TILE_RATIO = 1.07, GAP_RATIO = 0.08;
const LANDSCAPE = matchMedia("(orientation: landscape) and (max-height: 540px)");
function tileSize(c = G.cols, r = G.rows) {
  const cols = Math.max(c, 1), rows = Math.max(r, 1);
  const app = $("app"), cs = getComputedStyle(app);
  const pad = 6; // .tiles iç boşluğu (renderTiles ile aynı)
  const side = LANDSCAPE.matches; // yatay telefon: karolar sağ sütunda
  let availW = app.clientWidth - parseFloat(cs.paddingLeft) - parseFloat(cs.paddingRight) - 2 * pad;
  if (side) availW = availW * 0.55 - 14;
  const byW = availW / (cols + GAP_RATIO * (cols - 1));

  // Yükseklik: ızgaranın üstü ile alt ipucu çubuğu arasında kalan alan (iOS adres çubuğu için visualViewport)
  const vh = window.visualViewport?.height || window.innerHeight;
  const box = $("tiles");
  const top = box.getBoundingClientRect().top + window.scrollY;
  const actions = document.querySelector("#screen-game .actions");
  const below = (side || !actions ? 0 : actions.offsetHeight + parseFloat(getComputedStyle(actions).marginTop)) + parseFloat(cs.paddingBottom);
  const availH = vh - top - below - 2 * pad - 8; // 8: karo gölgesi
  const byH = availH / (rows * TILE_RATIO + GAP_RATIO * (rows - 1));

  const min = vh <= 680 ? 36 : TILE_MIN;   // KEL-19/80: kısa ekranda (iPhone SE) sayfa taşmasın
  const tw = Math.max(min, Math.floor(Math.min(byW, byH, TILE_MAX)));
  return { tw, th: Math.round(tw * TILE_RATIO), gap: Math.max(4, Math.round(tw * GAP_RATIO)), pad };
}

function renderTiles({ animate = false } = {}) {
  const box = $("tiles");
  // FLIP: eski konumları ölç
  const before = new Map();
  if (animate) box.querySelectorAll(".tile").forEach((b) => before.set(b.dataset.id, b.getBoundingClientRect()));

  box.replaceChildren();
  const remaining = G.tiles.filter((t) => !t.used);
  box.style.display = remaining.length ? "" : "none"; // önce görünür yap, sonra ölç
  const { tw, th, gap, pad } = tileSize();
  box.style.setProperty("--cols", G.cols);
  box.style.setProperty("--tw", tw + "px");
  box.style.setProperty("--th", th + "px");
  box.style.setProperty("--tf", Math.round(tw * 0.52) + "px");
  box.style.setProperty("--ts", Math.max(9, Math.round(tw * 0.17)) + "px");
  box.style.gap = gap + "px";
  box.style.padding = pad + "px";
  box.style.gridTemplateRows = `repeat(${G.rows}, var(--th))`;
  // Sürükleme sırasında seçilen harfleri birleştiren çizgi
  const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
  svg.classList.add("trail");
  svg.append(document.createElementNS("http://www.w3.org/2000/svg", "polyline"));
  box.append(svg);
  const sh = el("button", "shuffle-btn", "🔀");
  sh.type = "button"; sh.title = "Karıştır"; sh.setAttribute("aria-label", "Harfleri karıştır");
  sh.addEventListener("click", shuffleTiles);
  box.append(sh);
  const glowing = G.glowId !== undefined && Date.now() < G.glowUntil ? G.glowId : -1;
  remaining.forEach((t) => {
    const b = el("button", "tile");
    b.dataset.id = t.id;
    const p = G.pos[t.id];
    if (p) {
      b.style.gridRow = p.r + 1; b.style.gridColumn = p.c + 1;
    }
    b.append(document.createTextNode(t.letter), el("sub", null, String(t.points)));
    if (G.selected.includes(t.id)) b.classList.add("selected");
    if (t.id === glowing) b.classList.add("glow");
    box.append(b);
  });
  showFinger();

  // FLIP: yeni konuma koy, eski konumdan kayarak gelsin
  if (animate && before.size) {
    const moved = [];
    box.querySelectorAll(".tile").forEach((b) => {
      const old = before.get(b.dataset.id);
      if (!old) return;
      const now = b.getBoundingClientRect();
      const dx = old.left - now.left, dy = old.top - now.top;
      if (Math.abs(dx) < 1 && Math.abs(dy) < 1) return;
      b.style.transition = "none";
      b.style.transform = `translate(${dx}px, ${dy}px)`;
      moved.push(b);
    });
    requestAnimationFrame(() => requestAnimationFrame(() => moved.forEach((b) => {
      b.style.transition = "transform 0.25s ease";
      b.style.transform = "";
      b.addEventListener("transitionend", () => (b.style.transition = ""), { once: true });
    })));
  }
}

function currentString() {
  return G.selected.map((id) => G.tiles[id].letter).join("");
}

function renderCurrent(state) {
  const c = $("current");
  c.className = "current" + (state ? " " + state : "");
  c.textContent = currentString();
  document.querySelectorAll(".tile").forEach((b) => b.classList.toggle("selected", G.selected.includes(+b.dataset.id)));
  drawTrail();
}

function drawTrail() {
  const box = $("tiles");
  const line = box.querySelector(".trail polyline");
  if (!line) return;
  const base = box.getBoundingClientRect();
  const pts = G.selected
    .map((id) => box.querySelector(`.tile[data-id="${id}"]`))
    .filter(Boolean)
    .map((b) => {
      const r = b.getBoundingClientRect();
      return `${r.left + r.width / 2 - base.left},${r.top + r.height / 2 - base.top}`;
    });
  line.setAttribute("points", pts.join(" "));
}

// ---- Parmakla / fareyle sürükleyerek harf seçme ----
// Bir harfe basılı tut, diğer harflerin üzerinden geçir, bırakınca kelime kontrol edilir.
// Geri gitmek için bir önceki harfe dönmen yeterli. Tek tek dokunmak da hâlâ çalışır.
const tilesBox = $("tiles");
let drag = null;

function tileAt(x, y) {
  for (const b of tilesBox.querySelectorAll(".tile:not(.used)")) {
    const r = b.getBoundingClientRect();
    // Kenarlardan %10 içeride algıla (çapraz geçiş olmadığı için geniş alan yeterli)
    const ix = r.width * 0.1, iy = r.height * 0.1;
    if (x > r.left + ix && x < r.right - ix && y > r.top + iy && y < r.bottom - iy) return +b.dataset.id;
  }
  return null;
}

tilesBox.addEventListener("pointerdown", (e) => {
  if (!G || G.done || G.locked) return;
  const b = e.target.closest(".tile");
  if (!b || b.classList.contains("used")) return;
  e.preventDefault();
  tilesBox.setPointerCapture(e.pointerId);
  const id = +b.dataset.id;
  const pos = G.selected.indexOf(id);
  drag = { id, moved: false, tapRemove: pos >= 0 };
  tilesBox.querySelector(".finger")?.classList.add("away");   // oyuncu deniyor, parmak çekilsin
  if (pos >= 0) G.selected.splice(pos + 1); // seçili harften devam et
  else { G.selected.push(id); Sfx.tap(G.selected.length - 1); }
  renderCurrent();
});

tilesBox.addEventListener("pointermove", (e) => {
  if (!drag) return;
  const id = tileAt(e.clientX, e.clientY);
  if (id === null || id === G.selected.at(-1)) return;
  if (id === G.selected.at(-2)) { G.selected.pop(); Sfx.undo(); }   // geri sürükleme = son harfi bırak
  else if (!G.selected.includes(id) && (!G.selected.length || isAdjacent(G.selected.at(-1), id))) {
    G.selected.push(id);
    Sfx.tap(G.selected.length - 1);
  }
  else if (!G.selected.includes(id) && G.selected.length) {
    const mid = tileBetween(G.selected.at(-1), id);   // atlanan ara karo
    if (mid === null || G.selected.includes(mid)) return;
    G.selected.push(mid, id);
    Sfx.tap(G.selected.length - 2); Sfx.tap(G.selected.length - 1);
  }
  else return;
  drag.moved = true;
  renderCurrent();
});

function endDrag() {
  if (!drag) return;
  const d = drag;
  drag = null;
  tilesBox.querySelector(".finger")?.classList.remove("away");
  if (!d.moved) {
    // Sürüklemeden bırakıldı: klasik dokunma davranışı
    if (d.tapRemove) { G.selected.splice(G.selected.indexOf(d.id)); Sfx.undo(); }
    return evaluate();
  }
  const cur = currentString();
  const match = G.words.find((w) => !w.solved && w.key === cur);
  if (match) return solve(match);
  if (!cur) return renderCurrent();
  G.locked = true;
  noteWrong(cur);
  Sfx.wrong();
  renderCurrent("wrong");
  setTimeout(() => { G.selected = []; G.locked = false; renderCurrent(); }, 450);
}
tilesBox.addEventListener("pointerup", endDrag);
tilesBox.addEventListener("pointercancel", endDrag);

function tapTile(id) {
  if (G.done || G.locked) return;
  const pos = G.selected.indexOf(id);
  if (pos >= 0) { G.selected.splice(pos); Sfx.undo(); } // seçili karoya dokununca o noktadan sonrasını geri al
  else { G.selected.push(id); Sfx.tap(G.selected.length - 1); }
  evaluate();
}

function evaluate() {
  const cur = currentString();
  renderCurrent();
  if (!cur) return;
  const open = G.words.filter((w) => !w.solved);
  const match = open.find((w) => w.key === cur);
  if (match) return solve(match);

  // Hiçbir kelime bu harflerle başlamıyorsa nazikçe uyar ve temizle
  if (!open.some((w) => w.key.startsWith(cur))) {
    G.locked = true;
    noteWrong(cur);
    Sfx.wrong();
    renderCurrent("wrong");
    setTimeout(() => { G.selected = []; G.locked = false; renderCurrent(); }, 450);
  }
}

// KEL-56: yanlış denemeyi say (sonraki bulunan kelimeye yazılır) ve metnini sakla
function noteWrong(text) {
  G.wrongSinceSolve++;
  if (G.wrongGuesses.size < 30 && text) G.wrongGuesses.add(text);
}

// Bölüm isteğine kaba platform ve PWA bilgisi (IP / cihaz kimliği gönderilmez)
function platformName() {
  const ua = navigator.userAgent;
  const ios = /iphone|ipad|ipod/i.test(ua) || (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
  return ios ? "ios" : /android/i.test(ua) ? "android" : "desktop";
}
function statsQuery() {
  const plat = platformName();
  const pwa = matchMedia("(display-mode: standalone)").matches || navigator.standalone === true;
  return `?plat=${plat}${pwa ? "&pwa=1" : ""}`;
}

function solve(w) {
  const now = Date.now();
  w.wrongBefore = G.wrongSinceSolve;
  G.wrongSinceSolve = 0;
  Sfx.correct();
  // Aralıklı tekrar için: bu kelimeyi bulmak ne kadar sürdü?
  w.seconds = Math.round((now - Math.max(G.start, G.lastSolve)) / 1000);
  w.solvedAtMs = now - G.start;   // duraklatmalar G.start'a eklendiği için hariç
  G.combo = now - G.lastSolve < COMBO_WINDOW ? G.combo + 1 : 0;
  G.lastSolve = now;
  G.lastProgress = now;
  G.nextAutoHint = now + AUTO_HINT_FIRST;
  $("btn-letter").classList.remove("attention");

  const base = G.selected.reduce((s, id) => s + G.tiles[id].points, 0) * 10;
  const mult = 1 + Math.min(G.combo, 4) * 0.25;
  const pts = G.kind === "duel" ? 0 : Math.round(base * mult);   // düello puan yazmaz
  // KEL-79: anlamı gizli gelen tekrar kelimesini ipucusuz bulmak = hatırlamak
  w.recalled = w.isReview && !w.clue && !w.hinted;
  G.wordPoints += pts + (w.recalled ? RECALL_BONUS : 0);
  G.guide = false;

  // Kullanılan karoları uçur
  const used = G.selected.slice();
  used.forEach((id) => {
    G.tiles[id].used = true;
    document.querySelector(`.tile[data-id="${id}"]`)?.classList.add("used");
  });
  G.selected = [];
  w.solved = true;
  w.asking = (G.kind === "article" || G.kind === "duel") && ["der", "die", "das"].includes(w.article);

  renderCurrent("right");
  $("current").textContent = w.key;
  if (G.combo > 0) {
    $("combo").textContent = `🔥 Kombo x${mult.toFixed(2).replace(/\.?0+$/, "")}`;
    setTimeout(() => ($("combo").textContent = ""), 1800);
  }
  // Kalan karoları boşluksuz yeniden diz ve kayarak yerlerine götür (KEL-37).
  // Her açık kelime yine komşu bir yol olarak kalır, yani sürükleyerek yazılabilir.
  setTimeout(() => { layoutTiles(); renderTiles({ animate: true }); renderCurrent(); }, 350);

  renderSlots();
  updateScore();
  bump("g-score");

  if (!G.words.every((x) => x.solved)) return queuePopup(w, pts);
  G.done = true;
  stopGame();
  if (G.kind === "puzzle") {   // KEL-86
    hidePopup();
    showLastWord(w, pts);
    finishPuzzle();
    return;
  }
  if (G.kind === "duel") {   // KEL-142: son artikel sorulmadan da saklanır, uygulama kapansa sonuç kaybolmaz
    G.duelMs = roundClock(G);
    storeDuel(G);
    if (G.popupQueue.length || G.asking || w.asking) return queuePopup(w, pts);
    hidePopup();
    showLastWord(w, pts);
    finishDuel();
    return;
  }
  G.result = buildResult();   // hemen saklanır: pencereler açıkken uygulama kapansa da kaybolmaz (KEL-77)
  storePending(G.result);
  if (G.popupQueue.length || G.asking || w.asking) return queuePopup(w, pts);   // artikel avı: önce son artikel de seçilsin
  hidePopup();
  showLastWord(w, pts);
  finishLevel();
}

// ---- Dinle ve bul (KEL-82) ----
function sayWord(w) {
  Speech.speak((w.article ? w.article + " " : "") + w.german);   // oyuncu dokundu: "Kelimeyi oku" kapalı olsa da çalar
}
// Bölüm başında ve her kelimeden sonra sıradaki kelime kendiliğinden okunur
function sayNext() {
  if (!soundOn || G?.kind !== "listen" || G.muted || G.done || !$("screen-game").classList.contains("active")) return;
  const w = G.words.find((x) => !x.solved);
  if (w) sayWord(w);
}
// Sesi açamayan oyuncu takılmasın: anlamlar yazılır, bölüm normal oynanır
function readInstead() {
  if (!G || G.done || G.muted) return;
  G.muted = true;
  G.words.forEach((w) => { if (!w.solved) w.clue = true; });
  $("screen-game").classList.remove("listen");
  renderSlots();
  renderTiles();
  toast("Türkçe anlamlar açıldı, okuyarak devam et 👍", 2600);
}
$("btn-mute").addEventListener("click", readInstead);

// ---- Bulunan kelime penceresi (KEL-81) ----
// Her zaman ekranın ortasında açılır. Ekranda herhangi bir yere dokununca kapanır; dokunulan karo da seçilir, oyuncu beklemez.
let popupTimer = 0;
function queuePopup(w, pts) {
  G.popupQueue.push({ w, pts });
  if (!G.popupBusy) nextPopup();
  else if (!G.asking) closePopup();   // hızlı oyuncu: önceki pencere beklemeden yerini bıraksın
}

function hidePopup() {
  clearTimeout(popupTimer);
  $("word-popup").classList.add("hidden");
}
function closePopup() {
  if (!G?.popupBusy || G.asking) return;
  hidePopup();
  nextPopup();
}
document.addEventListener("pointerdown", () => {
  if (G?.popupBusy && $("screen-game").classList.contains("active")) closePopup();
}, true);

function nextPopup() {
  const item = G.popupQueue.shift();
  if (!item) {
    G.popupBusy = false;
    if (G.readSince) { G.readMs += Date.now() - G.readSince; G.readSince = 0; }
    if (G.done && !G.finishing) G.kind === "duel" ? finishDuel() : finishLevel();
    else sayNext();
    return;
  }
  G.popupBusy = true;
  if (G.kind === "duel" && !G.readSince) G.readSince = Date.now();   // okumak zaman kaybettirmez
  $("toast").classList.add("hidden");   // KEL-19: bölüm başı ipucu bulunan kelimenin üstünü kapatmasın
  if (item.w.asking) askArticle(item);
  else openPopup(item);
}

function fillWord({ w, pts }, ids) {
  $(ids.cefr).textContent = w.cefr + (w.isHard ? " · zorlandığın kelime 💪" : w.isReview ? " · tekrar" : " · yeni kelime");
  const art = $(ids.article);
  art.className = "art " + articleClass(w);
  art.textContent = w.article || (w.type === "V" ? "(fiil)" : w.type === "A" ? "(sıfat/zarf)" : "");
  $(ids.word).textContent = w.german;
  $(ids.turkish).textContent = w.turkish;
  $(ids.recall).textContent = [
    w.articlePick ? (w.articlePick === w.article ? "🎨 Artikel doğru" + (pts ? ", puan ×2" : "!") : "") : "",
    w.recalled ? "Hatırladın! 💪" + (RECALL_BONUS ? ` +${RECALL_BONUS}` : "") : "",
  ].filter(Boolean).join(" · ");
  $(ids.points).textContent = pts ? `+${pts} puan` : "";
}
const POPUP_IDS = { cefr: "wp-cefr", article: "wp-article", word: "wp-word", turkish: "wp-turkish", recall: "wp-recall", points: "wp-points" };

function openPopup(item) {
  const { w } = item, p = $("word-popup");
  p.className = "word-popup " + (w.article || w.type);
  fillWord(item, POPUP_IDS);
  const wrong = w.articlePick && w.articlePick !== w.article;
  $("wp-wrong").textContent = wrong ? `✗ ${w.articlePick} değil, ${w.article} · tekrar gelecek` : "";
  $("wp-ask").classList.add("hidden");
  // Pencere kapalıysa kelime sadece okunur. Artikel avında yanlış cevabın doğrusu yine gösterilir.
  if (!popupOn && !wrong) {
    hidePopup();
    speak(w);
    popupTimer = setTimeout(closePopup, G.kind === "listen" ? 1500 : 0);   // dinlemede sıradaki kelime bunun üstüne okunmasın
    return;
  }
  placePopup();
  speak(w);
  popupTimer = setTimeout(closePopup, POPUP_MS);
}

// Yeri CSS'te: ekranın tam ortası. Burada sadece küçük ekrana sığdırılır.
function placePopup() {
  const p = $("word-popup");
  p.classList.remove("compact");
  p.style.removeProperty("--ps");
  const room = window.innerHeight - 24;
  if (p.offsetHeight > room) p.classList.add("compact");
  if (p.offsetHeight > room) p.style.setProperty("--ps", (room / p.offsetHeight).toFixed(3));
}

// ---- Artikel avı (KEL-82) ----
function askArticle(item) {
  const { w } = item;
  G.asking = item;
  const p = $("word-popup");
  p.className = "word-popup ask O";
  fillWord(item, POPUP_IDS);
  $("wp-article").className = "art";
  $("wp-article").textContent = "___";
  $("wp-recall").textContent = $("wp-points").textContent = $("wp-wrong").textContent = "";
  $("wp-ask").classList.remove("hidden");
  placePopup();
}
$("wp-ask").addEventListener("click", (e) => {
  const b = e.target.closest("button[data-a]");
  if (!b || !G?.asking) return;
  e.stopPropagation();   // aynı dokunuş pencereyi kapatmasın
  const item = G.asking, { w } = item;
  G.asking = null;
  w.asking = false;
  w.articlePick = b.dataset.a;
  if (w.articlePick === w.article) { G.wordPoints += item.pts; item.pts *= 2; Sfx.coin(); } else Sfx.wrong();
  const now = Date.now();
  G.lastProgress = now;
  G.nextAutoHint = now + AUTO_HINT_FIRST;
  if (G.done && G.result) {
    G.result.body.results = resultWords();
    storePending(G.result);
  } else if (G.done && G.kind === "duel") storeDuel(G);
  renderSlots();
  updateScore();
  openPopup(item);
});

// Bölümün son kelimesi: ayrı pencere yerine sonuç kartının ilk hali. Kayıt bitince aynı kart sonuca dönüşür.
const LAST_WORD_MS = 1300;
function showLastWord(w, pts) {
  fillWord({ w, pts }, { cefr: "dl-cefr", article: "dl-article", word: "dl-word", turkish: "dl-turkish", recall: "dl-recall", points: "dl-points" });
  document.querySelector("#level-done .done-card").classList.add("intro");
  $("toast").classList.add("hidden");
  $("level-done").classList.remove("hidden");
  G.introUntil = Date.now() + (popupOn ? LAST_WORD_MS : 0);
  speak(w);
}

// ---- İpuçları ----
async function spend(amount, sessionId) {
  if (player.coins < amount) {
    toast(`Yeterli altının yok (🪙${amount} gerekli). Bölüm bitirerek altın kazan!`);
    return false;
  }
  try {
    const r = await api("/players/me/spend", { method: "POST", body: { amount, sessionId } });
    player.coins = r.coins;
    Sfx.coin();
    setPill("g-coins", player.coins);
    bump("g-coins");
    return true;
  } catch (err) {
    toast(err.message);
    if (err.status === 400) loadConfig();   // fiyat panelden değişmiş olabilir
    return false;
  }
}

function giveMeaningHint() {
  const w = G.words.find((x) => !x.solved && !x.clue);
  if (!w) return false;
  w.clue = true;
  w.clueNew = true;
  w.hinted = true;
  renderSlots();
  renderTiles();   // anlam satırı yer açtıysa karolar yeniden sığdırılır
  return true;
}

function giveLetterHint() {
  const open = G.words.filter((x) => !x.solved && x.revealed.size < x.letters.length - 1);
  if (!open.length) return false;
  // en az açılmış kelimeye, soldan sıradaki harfi aç
  open.sort((a, b) => a.revealed.size / a.letters.length - b.revealed.size / b.letters.length);
  const w = open[0];
  let i = 0;
  while (w.revealed.has(i)) i++;
  w.revealed.add(i);
  w.hintLetters = (w.hintLetters || 0) + 1;
  w.hinted = true;
  w.clue = true; // harf açılınca anlamı da göster
  renderSlots();
  renderTiles();
  glowLetter(w.letters[i], G.plan[w.idx]?.[i]);
  return true;
}

function glowLetter(letter, plannedId) {
  const tile = (plannedId !== undefined && !G.tiles[plannedId].used ? G.tiles[plannedId] : null)
    || G.tiles.find((t) => !t.used && t.letter === letter && !G.selected.includes(t.id));
  if (!tile) return;
  // Yeniden dizilimde de doğru karo parlasın diye kimliğini sakla
  G.glowId = tile.id;
  G.glowUntil = Date.now() + 4000;
  const b = document.querySelector(`.tile[data-id="${tile.id}"]`);
  b?.classList.add("glow");
  setTimeout(() => document.querySelector(`.tile[data-id="${tile.id}"]`)?.classList.remove("glow"), 4000);
}

$("btn-meaning").addEventListener("click", async () => {
  if (!G.words.some((x) => !x.solved && !x.clue)) return toast("Tüm Türkçe anlamlar zaten açık 👍");
  if (await spend(HINT_MEANING_COST, G.sessionId)) { giveMeaningHint(); G.hintsUsed++; resetIdle(); }
});

$("btn-letter").addEventListener("click", async () => {
  if (!G.words.some((x) => !x.solved && x.revealed.size < x.letters.length - 1)) return toast("Açılacak harf kalmadı, sen yapabilirsin! 💪");
  if (await spend(HINT_LETTER_COST, G.sessionId)) { giveLetterHint(); G.hintsUsed++; resetIdle(); }
});

// 🔀 Karıştır: karo ızgarasının köşesindeki küçük düğme (renderTiles her çizimde ekler)
function shuffleTiles() {
  if (!G || G.done || G.locked) return;
  G.shuffles++;
  G.selected = [];
  layoutTiles();
  renderTiles({ animate: true });
  renderCurrent();
}

function resetIdle() {
  G.nextAutoHint = Date.now() + AUTO_HINT_REPEAT;
  document.querySelectorAll(".action.attention").forEach((b) => b.classList.remove("attention"));
}

// Oyuncu uzun süre ilerleme kaydedemezse ücretsiz otomatik ipucu
// Hız bölümü (KEL-105): kalan süre başlığın altında durur, karolardan yer almaz. Bitince sadece ödül kaçar.
function showCountdown() {
  if (!G?.data.timeLimit) return;
  const left = Math.ceil(G.data.timeLimit - (Date.now() - G.start) / 1000);
  $("g-stage").textContent = left > 0 ? "⏱️ " + clock(left * 1000) : "⏱️ 0:00";
  $("g-stage").classList.toggle("hurry", left > 0 && left <= 10);
  if (left <= 0 && !G.timeUp) {
    G.timeUp = true;
    toast("Süre doldu, sorun değil! Bölümü rahatça bitir 👍", 3000);
  }
}

function tick() {
  if (!G || G.done || G.pausedAt || G.asking) return;
  const now = Date.now();
  if (G.puzzleStart) $("g-stage").textContent = "⏱️ " + clock(roundClock(G));
  showCountdown();
  const idle = now - G.lastProgress;
  if (idle > 15000) $("btn-letter").classList.add("attention");
  if (now >= G.nextAutoHint) {
    const ok = giveMeaningHint() || giveLetterHint();
    if (ok) toast("Biraz takıldın gibi, sana hediye bir ipucu 🎁", 2600);
    G.nextAutoHint = now + AUTO_HINT_REPEAT;
  }
}

// ---- Bölüm sonucu: önce cihaza, sonra sunucuya (KEL-77) ----
const PENDING_KEY = "ko-pending";
const SEND_TIMEOUT = 15000;
const sending = new Map();   // aynı sonuç aynı anda iki kez gönderilmesin

function readPending() {
  try { return JSON.parse(localStorage.getItem(PENDING_KEY)) || []; } catch { return []; }
}
function writePending(list) {
  try { if (list.length) localStorage.setItem(PENDING_KEY, JSON.stringify(list)); else localStorage.removeItem(PENDING_KEY); }
  catch { /* depolama kapalı ya da dolu: sonuç yine de hemen gönderilir */ }
}
const dropPending = (id) => writePending(readPending().filter((x) => x.body.sessionId !== id));
const storePending = (entry) => writePending([...readPending().filter((x) => x.body.sessionId !== entry.body.sessionId), entry].slice(-20));

function buildResult() {
  return {
    playerId: player.id, level: G.level,
    body: { sessionId: G.sessionId, hintsUsed: G.hintsUsed, seconds: Math.round((Date.now() - G.start) / 1000),
            shufflesUsed: G.shuffles, wrongGuesses: [...G.wrongGuesses],
            muted: !!G.muted, results: resultWords() },
  };
}
function resultWords() {
  return G.words.map((w) => ({ wordId: w.id, hinted: w.hinted, seconds: w.seconds, solvedAtMs: w.solvedAtMs,
                               hintLetters: w.hintLetters || 0, wrongBefore: w.wrongBefore || 0, article: w.articlePick }));
}

// Döner: { r } kaydedildi · { saved } daha önce kaydedilmiş · { rejected } sunucu kabul etmedi · { offline } sonra denenecek
function sendResult(entry) {
  const id = entry.body.sessionId;
  if (!sending.has(id)) sending.set(id, postResult(entry).finally(() => sending.delete(id)));
  return sending.get(id);
}
async function postResult(entry) {
  const abort = new AbortController();
  const timer = setTimeout(() => abort.abort(), SEND_TIMEOUT);
  try {
    const r = await api(`/levels/${entry.level}/complete`, { method: "POST", body: entry.body, signal: abort.signal });
    dropPending(entry.body.sessionId);
    player = r.player;
    return { r };
  } catch (err) {
    if (err.status === 409) {   // cevap yolda kaybolmuş, sonuç zaten kayıtlı
      try { player = await api("/players/me"); } catch { return { offline: true }; }
      dropPending(entry.body.sessionId);
      return { saved: true, stars: err.data?.stars ?? player.stars[entry.level] ?? 1, score: err.data?.score };
    }
    if (err.status === 400) { dropPending(entry.body.sessionId); return { rejected: err.message }; }
    return { offline: true };
  } finally { clearTimeout(timer); }
}

// Bekleyen sonuçları gönderir: açılışta, haritada, yeni bölümden önce, internet gelince ve 30 saniyede bir
async function flushPending() {
  if (!player) return;
  for (const entry of readPending().filter((x) => x.playerId === player.id)) {
    const current = G?.result?.body.sessionId === entry.body.sessionId;
    if (current && !G.offline) continue;   // bölüm sonu akışı zaten gönderecek
    if (current && !$("level-done").classList.contains("hidden")) { await finishLevel(); continue; }
    const res = await sendResult(entry);
    if (!player || res.offline) return;
    if (current) G.offline = false;
    if (res.rejected) { toast(`Bölüm ${entry.level} kaydedilemedi: ${res.rejected}`, 4000); continue; }
    toast(`✅ Bölüm ${entry.level} kaydedildi` + (res.r ? `: +${res.r.score} puan` : ""), 3000);
    if ($("screen-map").classList.contains("active")) openMap();
    else if ($("screen-game").classList.contains("active")) { setPill("g-coins", player.coins); updateScore(); }
  }
}
addEventListener("online", () => { flushPending(); flushDuels(); });
setInterval(() => { if (!document.hidden) { flushPending(); flushDuels(); } }, 30000);

// ---- Bölüm sonu ----
async function finishLevel() {
  const g = G;
  g.finishing = true;
  const res = await sendResult(g.result);
  const wait = (g.introUntil || 0) - Date.now();
  if (wait > 0) await new Promise((ok) => setTimeout(ok, wait));   // son kelime okunabilsin
  if (!player) $("level-done").classList.add("hidden");   // oturum kapandı, giriş ekranı açık
  if (G !== g || !player) return;   // oyuncu bu arada başka bölüme geçti ya da oturum kapandı
  if (res.rejected) {
    $("level-done").classList.add("hidden");
    openMap();
    toast("Sonuç kaydedilemedi: " + res.rejected, 4000);
    return;
  }
  g.offline = !!res.offline;
  showLevelDone(res);
}

$("btn-retry").addEventListener("click", async (e) => {
  const btn = e.currentTarget;
  btn.disabled = true;
  btn.textContent = "Gönderiliyor…";
  await finishLevel();
  btn.disabled = false;
  btn.textContent = "🔄 Tekrar dene";
  if (G?.offline) toast("Hâlâ bağlantı yok. Sonucun bu cihazda saklı, merak etme.", 3000);
});

function showLevelDone(res) {
  const firstShow = !G.celebrated;
  G.celebrated = true;
  document.querySelector("#level-done .done-card").classList.remove("intro");
  const offline = !!res.offline;
  // Daha önce kaydedilmiş sonuçta ayrıntı yok, sadece yıldız ve toplam puan bilinir
  const r = res.r || { stars: res.stars || 0, score: res.score };
  $("done-offline").classList.toggle("hidden", !offline);
  $("done-stars").classList.toggle("hidden", offline);
  $("done-score").classList.toggle("hidden", offline || r.score == null);
  $("done-score").classList.toggle("only-total", !res.r);
  if (!offline) {
    setPill("g-score", player.score);
    setPill("g-coins", player.coins);
  }

  const stars = $("done-stars");
  stars.replaceChildren();
  for (let i = 1; i <= 3; i++) stars.append(el("span", i <= r.stars ? "" : "off", "⭐"));
  if (res.r) {
    $("d-words").textContent = r.wordPoints;
    $("d-recall").textContent = r.recallBonus;
    $("d-recall-row").classList.toggle("hidden", !r.recallBonus);
    $("d-bonus").textContent = r.levelBonus + r.stars * 20;
    $("d-speed").textContent = r.speedBonus;
    $("d-coins").textContent = "+" + r.coinsEarned + " 🪙";
    const late = r.kind === "speed" && r.retry;   // ödül daha önce alındıysa satır görünmez
    $("d-kind-row").classList.toggle("hidden", !r.kindReward && !late);
    $("d-kind-label").textContent = r.kind === "exam" ? "👑 Sınav sandığı" : late ? "⏱️ Süre doldu, ödül için tekrar dene" : r.kind === "speed" ? "⏱️ Zamanında bitirdin" : `${KINDS[r.kind]?.icon || ""} Özel bölüm ödülü`;
    $("d-kind").textContent = late ? "" : "+" + r.kindReward + " 🪙";
  }
  $("star-rules").replaceChildren(...(res.r ? starRules(r) : []));
  $("d-total").textContent = r.score ?? "";
  renderDoneDaily(r.daily);
  noteMilestone(r.daily);
  if (r.inviteReward) toast(`🎁 Davet ödülü: +${r.inviteReward} 🪙`, 4000);   // KEL-140
  if (r.worldDone) worldDone = worldIndex(G.level);
  // Bonus tur (KEL-17): varsa "Sonraki bölüm" yerine önce der/die/das turu önerilir
  $("btn-quiz").classList.toggle("hidden", !r.quiz);
  $("btn-next").classList.toggle("hidden", offline || !!r.quiz);   // sonuç kaydedilmeden sonraki bölüm kilitli

  const ul = $("done-words");
  ul.replaceChildren();
  G.words.forEach((w) => {
    const li = el("li");
    const de = el("span");
    if (w.article) de.append(el("b", "art " + w.article, w.article + " "));
    de.append(el("b", null, w.german));
    const tr = el("span", "tr", w.turkish);
    if (w.hinted || w.seconds > 45 || (w.articlePick && w.articlePick !== w.article)) tr.append(el("small", "again", " 🔁 tekrar gelecek"));
    li.append(de, tr);
    li.addEventListener("click", () => speak(w));
    ul.append(li);
  });
  $("level-done").classList.remove("hidden");
  if (firstShow) { confetti(); Sfx.levelUp(); }
  if (r.daily?.rewardGranted || r.daily?.tiers?.some((t) => t.granted)) setTimeout(() => Sfx.coin(), 900);
  if (!offline && !celebrating()) setTimeout(() => window.offerInstall?.("level-done"), 1800);
}

$("btn-next").addEventListener("click", () => {
  $("level-done").classList.add("hidden");
  askName(() => goLevel(G.level + 1));
});
$("btn-done-map").addEventListener("click", () => {
  $("level-done").classList.add("hidden");
  askName(openMap);
});

function confetti() {
  const box = $("confetti");
  const colors = ["#ff3b6b", "#2f80ff", "#12c26b", "#ffd200", "#9b51e0", "#ff9f1c"];
  for (let i = 0; i < 80; i++) {
    const c = el("div", "confetto");
    c.style.left = Math.random() * 100 + "vw";
    c.style.background = colors[i % colors.length];
    c.style.animationDuration = 1.8 + Math.random() * 1.8 + "s";
    c.style.animationDelay = Math.random() * 0.6 + "s";
    box.append(c);
    setTimeout(() => c.remove(), 4500);
  }
}

// KEL-19: en uzun kelimenin kutuları dar ekrana sığmazsa kutuları o satıra sığacak kadar küçült
function fitSlots() {
  const box = $("slots");
  box.classList.remove("fit");
  box.style.removeProperty("--bw");
  const rows = [...box.querySelectorAll(".slot-row")];
  if (!rows.length) return;
  const avail = box.clientWidth;
  // Yanda 84 pikselden az yer kalıyorsa ya da anlam iki satıra sığmıyorsa o kelimenin anlamı alta iner
  rows.forEach((r) => {
    const c = r.querySelector(".slot-clue") || r.parentElement.querySelector(".slot-clue");
    if (!c) return;
    c.classList.remove("below");
    r.append(c);
    if (c.offsetWidth < 84 && c.scrollWidth > c.clientWidth || r.scrollWidth > avail || c.offsetHeight > 34) { c.classList.add("below"); r.after(c); }
  });
  const widest = rows.reduce((a, r) => (r.scrollWidth > a.scrollWidth ? r : a));
  if (widest.scrollWidth <= avail) return;
  const n = widest.querySelectorAll(".box").length;
  const boxW = widest.querySelector(".box").offsetWidth;
  const gap = parseFloat(getComputedStyle(widest).columnGap) || 0;
  const others = widest.scrollWidth - n * boxW - (n - 1) * gap;   // artikel, seviye etiketi
  const bw = Math.max(14, Math.floor((avail - others - (n - 1) * 2 - 4) / n));
  box.style.setProperty("--bw", bw + "px");
  box.classList.add("fit");
}

// Ekran boyutu değişince karoları yeniden ölçekle (döndürme, iOS adres çubuğu, pencere)
let resizeRaf = 0;
function onViewportChange() {
  cancelAnimationFrame(resizeRaf);
  resizeRaf = requestAnimationFrame(() => {
    if (G && $("screen-game").classList.contains("active") && !drag) { fitSlots(); renderTiles(); renderCurrent(); }
  });
}
window.addEventListener("resize", onViewportChange);
window.addEventListener("orientationchange", onViewportChange);
window.visualViewport?.addEventListener("resize", onViewportChange);

// ---- Klavye desteği (bilgisayarda) ----
document.addEventListener("keydown", (e) => {
  if (!G || !$("screen-game").classList.contains("active") || G.done) return;
  if (e.target.closest?.("input, textarea, select")) return;   // geri bildirim yazarken harfler karolara gitmesin
  if (e.key === "Backspace") { if (G.selected.pop() !== undefined) Sfx.undo(); renderCurrent(); e.preventDefault(); return; }
  if (e.key === "Escape") { G.selected = []; renderCurrent(); return; }
  if (e.key.length !== 1) return;
  const k = e.key === "ß" ? "ß" : e.key.toLocaleUpperCase("de-DE");
  // Görüntü sırasına göre ilk uygun karoyu seç
  const btn = [...document.querySelectorAll(".tile:not(.used)")].find(
    (b) => !G.selected.includes(+b.dataset.id) && G.tiles[+b.dataset.id].letter === k
  );
  if (btn) tapTile(+btn.dataset.id);
});

// ---------------- PWA: kurulum ve güncelleme (KEL-33) ----------------
(function pwa() {
  const isStandalone = matchMedia("(display-mode: standalone)").matches || navigator.standalone === true;
  const isIOS = /iphone|ipad|ipod/i.test(navigator.userAgent) ||
    (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);
  const installBtns = document.querySelectorAll(".install-btn");
  const showInstall = (on) => installBtns.forEach((b) => b.classList.toggle("hidden", !on));
  let deferredPrompt = null;

  if (!isStandalone) {
    // Android / Chrome / Edge: tarayıcı yüklemeye hazır olduğunda buton görünür
    addEventListener("beforeinstallprompt", (e) => {
      e.preventDefault();
      deferredPrompt = e;
      showInstall(true);
    });
    // iPhone Safari'de yükleme olayı yok: buton talimatı açar
    if (isIOS) showInstall(true);
  }
  addEventListener("appinstalled", () => {
    deferredPrompt = null; showInstall(false); hideSheet();
    localStorage.removeItem(DISMISS_KEY);
    toast("📲 Uygulama yüklendi!");
  });

  async function install() {
    if (deferredPrompt) {
      deferredPrompt.prompt();
      const { outcome } = await deferredPrompt.userChoice;
      deferredPrompt = null;
      if (outcome === "accepted") showInstall(false);
    } else if (isIOS) {
      $("ios-install").classList.remove("hidden");
    }
  }
  installBtns.forEach((b) => b.addEventListener("click", install));

  // ---- Kendiliğinden açılan öneri kartı (KEL-47) ----
  const DISMISS_KEY = "ko-install-dismissed"; // {count, at}
  const ua = navigator.userAgent;
  const isMobile = isIOS || /android|mobile/i.test(ua) || matchMedia("(pointer: coarse)").matches;
  // iOS'ta Safari dışı tarayıcılar (Chrome, Firefox, Edge, Instagram/Facebook içi) ana ekrana ekleyemez
  const iosNotSafari = isIOS && /crios|fxios|edgios|opios|instagram|fban|fbav|line\/|gsa\//i.test(ua);
  const visits = +(localStorage.getItem("ko-visits") || 0) + 1;
  localStorage.setItem("ko-visits", visits);
  let shownThisSession = false;

  function canOffer() {
    if (isStandalone || !isMobile || shownThisSession) return false;
    if (!deferredPrompt && !isIOS) return false; // Android'de tarayıcı hazır değilse gösterme
    const d = JSON.parse(localStorage.getItem(DISMISS_KEY) || "null");
    if (d && (d.count >= 3 || Date.now() - d.at < 7 * 864e5)) return false;
    return true;
  }
  function hideSheet() { $("install-prompt").classList.add("hidden"); }
  function offer() {
    shownThisSession = true;
    const yes = $("btn-ip-yes");
    if (iosNotSafari) {
      $("ip-body").textContent = "Yüklemek için bu sayfayı Safari'de aç, sonra Paylaş ⬆︎ → Ana Ekrana Ekle.";
      yes.textContent = "Tamam";
      yes.dataset.mode = "ok";
    } else {
      $("ip-body").textContent = "Tam ekran, daha hızlı, tek dokunuşla aç.";
      yes.textContent = "📲 Yükle";
      yes.dataset.mode = "install";
    }
    $("install-prompt").classList.remove("hidden");
  }
  $("btn-ip-yes").addEventListener("click", () => {
    hideSheet();
    if ($("btn-ip-yes").dataset.mode === "install") install();
    else later();
  });
  function later() {
    const d = JSON.parse(localStorage.getItem(DISMISS_KEY) || "null") || { count: 0 };
    localStorage.setItem(DISMISS_KEY, JSON.stringify({ count: d.count + 1, at: Date.now() }));
  }
  $("btn-ip-later").addEventListener("click", () => { hideSheet(); later(); });

  // reason: "level-done" (ilk bölüm bitince) veya "map" (2. ziyaretten itibaren haritada)
  window.offerInstall = (reason) => {
    if (!canOffer()) return;
    // oyun sırasında asla: sadece bölüm sonu penceresi açıkken veya haritada
    if (reason === "level-done" ? $("level-done").classList.contains("hidden") : !$("screen-map").classList.contains("active")) return;
    if (reason === "map" && visits < 2) return;
    offer();
  };

  $("btn-ios-ok").addEventListener("click", () => $("ios-install").classList.add("hidden"));

  if (!("serviceWorker" in navigator)) return;
  // Sadece "Yenile"ye basılınca sayfayı yenile (ilk kurulumdaki clients.claim oyunu bölmesin)
  let updateRequested = false;
  navigator.serviceWorker.addEventListener("controllerchange", () => {
    if (!updateRequested) return;
    updateRequested = false;
    location.reload();
  });
  const offerUpdate = (worker) => {
    $("update-bar").classList.remove("hidden");
    $("btn-update").onclick = () => { updateRequested = true; worker.postMessage("skip-waiting"); };
  };
  addEventListener("load", async () => {
    try {
      const reg = await navigator.serviceWorker.register("/sw.js");
      if (reg.waiting && navigator.serviceWorker.controller) offerUpdate(reg.waiting);
      reg.addEventListener("updatefound", () => {
        const nw = reg.installing;
        nw?.addEventListener("statechange", () => {
          // İlk kurulumda değil, sadece eski bir sürüm çalışırken bildir
          if (nw.state === "installed" && navigator.serviceWorker.controller) offerUpdate(nw);
        });
      });
      // Uygulama uzun süre açık kalırsa saatte bir yeni sürüm kontrolü
      setInterval(() => reg.update().catch(() => {}), 60 * 60 * 1000);
    } catch (err) { console.warn("Service worker kaydedilemedi", err); }
  });
})();

// ---------------- Başlangıç ----------------
(async function init() {
  const legacyId = localStorage.getItem(LEGACY_KEY);
  loadConfig();
  try {
    if (token) {
      player = await api("/players/me");
      await enterGame(openMap);
      return;
    }
    if (legacyId) {
      // Eski sürüm: sadece oyuncu id'si vardı → bir kez güvenli anahtar al (KEL-40)
      try {
        const r = await api("/players/claim", { method: "POST", body: { playerId: Number(legacyId) } });
        saveSession(r);
        openMap();
        showCodeDialog(r.recoveryCode);
        return;
      } catch (e) {
        if (e.status === 404 || e.status === 403) localStorage.removeItem(LEGACY_KEY);
        else throw e;
        if (e.status === 403) { showLoginForm("recover"); toast(e.message, 4000); }
      }
    }
  } catch (e) {
    if (e.banned) return;   // onBanned giriş ekranını gösterdi
    if (e.status !== 401) {
      // Bağlantı hatası: oturum silinmez, biraz sonra tekrar denenir
      toast("📡 Sunucuya ulaşılamadı, tekrar deneniyor…", 3000);
      setTimeout(() => location.reload(), 4000);
      return;
    }
  }
  show("login");
  if (inviteCode) showInvite();
})();
