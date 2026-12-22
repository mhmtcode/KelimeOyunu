// KelimeOyunu yönetim paneli (KEL-50…60). Kullanıcı verisi hep textContent ile yazılır (XSS yok).
// Yazma isteklerinde X-Admin-Request başlığı zorunlu (CSRF koruması).
"use strict";

// ---------------- Ortak yardımcılar ----------------
const $ = (id) => document.getElementById(id);

/** el("div", {class: "x", onclick: fn}, "metin", childNode, [dizi]) */
function el(tag, attrs, ...children) {
  const n = document.createElement(tag);
  for (const [k, v] of Object.entries(attrs || {})) {
    if (v === null || v === undefined || v === false) continue;
    if (k.startsWith("on") && typeof v === "function") n.addEventListener(k.slice(2), v);
    else if (k === "class") n.className = v;
    else if (k === "value") n.value = v;
    else if (k === "checked") n.checked = !!v;
    else if (k === "dataset") Object.assign(n.dataset, v);
    else if (k === "style") n.style.cssText = v;   // CSSOM: CSP style-src içinde izinli (style özniteliği değil)
    else n.setAttribute(k, v === true ? "" : v);
  }
  add(n, children);
  return n;
}
function add(n, children) {
  for (const c of children.flat(Infinity)) {
    if (c === null || c === undefined || c === false) continue;
    n.append(c instanceof Node ? c : document.createTextNode(String(c)));
  }
  return n;
}
const fmt = new Intl.NumberFormat("tr-TR");
const num = (v) => (v === null || v === undefined ? "–" : fmt.format(v));
const dateFmt = new Intl.DateTimeFormat("tr-TR", { dateStyle: "short", timeStyle: "short", timeZone: "Europe/Berlin" });
const dayFmt = new Intl.DateTimeFormat("tr-TR", { dateStyle: "medium", timeZone: "Europe/Berlin" });
function utc(s) { if (!s) return null; return new Date(/Z|[+-]\d\d:\d\d$/.test(s) ? s : s + "Z"); }
const dt = (s) => (s ? dateFmt.format(utc(s)) : "–");
const day = (s) => (s ? dayFmt.format(utc(s)) : "–");
const iso = (d) => d.toISOString().slice(0, 10);
const TYPE_NAMES = { N: "isim", V: "fiil", A: "sıfat", O: "diğer" };

const NETWORK_ERROR = "Sunucuya ulaşılamadı (ağ hatası). Sayfayı yenile; sürerse tarayıcı eklentilerini (reklam engelleyici) kapat ya da internet bağlantını kontrol et.";
async function api(path, opts = {}) {
  const init = { method: opts.method || "GET", credentials: "same-origin", headers: { "X-Admin-Request": "1" } };
  if (opts.form) init.body = opts.form;
  else if (opts.body !== undefined) { init.headers["Content-Type"] = "application/json"; init.body = JSON.stringify(opts.body); }
  // Ağ hatası ("Failed to fetch"): bağlantı anlık kopmuş olabilir. Sadece okuma (GET) istekleri bir kez daha denenir;
  // yazma istekleri tekrarlanmaz (çift kayıt olmasın).
  let res;
  try { res = await fetch("/api/admin" + path, init); }
  catch (err) {
    if (init.method !== "GET") throw new Error(NETWORK_ERROR);
    await new Promise((r) => setTimeout(r, 700));
    try { res = await fetch("/api/admin" + path, init); }
    catch { console.warn("Admin isteği ağ hatasıyla düştü:", path, err); throw new Error(NETWORK_ERROR); }
  }
  let data = null;
  const text = await res.text();
  try { data = text ? JSON.parse(text) : null; } catch { data = text; }
  if (res.status === 401 && !opts.allow401) {
    if (!location.pathname.startsWith("/admin/login")) location.href = "/admin/login";
    throw new Error("Oturum düştü.");
  }
  if (!res.ok) {
    const msg = (data && (data.error || data.title)) || (typeof data === "string" && data) || `İstek başarısız (${res.status})`;
    const e = new Error(msg); e.status = res.status; e.data = data; throw e;
  }
  return data;
}

let toastTimer;
function toast(msg, kind = "") {
  const t = $("toast");
  t.textContent = msg; t.className = "toast " + kind; t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => (t.hidden = true), kind === "err" ? 6000 : 3500);
}
function fail(e) { toast(e.message || String(e), "err"); }

/** Butona basınca işi yapar, bu sırada butonu kilitler ve hatayı toast ile gösterir. */
function action(fn) {
  return async (ev) => {
    const b = ev?.currentTarget;
    if (b && b.disabled) return;
    if (b) b.disabled = true;
    try { await fn(ev); } catch (e) { fail(e); } finally { if (b) b.disabled = false; }
  };
}

// ---------------- Pencere (modal) ----------------
function modal(...content) {
  const d = $("modal");
  const body = $("modal-body");
  body.replaceChildren(...content.flat().filter(Boolean));
  if (!d.open) d.showModal();
  return d;
}
function closeModal() { const d = $("modal"); if (d.open) d.close(); }
// (pencere dışına tıklayınca kapanma: initPanel içinde bağlanır)

/** Onay penceresi. requireText verilirse kullanıcı o metni yazmadan onaylayamaz. */
function confirmBox(title, message, { ok = "Onayla", danger = false, requireText = null } = {}) {
  return new Promise((resolve) => {
    const input = requireText ? el("input", { placeholder: requireText, autocomplete: "off" }) : null;
    const okBtn = el("button", { class: danger ? "danger" : "", disabled: !!requireText }, ok);
    if (input) input.addEventListener("input", () => (okBtn.disabled = input.value.trim() !== requireText));
    const finish = (v) => { closeModal(); resolve(v); };
    okBtn.addEventListener("click", () => finish(true));
    modal(el("h2", {}, title), el("p", {}, message),
      input ? el("label", {}, `Onaylamak için ${requireText} yazın`, input) : null,
      el("div", { class: "actions" }, el("button", { class: "secondary", onclick: () => finish(false) }, "Vazgeç"), okBtn));
    $("modal").addEventListener("close", () => resolve(false), { once: true });
    (input || okBtn).focus();
  });
}

function loader(text = "Yükleniyor…") { return el("div", { class: "loader" }, text); }

/** Sayfalı, sıralanabilir tablo. columns: [{key, label, num, sort, render(row)}] */
function table(columns, rows, { sort, dir, onSort, rowClass, empty = "Kayıt yok." } = {}) {
  const head = el("tr", {}, columns.map((c) => {
    const th = el("th", { class: [c.num ? "num" : "", c.sort ? "sortable" : ""].join(" ") }, c.label);
    if (c.sort && onSort) {
      if (sort === c.sort) th.append(dir === "desc" ? " ▼" : " ▲");
      th.addEventListener("click", () => onSort(c.sort, sort === c.sort && dir !== "desc" ? "desc" : "asc"));
    }
    return th;
  }));
  const body = rows.length
    ? rows.map((r) => el("tr", { class: rowClass ? rowClass(r) : "" },
        columns.map((c) => el("td", { class: c.num ? "num" : "" }, c.render ? c.render(r) : r[c.key] ?? "–"))))
    : [el("tr", {}, el("td", { colspan: columns.length, class: "muted" }, empty))];
  return el("div", { class: "table-wrap" }, el("table", {}, el("thead", {}, head), el("tbody", {}, body)));
}

function pager(total, page, size, onPage) {
  const pages = Math.max(1, Math.ceil(total / size));
  return el("div", { class: "pager" },
    el("span", { class: "muted small" }, `${num(total)} kayıt · sayfa ${page}/${pages}`),
    el("button", { class: "secondary", disabled: page <= 1, onclick: () => onPage(page - 1) }, "‹ Önceki"),
    el("button", { class: "secondary", disabled: page >= pages, onclick: () => onPage(page + 1) }, "Sonraki ›"));
}

/** Tabloyu CSV olarak indir (istemci tarafında; UTF-8 BOM, ; ayırıcı). */
function downloadCsv(name, columns, rows) {
  const q = (v) => { const s = v === null || v === undefined ? "" : String(v); return /[;"\n,]/.test(s) ? `"${s.replace(/"/g, '""')}"` : s; };
  const safe = (v) => (typeof v === "string" && /^[=+\-@]/.test(v) ? "'" + v : v);
  const lines = [columns.map((c) => q(c.label)).join(";"), ...rows.map((r) => columns.map((c) => q(safe(c.csv ? c.csv(r) : r[c.key]))).join(";"))];
  const blob = new Blob(["\ufeff" + lines.join("\r\n")], { type: "text/csv;charset=utf-8" });
  const a = el("a", { href: URL.createObjectURL(blob), download: name + ".csv" });
  document.body.append(a); a.click(); a.remove();
  setTimeout(() => URL.revokeObjectURL(a.href), 2000);
}
const csvButton = (name, columns, rows) => el("button", { class: "secondary", onclick: () => downloadCsv(name, columns, rows) }, "⬇ CSV");

function cefrBadge(c) { return el("span", { class: "badge " + (c || "") }, c || "–"); }
function articleSpan(a) { return a ? el("span", { class: "art-" + a }, a) : el("span", { class: "muted" }, "–"); }
function select(options, value, attrs = {}) {
  return el("select", attrs, options.map(([v, label]) => el("option", { value: v, selected: String(v) === String(value ?? "") }, label)));
}
function setTitle(title, sub) {
  document.title = title + " · Yönetim";
  return [el("h1", {}, title), sub ? el("p", { class: "muted" }, sub) : null];
}
function speak(text) {
  if (!("speechSynthesis" in window)) return toast("Tarayıcı sesli okumayı desteklemiyor.", "err");
  const u = new SpeechSynthesisUtterance(text);
  u.lang = "de-DE";
  const v = speechSynthesis.getVoices().find((x) => x.lang && x.lang.startsWith("de"));
  if (v) u.voice = v;
  speechSynthesis.cancel(); speechSynthesis.speak(u);
}

// Grafikler (Chart.js, yerel dosya)
const charts = [];
function chart(canvas, config) {
  if (!window.Chart) return null;
  const c = new Chart(canvas, { ...config, options: { responsive: true, maintainAspectRatio: false, animation: { duration: 300 },
    plugins: { legend: { position: "bottom" } }, ...config.options } });
  charts.push(c);
  return c;
}
function clearCharts() { while (charts.length) charts.pop().destroy(); }
const COLORS = ["#7c3aed", "#db2777", "#f59e0b", "#16a34a", "#2563eb", "#0891b2", "#9333ea", "#ea580c"];
// ---------------- KEL-53: Kelimeler ----------------
const wordsState = { q: "", cefr: "", article: "", type: "", topic: "", active: "", source: "", batch: "", page: 1, sort: "german", dir: "asc", selected: new Set() };

function wordQuery(extra = {}) {
  const s = { ...wordsState, ...extra };
  const p = new URLSearchParams();
  for (const k of ["q", "cefr", "article", "type", "topic", "active", "source", "batch", "page", "sort", "dir"]) if (s[k] !== "" && s[k] !== undefined) p.set(k, s[k]);
  return p;
}

async function pageWords(view, params) {
  if (params.batch) { wordsState.batch = params.batch; wordsState.page = 1; }
  const results = el("div", {}, loader());
  const search = el("input", { type: "search", placeholder: "Almanca veya Türkçe ara (strasse → Straße)", value: wordsState.q, class: "grow" });
  let t;
  search.addEventListener("input", () => { clearTimeout(t); t = setTimeout(() => { wordsState.q = search.value.trim(); wordsState.page = 1; load(); }, 250); });
  const filter = (key, options) => {
    const s = select(options, wordsState[key]);
    s.addEventListener("change", () => { wordsState[key] = s.value; wordsState.page = 1; load(); });
    return s;
  };
  const topicSel = el("select", {}, el("option", { value: "" }, "Tüm konular"));
  topicSel.addEventListener("change", () => { wordsState.topic = topicSel.value; wordsState.page = 1; load(); });

  view.replaceChildren(
    ...setTitle("Kelimeler", "Kelimeleri ara, ekle, düzenle veya pasife al. Pasif kelime yeni bölümlerde çıkmaz, oyuncuların sözlüğünde kalır."),
    el("div", { class: "toolbar" },
      search,
      el("label", {}, "Seviye", filter("cefr", [["", "Tümü"], ["A1", "A1"], ["A2", "A2"], ["B1", "B1"], ["B2", "B2"]])),
      el("label", {}, "Artikel", filter("article", [["", "Tümü"], ["der", "der"], ["die", "die"], ["das", "das"], ["none", "yok"]])),
      el("label", {}, "Tür", filter("type", [["", "Tümü"], ["N", "isim"], ["V", "fiil"], ["A", "sıfat"], ["O", "diğer"]])),
      el("label", {}, "Konu", topicSel),
      el("label", {}, "Durum", filter("active", [["", "Tümü"], ["1", "aktif"], ["0", "pasif"]])),
      el("label", {}, "Kaynak", filter("source", [["", "Tümü"], ["Seed", "kelimeler.txt"], ["Admin", "panel"], ["Import", "içe aktarma"]])),
      el("button", { onclick: () => wordForm(null, { onSaved: load }) }, "＋ Yeni kelime")),
    wordsState.batch ? el("p", {}, el("span", { class: "badge yellow" }, `Sadece ${wordsState.batch} numaralı yükleme`), " ",
      el("button", { class: "link", onclick: () => { wordsState.batch = ""; location.hash = "#/words"; } }, "filtreyi kaldır")) : null,
    results);

  async function load() {
    try {
      const data = await api("/words?" + wordQuery());
      if (topicSel.options.length === 1) for (const tp of data.topics) topicSel.append(el("option", { value: tp, selected: tp === wordsState.topic }, tp));
      const allOnPage = data.items.length > 0 && data.items.every((w) => wordsState.selected.has(w.id));
      const headCheck = el("input", { type: "checkbox", checked: allOnPage, title: "Bu sayfadakileri seç" });
      headCheck.addEventListener("change", () => { data.items.forEach((w) => (headCheck.checked ? wordsState.selected.add(w.id) : wordsState.selected.delete(w.id))); load(); });
      const cols = [
        { label: headCheck, render: (w) => { const c = el("input", { type: "checkbox", checked: wordsState.selected.has(w.id) }); c.addEventListener("change", () => { c.checked ? wordsState.selected.add(w.id) : wordsState.selected.delete(w.id); bulkBar(); }); return c; } },
        { label: "Seviye", sort: "cefr", render: (w) => cefrBadge(w.cefr) },
        { label: "Artikel", render: (w) => articleSpan(w.article) },
        { label: "Almanca", sort: "german", render: (w) => el("button", { class: "link", onclick: () => wordForm(w.id, { onSaved: load }) }, w.german) },
        { label: "Türkçe", sort: "turkish", key: "turkish" },
        { label: "Tür", sort: "type", render: (w) => TYPE_NAMES[w.type] || w.type },
        { label: "Konu", sort: "topic", render: (w) => w.topic || "–" },
        { label: "Aktif", render: (w) => el("span", { class: "badge " + (w.isActive ? "green" : "gray") }, w.isActive ? "aktif" : "pasif") },
        { label: "Kaynak", render: (w) => ({ Seed: "txt", Admin: "panel", Import: "içe akt." })[w.source] || w.source },
        { label: "Bulunma", sort: "found", num: true, render: (w) => num(w.found) },
        { label: "Güncelleme", sort: "updated", render: (w) => day(w.updated) },
      ];
      results.replaceChildren(
        el("div", { id: "bulk" }),
        table(cols, data.items, { sort: wordsState.sort, dir: wordsState.dir, onSort: (s, d) => { wordsState.sort = s; wordsState.dir = d; load(); }, rowClass: (w) => (w.isActive ? "" : "muted") }),
        pager(data.total, data.page, data.size, (p) => { wordsState.page = p; load(); }));
      bulkBar();
    } catch (e) { results.replaceChildren(el("p", { class: "error" }, e.message)); }
  }

  function bulkBar() {
    const box = $("bulk");
    if (!box) return;
    const n = wordsState.selected.size;
    if (!n) return box.replaceChildren();
    const cefr = select([["", "Seviye seç"], ["A1", "A1"], ["A2", "A2"], ["B1", "B1"], ["B2", "B2"]], "");
    const topic = el("input", { placeholder: "Konu", size: 12 });
    const run = (act, value) => action(async () => {
      const r = await api("/words/bulk", { method: "POST", body: { ids: [...wordsState.selected], action: act, value } });
      toast(`${r.count} kelime güncellendi.`, "ok"); wordsState.selected.clear(); load();
    });
    box.replaceChildren(el("div", { class: "toolbar card" },
      el("strong", {}, `${n} kelime seçili:`),
      el("button", { class: "secondary", onclick: run("activate") }, "Aktife al"),
      el("button", { class: "secondary", onclick: run("deactivate") }, "Pasife al"),
      cefr, el("button", { class: "secondary", onclick: (e) => (cefr.value ? run("setCefr", cefr.value)(e) : toast("Seviye seçin.", "err")) }, "Seviyeyi değiştir"),
      topic, el("button", { class: "secondary", onclick: (e) => run("setTopic", topic.value)(e) }, "Konuyu değiştir"),
      el("button", { class: "link", onclick: () => { wordsState.selected.clear(); load(); } }, "Seçimi temizle")));
  }
  load();
}

/** Kelime ekleme / düzenleme penceresi. id null ise yeni kelime; prefill ile alanlar dolu açılır. */
async function wordForm(id, { onSaved, prefill } = {}) {
  let data = { word: { cefr: "A1", type: "N", article: "", german: "", turkish: "", plural: "", example: "", topic: "", isActive: true, ...prefill }, canDelete: false, history: [], learnedBy: 0 };
  if (id) { modal(loader()); try { data = await api("/words/" + id); } catch (e) { closeModal(); return fail(e); } }
  const w = data.word;
  const f = {
    cefr: select([["A1", "A1"], ["A2", "A2"], ["B1", "B1"], ["B2", "B2"]], w.cefr),
    type: select([["N", "isim"], ["V", "fiil"], ["A", "sıfat"], ["O", "diğer"]], w.type),
    article: select([["", "– (isim değil)"], ["der", "der"], ["die", "die"], ["das", "das"]], w.article || ""),
    german: el("input", { value: w.german || "", maxlength: 15, required: true, autocomplete: "off" }),
    turkish: el("input", { value: w.turkish || "", maxlength: 80, required: true }),
    plural: el("input", { value: w.plural || "", maxlength: 40 }),
    example: el("input", { value: w.example || "", maxlength: 200 }),
    topic: el("input", { value: w.topic || "", maxlength: 40, list: "topic-list" }),
    isActive: el("input", { type: "checkbox", checked: w.isActive !== false }),
  };
  const err = el("p", { class: "error", hidden: true });
  const hint = el("p", { class: "muted small" });
  const preview = el("div", { class: "popup-preview" });
  function check() {
    const g = f.german.value.trim();
    const problems = [];
    if (g && !/^[A-Za-zÄÖÜäöüßéÉ]+$/.test(g)) problems.push(/[\s-]/.test(g) ? "boşluk/tire olamaz" : "sadece harf");
    if (g.length > 15) problems.push("en fazla 15 harf");
    if (f.type.value === "N" && !f.article.value) problems.push("isimde artikel zorunlu");
    if (f.type.value !== "N" && f.article.value) problems.push("artikel sadece isimlerde");
    hint.textContent = problems.length ? "⚠ " + problems.join(" · ") : g ? `${g.length} harf · karolara sığar ✓` : "";
    hint.className = problems.length ? "error small" : "muted small";
    const shown = f.type.value === "N" && g ? g[0].toUpperCase() + g.slice(1) : g;
    preview.replaceChildren(el("div", { class: "de" }, f.article.value ? el("span", { class: "art" }, f.article.value) : null, shown || "Wort"),
      el("div", { class: "tr" }, f.turkish.value || "anlamı"));
  }
  Object.values(f).forEach((i) => i.addEventListener("input", check));
  f.type.addEventListener("change", () => { if (f.type.value !== "N") f.article.value = ""; check(); });
  check();

  const save = action(async () => {
    err.hidden = true;
    const body = { cefr: f.cefr.value, type: f.type.value, article: f.article.value || null, german: f.german.value, turkish: f.turkish.value,
      plural: f.plural.value, example: f.example.value, topic: f.topic.value, isActive: f.isActive.checked };
    try {
      await api(id ? "/words/" + id : "/words", { method: id ? "PUT" : "POST", body });
      toast(id ? "Kelime kaydedildi." : "Kelime eklendi. Yeni bölümlerde hemen çıkabilir.", "ok");
      closeModal(); onSaved && onSaved();
    } catch (e) {
      err.replaceChildren(e.message);
      if (e.data && e.data.existingId) err.append(" ", el("button", { class: "link", onclick: () => wordForm(e.data.existingId, { onSaved }) }, "Mevcut kaydı aç"));
      err.hidden = false;
    }
  });
  const del = action(async () => {
    const msg = data.canDelete ? "Kelime kalıcı olarak silinecek." : "Bu kelime oyuncular tarafından öğrenildiği veya kelimeler.txt'den geldiği için silinmez, pasif yapılır.";
    if (!(await confirmBox(data.canDelete ? "Kelimeyi sil" : "Kelimeyi pasife al", msg, { ok: data.canDelete ? "Sil" : "Pasife al", danger: true }))) return wordForm(id, { onSaved });
    const r = await api("/words/" + id, { method: "DELETE" });
    toast(r.message, "ok"); onSaved && onSaved();
  });

  modal(
    el("h2", {}, id ? `Kelimeyi düzenle: ${w.german}` : "Yeni kelime"),
    id ? el("p", { class: "muted small" }, `Kaynak: ${w.source} · ${data.learnedBy} oyuncu öğrendi · eklenme ${day(w.createdAt)}${w.updatedBy ? " · son düzenleyen " + w.updatedBy : ""}`) : null,
    el("div", { class: "form-grid" },
      el("label", {}, "Seviye *", f.cefr), el("label", {}, "Tür *", f.type),
      el("label", {}, "Artikel", f.article),
      el("label", {}, "Almanca *", el("span", { class: "toolbar" }, f.german, el("button", { type: "button", class: "secondary icon", title: "Dinle", onclick: () => speak(((f.article.value ? f.article.value + " " : "") + f.german.value).trim()) }, "🔊"))),
      el("label", { class: "full" }, "Türkçe *", f.turkish),
      el("label", {}, "Çoğul", f.plural), el("label", {}, "Konu", f.topic),
      el("label", { class: "full" }, "Örnek cümle", f.example),
      el("label", { class: "inline full" }, f.isActive, "Aktif (yeni bölümlerde çıkar)")),
    hint,
    el("p", { class: "muted small" }, "Oyunda kelime bulununca açılan pencere:"), preview,
    err,
    el("div", { class: "actions" },
      id ? el("button", { class: "danger", onclick: del }, data.canDelete ? "Sil" : "Pasife al") : null,
      el("span", { class: "grow" }),
      el("button", { class: "secondary", onclick: closeModal }, "Vazgeç"),
      el("button", { onclick: save }, "Kaydet")),
    id && data.history.length ? [el("h3", {}, "Geçmiş"), auditList(data.history)] : null);
  f.german.focus();
}
// ---------------- KEL-54: İçe aktarma ----------------
const STATUS_NAMES = { new: "yeni", update: "güncelleme", same: "aynı", error: "hata", duplicate: "dosyada tekrar" };
const STATUS_BADGE = { new: "green", update: "yellow", same: "gray", error: "red", duplicate: "red" };

async function pageImport(view) {
  let file = null, preview = null, filter = "all";
  const fileInput = el("input", { type: "file", accept: ".csv,.xlsx,.txt" });
  const defCefr = select([["", "Dosyadaki (yoksa hata)"], ["A1", "A1"], ["A2", "A2"], ["B1", "B1"], ["B2", "B2"]], "");
  const defTopic = el("input", { placeholder: "örn. Arbeit", maxlength: 40 });
  const out = el("div");
  const history = el("div", {}, loader());

  const upload = action(async (mapping) => {
    if (!file) return toast("Önce bir dosya seçin.", "err");
    const fd = new FormData();
    fd.append("file", file);
    if (defCefr.value) fd.append("defaultCefr", defCefr.value);
    if (defTopic.value.trim()) fd.append("defaultTopic", defTopic.value.trim());
    if (mapping && typeof mapping === "object" && !(mapping instanceof Event)) fd.append("mapping", JSON.stringify(mapping));
    out.replaceChildren(loader("Dosya okunuyor…"));
    try { preview = await api("/import/preview", { method: "POST", form: fd }); filter = "all"; render(); }
    catch (e) { out.replaceChildren(el("p", { class: "error" }, e.message)); }
  });
  fileInput.addEventListener("change", () => { file = fileInput.files[0] || null; if (file) upload(); });

  view.replaceChildren(
    ...setTitle("İçe aktar", "CSV, Excel (.xlsx) veya kelimeler.txt dosyasından toplu kelime ekle. Önce önizleme gösterilir; onaylamadan hiçbir şey kaydedilmez."),
    el("div", { class: "card" },
      el("h3", {}, "1. Şablonu indir (isteğe bağlı)"),
      el("p", { class: "muted small" }, "Sütunlar: Seviye, Artikel, Almanca, Türkçe, Tür, Çoğul, Örnek, Konu. Sütun adları Almanca ya da İngilizce de olabilir."),
      el("div", { class: "toolbar" },
        el("a", { class: "button secondary", href: "/api/admin/import/template?format=xlsx" }, "⬇ Excel şablonu"),
        el("a", { class: "button secondary", href: "/api/admin/import/template?format=csv" }, "⬇ CSV şablonu")),
      el("h3", {}, "2. Dosyayı seç"),
      el("div", { class: "toolbar" }, fileInput,
        el("label", {}, "Seviye boşsa", defCefr),
        el("label", {}, "Konu boşsa", defTopic),
        el("button", { class: "secondary", onclick: upload }, "Yeniden oku")),
      el("p", { class: "muted small" }, "En fazla 5 MB ve 10.000 satır. Eski .xls dosyalarını Excel'de .xlsx olarak kaydedin.")),
    out,
    el("h2", {}, "Yükleme geçmişi"), history);

  function render() {
    const p = preview, s = p.summary;
    const fieldOpts = [["", "– kullanma –"], ...Object.entries(p.fields)];
    const mapRow = el("div", { class: "map-grid" }, p.headers.map((h, i) => {
      const sel = select(fieldOpts, p.mapping[i] || "");
      sel.dataset.col = i;
      return el("label", {}, h || `Sütun ${i + 1}`, sel);
    }));
    const remap = (e) => {
      const m = {};
      mapRow.querySelectorAll("select").forEach((x) => { if (x.value) m[x.dataset.col] = x.value; });
      upload(m);
    };
    const chip = (key, label, n, cls) => el("button", { class: "chip " + (filter === key ? "on " : "") + cls, onclick: () => { filter = key; render(); } }, `${label}: ${num(n)}`);
    const rows = p.rows.filter((r) => filter === "all" || r.status === filter || (filter === "error" && r.status === "duplicate"));
    const shown = rows.slice(0, 500);
    const existing = select([["skip", "Mevcut kelimelere dokunma"], ["update", "Mevcut kelimeleri güncelle"], ["fill", "Sadece boş alanları doldur"]], "skip");
    const onErrors = select([["skip", "Hatalı satırları atla, gerisini yükle"], ["abort", "Hatalı satır varsa hiçbirini yükleme"]], "skip");
    const active = el("input", { type: "checkbox", checked: true });
    const bad = s.error + s.duplicate;

    const apply = action(async () => {
      const r = await api(`/import/${p.previewId}/apply`, { method: "POST", body: { existing: existing.value, onErrors: onErrors.value, active: active.checked } });
      out.replaceChildren(el("div", { class: "card ok-box" },
        el("h3", {}, "✓ Yükleme tamamlandı"),
        el("p", {}, `${num(r.added)} kelime eklendi, ${num(r.updated)} güncellendi, ${num(r.skipped)} atlandı, ${num(r.errors)} hatalı satır.`),
        el("p", { class: "muted small" }, `Önce otomatik yedek alındı: ${r.backup}`),
        el("a", { href: `#/words?batch=${r.batchId}` }, "Eklenen kelimeleri göster")));
      preview = null; file = null; fileInput.value = "";
      loadHistory();
    });

    out.replaceChildren(el("div", { class: "card" },
      el("h3", {}, `3. Önizleme: ${p.fileName}`),
      el("p", { class: "muted small" }, "Sütunlar yanlış eşleştiyse aşağıdan düzeltin, dosya yeniden okunur."),
      mapRow, el("button", { class: "secondary", onclick: remap }, "Eşleştirmeyi uygula"),
      el("div", { class: "toolbar chips" },
        chip("all", "Tümü", s.total, ""), chip("new", "Yeni", s.new, "green"), chip("update", "Güncelleme", s.update, "yellow"),
        chip("same", "Aynı", s.same, "gray"), chip("error", "Hatalı", bad, "red"),
        bad ? el("a", { class: "button secondary", href: `/api/admin/import/${p.previewId}/errors?format=xlsx` }, "⬇ Hatalı satırlar (Excel)") : null),
      table([
        { label: "Satır", num: true, key: "line" },
        { label: "Durum", render: (r) => el("span", { class: "badge " + STATUS_BADGE[r.status] }, STATUS_NAMES[r.status]) },
        { label: "Seviye", render: (r) => (r.word ? cefrBadge(r.word.cefr) : "–") },
        { label: "Artikel", render: (r) => articleSpan(r.word?.article) },
        { label: "Almanca", render: (r) => r.word?.german || "–" },
        { label: "Türkçe", render: (r) => r.word?.turkish || "–" },
        { label: "Konu", render: (r) => r.word?.topic || "–" },
        { label: "Açıklama", render: (r) => r.errors.length ? el("span", { class: "error small" }, r.errors.join(" · "))
            : r.changes ? el("span", { class: "small" }, Object.entries(r.changes).map(([k, [a, b]]) => `${p.fields[k] || k}: "${a || "–"}" → "${b || "–"}"`).join(" · ")) : "" },
      ], shown, { rowClass: (r) => (r.status === "error" || r.status === "duplicate" ? "row-error" : "") }),
      rows.length > shown.length ? el("p", { class: "muted small" }, `İlk 500 satır gösteriliyor (toplam ${num(rows.length)}).`) : null,
      el("h3", {}, "4. Yükle"),
      el("div", { class: "toolbar" }, existing, onErrors, el("label", { class: "inline" }, active, "Yeni kelimeler aktif olsun")),
      el("div", { class: "actions" },
        el("button", { class: "secondary", onclick: () => { preview = null; out.replaceChildren(); } }, "Vazgeç"),
        el("button", { onclick: apply, disabled: s.new + s.update === 0 }, `Yükle (${num(s.new)} yeni${s.update ? ", " + num(s.update) + " değişen" : ""})`))));
  }

  async function loadHistory() {
    try {
      const list = await api("/import/history");
      history.replaceChildren(table([
        { label: "Tarih", render: (b) => dt(b.at) },
        { label: "Dosya", key: "fileName" },
        { label: "Yükleyen", key: "admin" },
        { label: "Eklenen", num: true, render: (b) => num(b.added) },
        { label: "Güncellenen", num: true, render: (b) => num(b.updated) },
        { label: "Atlanan", num: true, render: (b) => num(b.skipped) },
        { label: "Hatalı", num: true, render: (b) => num(b.errors) },
        { label: "", render: (b) => b.revertedAt ? el("span", { class: "muted small" }, "geri alındı " + dt(b.revertedAt)) : el("span", {},
            el("a", { href: `#/words?batch=${b.id}` }, "kelimeler"), " · ",
            el("button", { class: "link danger", onclick: action(async () => {
              if (!(await confirmBox("Yüklemeyi geri al", `${b.fileName} ile eklenen kelimeler silinir (oyuncuların öğrendikleri pasif yapılır) ve güncellenen kelimeler eski haline döner.`, { ok: "Geri al", danger: true }))) return;
              const r = await api(`/import/${b.id}/revert`, { method: "POST" });
              toast(`Geri alındı: ${r.deleted} silindi, ${r.deactivated} pasif yapıldı, ${r.restored} eski haline döndü.`, "ok");
              loadHistory();
            }) }, "geri al")) },
      ], list, { empty: "Henüz yükleme yapılmadı." }));
    } catch (e) { history.replaceChildren(el("p", { class: "error" }, e.message)); }
  }
  loadHistory();
}

// ---------------- KEL-55: Dışa aktarma ve yedek ----------------
async function pageExport(view) {
  const cefr = select([["", "Tüm seviyeler"], ["A1", "A1"], ["A2", "A2"], ["B1", "B1"], ["B2", "B2"]], "");
  const active = select([["", "Aktif + pasif"], ["1", "Sadece aktif"], ["0", "Sadece pasif"]], "");
  const stats = el("input", { type: "checkbox" });
  const link = (format) => {
    const p = new URLSearchParams({ format });
    if (cefr.value) p.set("cefr", cefr.value);
    if (active.value && format !== "txt") p.set("active", active.value);
    if (stats.checked && format !== "txt") p.set("stats", "1");
    return "/api/admin/words/export?" + p;
  };
  const go = (format) => () => { location.href = link(format); };
  const backups = el("div", {}, loader());

  view.replaceChildren(
    ...setTitle("Dışa aktar ve yedek", "Kelime listesini Excel, CSV veya kelimeler.txt olarak indir; veritabanının yedeğini al."),
    el("div", { class: "card" },
      el("h3", {}, "Kelime listesi"),
      el("div", { class: "toolbar" }, el("label", {}, "Seviye", cefr), el("label", {}, "Durum", active),
        el("label", { class: "inline" }, stats, "İstatistik sütunlarını ekle (çıkma, ipucu oranı, süre, zorluk)")),
      el("div", { class: "toolbar" },
        el("button", { onclick: go("xlsx") }, "⬇ Excel (.xlsx)"),
        el("button", { class: "secondary", onclick: go("csv") }, "⬇ CSV"),
        el("button", { class: "secondary", onclick: go("txt") }, "⬇ kelimeler.txt")),
      el("p", { class: "muted small" }, "kelimeler.txt sadece aktif kelimeleri içerir ve repodaki Data/kelimeler.txt dosyasıyla aynı biçimdedir. Excel dosyası olduğu gibi tekrar içe aktarılabilir.")),
    el("div", { class: "card" },
      el("h3", {}, "Veritabanı yedekleri"),
      el("p", { class: "muted small" }, "Her içe aktarmadan önce ve her gece otomatik yedek alınır; son 14 yedek saklanır. Geri yükleme adımları README'nin \"Admin paneli\" bölümünde."),
      el("button", { onclick: action(async () => { const r = await api("/backups", { method: "POST" }); toast(`Yedek alındı: ${r.name}`, "ok"); loadBackups(); }) }, "＋ Şimdi yedek al"),
      backups));

  async function loadBackups() {
    try {
      const list = await api("/backups");
      backups.replaceChildren(table([
        { label: "Dosya", render: (b) => el("a", { href: "/api/admin/backups/" + encodeURIComponent(b.name) }, b.name) },
        { label: "Sebep", key: "reason" },
        { label: "Tarih", render: (b) => dt(b.at) },
        { label: "Boyut", num: true, render: (b) => (b.size / 1024 / 1024).toFixed(2) + " MB" },
      ], list, { empty: "Henüz yedek yok." }));
    } catch (e) { backups.replaceChildren(el("p", { class: "error" }, e.message)); }
  }
  loadBackups();
}
// ---------------- KEL-57: Gösterge paneli ve oyun istatistikleri ----------------
const rangeState = { days: 30, from: "", to: "" };
function rangeQuery() {
  if (rangeState.from && rangeState.to) return `from=${rangeState.from}&to=${rangeState.to}`;
  const to = new Date(), from = new Date(Date.now() - (rangeState.days - 1) * 864e5);
  return `from=${iso(from)}&to=${iso(to)}`;
}
function rangePicker(onChange) {
  const from = el("input", { type: "date", value: rangeState.from }), to = el("input", { type: "date", value: rangeState.to });
  const btn = (d) => el("button", { class: "chip " + (!rangeState.from && rangeState.days === d ? "on" : ""), onclick: () => { rangeState.days = d; rangeState.from = rangeState.to = ""; onChange(); } }, `Son ${d} gün`);
  return el("div", { class: "toolbar" }, btn(7), btn(30), btn(90), from, "–", to,
    el("button", { class: "secondary", onclick: () => { if (!from.value || !to.value) return toast("İki tarihi de seçin.", "err"); rangeState.from = from.value; rangeState.to = to.value; onChange(); } }, "Uygula"));
}
function statCard(label, cur, prev, { suffix = "", lowerIsBetter = false, decimals = 0 } = {}) {
  let delta = null;
  if (prev !== undefined && prev !== null) {
    const d = cur - prev;
    const pct = prev ? Math.round((100 * d) / prev) : null;
    const good = lowerIsBetter ? d < 0 : d > 0;
    delta = el("span", { class: "delta " + (d === 0 ? "" : good ? "up" : "down") }, d === 0 ? "değişmedi" : `${d > 0 ? "▲" : "▼"} ${pct === null ? num(Math.abs(Math.round(d))) : Math.abs(pct) + "%"}`);
  }
  const v = decimals ? Number(cur).toLocaleString("tr-TR", { maximumFractionDigits: decimals }) : num(cur);
  return el("div", { class: "stat-card" }, el("div", { class: "label" }, label), el("div", { class: "value" }, v + suffix), delta);
}
function chartBox(title, height = 260) {
  const canvas = el("canvas");
  return { box: el("div", { class: "card chart-card" }, el("h3", {}, title), el("div", { class: "chart", style: `height:${height}px` }, canvas)), canvas };
}
const shortDay = (d) => new Date(d + "T12:00:00").toLocaleDateString("tr-TR", { day: "2-digit", month: "2-digit" });
const PLATFORM_NAMES = { android: "Android", ios: "iPhone/iPad", desktop: "Bilgisayar", bilinmiyor: "bilinmiyor" };

async function pageDashboard(view) {
  const body = el("div", {}, loader());
  view.replaceChildren(...setTitle("Gösterge paneli", "Seçilen dönem ve bir önceki aynı uzunluktaki dönemle karşılaştırma."), rangePicker(() => pageDashboard(view)), body);
  try {
    const q = rangeQuery();
    const [o, daily, plat] = await Promise.all([api("/stats/overview?" + q), api("/stats/daily?" + q), api("/stats/platforms?" + q)]);
    const c = o.current, p = o.previous;
    const a = chartBox("Günlük aktif ve yeni oyuncu"), s = chartBox("Günlük oynanan bölüm"), pl = chartBox("Platform", 220), w = chartBox("Kelime havuzu (seviye)", 220);
    body.replaceChildren(
      o.trackingSince ? el("p", { class: "muted small" }, `Ayrıntılı istatistikler ${day(o.trackingSince)} tarihinden beri tutuluyor.`) : el("p", { class: "muted small" }, "Henüz istatistik kaydı yok."),
      el("div", { class: "stat-grid" },
        statCard("Aktif oyuncu", c.activePlayers, p.activePlayers),
        statCard("Yeni oyuncu", c.newPlayers, p.newPlayers),
        statCard("Oynanan bölüm", c.sessions, p.sessions),
        statCard("Bitirme oranı", c.completionRate, p.completionRate, { suffix: "%", decimals: 1 }),
        statCard("Ort. bölüm süresi", c.avgDuration, p.avgDuration, { suffix: " sn", decimals: 1 }),
        statCard("Bulunan kelime", c.wordsFound, p.wordsFound),
        statCard("İpucu / kelime", c.hintRate, p.hintRate, { suffix: "%", lowerIsBetter: true, decimals: 1 }),
        statCard("Yarım bırakılan", c.abandoned, p.abandoned, { lowerIsBetter: true })),
      el("div", { class: "stat-grid small" },
        statCard("Bugün (DAU)", o.dau), statCard("7 gün (WAU)", o.wau), statCard("30 gün (MAU)", o.mau), statCard("Toplam oyuncu", o.totalPlayers)),
      el("div", { class: "chart-grid" }, a.box, s.box, pl.box, w.box));
    const labels = daily.map((d) => shortDay(d.date));
    chart(a.canvas, { type: "line", data: { labels, datasets: [
      { label: "Aktif", data: daily.map((d) => d.active), borderColor: COLORS[0], backgroundColor: COLORS[0] + "33", fill: true, tension: 0.3 },
      { label: "Yeni", data: daily.map((d) => d.newPlayers), borderColor: COLORS[1], tension: 0.3 }] }, options: { scales: { y: { beginAtZero: true, ticks: { precision: 0 } } } } });
    chart(s.canvas, { type: "bar", data: { labels, datasets: [
      { label: "Bitirilen", data: daily.map((d) => d.completed), backgroundColor: COLORS[3], stack: "s" },
      { label: "Bitirilmeyen", data: daily.map((d) => d.sessions - d.completed), backgroundColor: "#cbd5e1", stack: "s" }] }, options: { scales: { x: { stacked: true }, y: { stacked: true, beginAtZero: true, ticks: { precision: 0 } } } } });
    chart(pl.canvas, { type: "doughnut", data: { labels: plat.map((x) => (PLATFORM_NAMES[x.platform] || x.platform) + (x.isPwa ? " (uygulama)" : "")), datasets: [{ data: plat.map((x) => x.sessions), backgroundColor: COLORS }] } });
    chart(w.canvas, { type: "bar", data: { labels: o.words.map((x) => x.cefr), datasets: [
      { label: "Aktif", data: o.words.map((x) => x.active), backgroundColor: COLORS[0], stack: "w" },
      { label: "Pasif", data: o.words.map((x) => x.passive), backgroundColor: "#cbd5e1", stack: "w" }] }, options: { scales: { x: { stacked: true }, y: { stacked: true, beginAtZero: true } } } });
  } catch (e) { body.replaceChildren(el("p", { class: "error" }, e.message)); }
}

async function pageStats(view) {
  const body = el("div", {}, loader());
  view.replaceChildren(...setTitle("Oyun istatistikleri", "Bölüm zorluğu, oyuncuların nerede bıraktığı ve geri dönüş."), rangePicker(() => pageStats(view)), body);
  try {
    const q = rangeQuery();
    const [levels, heat, reached, funnel, retention, learning, kinds, puzzle, shop] = await Promise.all([
      api("/stats/levels?" + q), api("/stats/heatmap?" + q), api("/stats/reached"), api("/stats/funnel"), api("/stats/retention"), api("/stats/learning"), api("/stats/kinds?" + q), api("/stats/puzzle?" + q), api("/stats/shop?" + q)]);
    const levelCols = [
      { label: "Bölüm", key: "level", num: true },
      { label: "Oynanma", num: true, key: "plays", render: (r) => num(r.plays) },
      { label: "Oyuncu", num: true, key: "players", render: (r) => num(r.players) },
      { label: "Bitirme %", num: true, key: "completionRate" },
      { label: "Yarım bırakma %", num: true, key: "abandonRate" },
      { label: "Ort. süre (sn)", num: true, key: "avgDuration" },
      { label: "Ort. ipucu", num: true, key: "avgHints" },
      { label: "Ort. yıldız", num: true, key: "avgStars" },
      { label: "Burada duran", num: true, key: "stoppedHere", render: (r) => num(r.stoppedHere) },
      { label: "", key: "flagged", csv: (r) => (r.flagged ? "tıkanma" : ""), render: (r) => (r.flagged ? el("span", { class: "badge red", title: "Yarım bırakma > %40 veya ortalama ipucu > 3" }, "tıkanma") : "") },
    ];
    const r = chartBox("Oyuncuların ulaştığı bölüm", 240), f = chartBox("Huni (kaç oyuncu nereye kadar geldi)", 240), b = chartBox("Tekrar kutuları (kelime sayısı)", 220);
    const max = Math.max(1, ...heat.flat());
    const daysTr = ["Pzt", "Sal", "Çar", "Per", "Cum", "Cmt", "Paz"];
    const heatTable = el("div", { class: "table-wrap" }, el("table", { class: "heatmap" },
      el("thead", {}, el("tr", {}, el("th", {}), [...Array(24).keys()].map((h) => el("th", {}, String(h))))),
      el("tbody", {}, heat.map((row, d) => el("tr", {}, el("th", {}, daysTr[d]), row.map((v) => el("td", { title: `${daysTr[d]} ${v} bölüm`, style: `background:rgba(124,58,237,${(v / max).toFixed(2)})` }, v || "")))))));
    const pct = (v) => (v === null || v === undefined ? el("span", { class: "muted" }, "–") : v + "%");
    body.replaceChildren(
      el("div", { class: "card" }, el("div", { class: "toolbar" }, el("h3", { class: "grow" }, "Bölümler"), csvButton("bolum-istatistikleri", levelCols.filter((c) => c.label), levels)),
        el("p", { class: "muted small" }, "Kırmızı işaretli bölümler tıkanma noktası olabilir: Oyun ayarlarından kelime sayısını veya seviye karışımını değiştirebilirsiniz."),
        table(levelCols, levels, { rowClass: (x) => (x.flagged ? "row-error" : ""), empty: "Bu dönemde oynanan bölüm yok." })),
      el("div", { class: "card" }, el("h3", {}, "Bölüm türleri"),
        el("p", { class: "muted small" }, "4. bölümden sonrası. Bir türün yarım bırakma oranı normal bölümden belirgin yüksekse Oyun ayarları → Özel bölümler'den seyrekleştirin."),
        table([
          { label: "Tür", render: (x) => ({ normal: "Normal", listen: "🎧 Dinle ve bul", article: "🎨 Artikel avı", exam: "👑 Sınav", speed: "⏱️ Hız bölümü" })[x.kind] || x.kind },
          { label: "Oynanma", num: true, render: (x) => num(x.plays) },
          { label: "Oyuncu", num: true, render: (x) => num(x.players) },
          { label: "Bitirme %", num: true, key: "completionRate" },
          { label: "Yarım bırakma %", num: true, key: "abandonRate" },
          { label: "Ort. süre (sn)", num: true, key: "avgDuration" },
          { label: "Ort. ipucu", num: true, key: "avgHints" },
        ], kinds, { empty: "Bu dönemde kayıt yok." })),
      el("div", { class: "card" }, el("h3", {}, "Günün bulmacası"),
        el("p", { class: "muted small" }, "Paylaşım: Paylaş düğmesine basan oyuncu sayısı."),
        table([
          { label: "Gün", render: (x) => x.date.split("-").reverse().join(".") },
          { label: "No", num: true, render: (x) => "#" + x.no },
          { label: "Başlayan", num: true, render: (x) => num(x.started) },
          { label: "Bitiren", num: true, render: (x) => num(x.finished) },
          { label: "Paylaşım", num: true, render: (x) => num(x.shared) },
          { label: "Ort. süre (sn)", num: true, key: "avgSeconds" },
          { label: "Ort. ipucusuz", num: true, key: "avgUnaided" },
        ], puzzle, { empty: "Bu dönemde kayıt yok." })),
      el("div", { class: "card" }, el("h3", {}, "Dükkân ve altın"),
        el("p", { class: "muted small" }, `Bu dönemde oynayan ${num(shop.players)} oyuncuda ortalama ${num(shop.avgCoins)}, ortanca ${num(shop.medianCoins)} altın var. Açılan yıldız sandığı: ${num(shop.chests)}. Ortalama sürekli artıyorsa Oyun ayarları → Dükkân'dan fiyatları yükseltin.`),
        table([
          { label: "Ürün", key: "name" },
          { label: "Satış", num: true, render: (x) => num(x.sold) },
          { label: "Harcanan altın", num: true, render: (x) => num(x.coins) },
        ], shop.items)),
      el("div", { class: "card" }, el("h3", {}, "Hangi gün ve saatte oynanıyor (Almanya saati)"), heatTable),
      el("div", { class: "chart-grid" }, r.box, f.box),
      el("div", { class: "card" }, el("h3", {}, "Geri dönüş (kayıt haftasına göre)"),
        el("p", { class: "muted small" }, "Kayıttan 1, 7 ve 30 gün sonra hâlâ oynayan oyuncuların oranı. Henüz o kadar gün geçmediyse – görünür."),
        table([
          { label: "Kayıt haftası", render: (x) => day(x.week + "T12:00:00Z") },
          { label: "Oyuncu", num: true, key: "players" },
          { label: "1. gün", num: true, render: (x) => pct(x.day1) },
          { label: "7. gün", num: true, render: (x) => pct(x.day7) },
          { label: "30. gün", num: true, render: (x) => pct(x.day30) },
        ], retention, { empty: "Son 12 haftada kayıt yok." })),
      el("div", { class: "chart-grid" }, b.box,
        el("div", { class: "card" }, el("h3", {}, "Öğrenme"),
          el("p", {}, `${num(learning.players)} oyuncu en az bir kelime öğrendi. Şu an tekrar zamanı gelmiş ${num(learning.due)} kelime var.`),
          table([{ label: "Seviye", render: (x) => cefrBadge(x.cefr) }, { label: "Oyuncu başına öğrenilen (kutu 4+)", num: true, key: "avg" }], learning.learnedPerPlayer))));
    chart(r.canvas, { type: "bar", data: { labels: reached.buckets.map((x) => x.label), datasets: [{ label: "Oyuncu", data: reached.buckets.map((x) => x.players), backgroundColor: COLORS[0] }] }, options: { plugins: { legend: { display: false } }, scales: { y: { beginAtZero: true, ticks: { precision: 0 } } } } });
    chart(f.canvas, { type: "bar", data: { labels: funnel.map((x) => x.step), datasets: [{ label: "Oyuncu", data: funnel.map((x) => x.players), backgroundColor: COLORS[2] }] }, options: { indexAxis: "y", plugins: { legend: { display: false } }, scales: { x: { beginAtZero: true, ticks: { precision: 0 } } } } });
    chart(b.canvas, { type: "bar", data: { labels: learning.boxes.map((x) => "Kutu " + x.box), datasets: [{ label: "Kelime", data: learning.boxes.map((x) => x.words), backgroundColor: COLORS[4] }] }, options: { plugins: { legend: { display: false } } } });
  } catch (e) { body.replaceChildren(el("p", { class: "error" }, e.message)); }
}

// ---------------- KEL-58: Kelime istatistikleri ----------------
const wsState = { list: "", sort: "", cefr: "", page: 1 };
async function pageWordStats(view) {
  const body = el("div", {}, loader());
  const guesses = el("div", {}, loader());
  const tabs = [["", "En zor"], ["hinted", "En çok ipucu"], ["easiest", "En kolay"], ["unseen", "Hiç çıkmayan"], ["mismatch", "Seviyesi şüpheli"]];
  const tabBar = el("div", { class: "toolbar chips" });
  const cefr = select([["", "Tüm seviyeler"], ["A1", "A1"], ["A2", "A2"], ["B1", "B1"], ["B2", "B2"]], wsState.cefr);
  cefr.addEventListener("change", () => { wsState.cefr = cefr.value; wsState.page = 1; load(); });
  const minPlayers = select([["1", "en az 1 oyuncu"], ["2", "en az 2 oyuncu"], ["3", "en az 3 oyuncu"], ["5", "en az 5 oyuncu"]], "2");
  minPlayers.addEventListener("change", loadGuesses);
  view.replaceChildren(
    ...setTitle("Kelime istatistikleri", "Zorluk puanı 0–100: ipucu oranı %50, bulma süresi %30, yanlış deneme %20 ağırlıklı."),
    el("div", { class: "toolbar" }, tabBar, el("label", {}, "Seviye", cefr)), body,
    el("div", { class: "card" }, el("div", { class: "toolbar" }, el("h3", { class: "grow" }, "Oyuncuların denediği ama listede olmayan kelimeler"), minPlayers),
      el("p", { class: "muted small" }, "Birden çok oyuncunun denediği geçerli Almanca kelimeler listeye eklenebilir."), guesses));

  async function load() {
    tabBar.replaceChildren(...tabs.map(([k, l]) => el("button", { class: "chip " + (wsState.list === k ? "on" : ""), onclick: () => { wsState.list = k; wsState.page = 1; load(); } }, l)));
    try {
      const p = new URLSearchParams({ page: wsState.page });
      if (wsState.list) p.set("list", wsState.list);
      if (wsState.cefr) p.set("cefr", wsState.cefr);
      const d = await api("/stats/words?" + p);
      const cols = [
        { label: "Seviye", render: (w) => cefrBadge(w.cefr), csv: (w) => w.cefr },
        { label: "Kelime", render: (w) => [articleSpan(w.article), " ", el("button", { class: "link", onclick: () => wordForm(w.id, { onSaved: load }) }, w.german)], csv: (w) => (w.article ? w.article + " " : "") + w.german },
        { label: "Türkçe", key: "turkish" },
        { label: "Çıkma", num: true, key: "seen" },
        { label: "İpucu %", num: true, key: "hintRate" },
        { label: "Ort. süre (sn)", num: true, key: "avgSeconds" },
        { label: "Ort. yanlış", num: true, key: "avgWrong" },
        { label: "Öğrenen", num: true, key: "learnedBy" },
        { label: "Zorluk", num: true, key: "difficulty", render: (w) => (w.difficulty === null ? "–" : el("span", { class: "diffscore", style: `--d:${w.difficulty}` }, w.difficulty)) },
        { label: "Uyarı", key: "warning", render: (w) => (w.warning ? el("span", { class: "badge yellow" }, w.warning) : "") },
        { label: "", render: (w) => el("button", { class: "link", onclick: () => wordTrend(w) }, "grafik") },
      ];
      const avg = Object.entries(d.avgDifficulty).map(([k, v]) => `${k}: ${v}`).join(" · ");
      body.replaceChildren(el("div", { class: "card" },
        el("div", { class: "toolbar" }, el("p", { class: "muted small grow" }, `Seviye ortalama zorlukları: ${avg || "henüz yeterli veri yok (kelime başına en az 5 çıkma)"}`), csvButton("kelime-istatistikleri", cols.filter((c) => c.label), d.items)),
        table(cols, d.items, { rowClass: (w) => (w.isActive ? "" : "muted"), empty: "Bu listede kelime yok (en az 3 kez çıkmış kelimeler sayılır)." }),
        pager(d.total, d.page, 50, (pg) => { wsState.page = pg; load(); })));
    } catch (e) { body.replaceChildren(el("p", { class: "error" }, e.message)); }
  }

  async function wordTrend(w) {
    modal(loader());
    try {
      const rows = await api(`/stats/words/${w.id}`);
      const c = el("canvas");
      modal(el("h2", {}, `${w.article ? w.article + " " : ""}${w.german}: günlük`), rows.length ? el("div", { class: "chart", style: "height:280px" }, c) : el("p", { class: "muted" }, "Henüz kayıt yok."),
        el("div", { class: "actions" }, el("button", { class: "secondary", onclick: closeModal }, "Kapat")));
      if (rows.length) chart(c, { type: "line", data: { labels: rows.map((r) => shortDay(r.date)), datasets: [
        { label: "Çıkma", data: rows.map((r) => r.seen), borderColor: COLORS[0], yAxisID: "y" },
        { label: "İpucu", data: rows.map((r) => r.hinted), borderColor: COLORS[1], yAxisID: "y" },
        { label: "Ort. süre (sn)", data: rows.map((r) => r.avgSeconds), borderColor: COLORS[2], yAxisID: "y1" }] },
        options: { scales: { y: { beginAtZero: true, ticks: { precision: 0 } }, y1: { position: "right", beginAtZero: true, grid: { drawOnChartArea: false } } } } });
    } catch (e) { closeModal(); fail(e); }
  }

  async function loadGuesses() {
    try {
      const list = await api("/stats/wrong-guesses?minPlayers=" + minPlayers.value);
      guesses.replaceChildren(table([
        { label: "Denenen", render: (g) => el("code", {}, g.text) },
        { label: "Deneme", num: true, key: "tries" },
        { label: "Oyuncu", num: true, key: "players" },
        { label: "Son", render: (g) => dt(g.last) },
        { label: "", render: (g) => g.inList ? el("span", { class: "muted small" }, "listede var") : el("span", {},
            el("button", { class: "link", onclick: () => wordForm(null, { prefill: { german: g.text[0] + g.text.slice(1).toLowerCase(), type: "N" }, onSaved: loadGuesses }) }, "Listeye ekle"), " · ",
            el("button", { class: "link", onclick: action(async () => { await api(`/stats/wrong-guesses/${encodeURIComponent(g.text)}/ignore`, { method: "POST" }); toast("Yok sayıldı.", "ok"); loadGuesses(); }) }, "Yok say")) },
      ], list, { empty: "Kayıt yok." }));
    } catch (e) { guesses.replaceChildren(el("p", { class: "error" }, e.message)); }
  }
  load(); loadGuesses();
}
// ---------------- KEL-59: Oyuncular ----------------
const playersState = { q: "", status: "", sort: "score", dir: "desc", page: 1 };
const STATUS_TR = { active: "aktif", banned: "askıda" };

async function pagePlayers(view) {
  const results = el("div", {}, loader());
  const search = el("input", { type: "search", placeholder: "İsim ara", value: playersState.q, class: "grow" });
  let t;
  search.addEventListener("input", () => { clearTimeout(t); t = setTimeout(() => { playersState.q = search.value.trim(); playersState.page = 1; load(); }, 250); });
  const status = select([["", "Tümü"], ["active7", "Son 7 günde oynayan"], ["never", "Hiç bölüm bitirmemiş"], ["banned", "Askıya alınmış"], ["hidden", "Skor tablosunda gizli"]], playersState.status);
  status.addEventListener("change", () => { playersState.status = status.value; playersState.page = 1; load(); });
  view.replaceChildren(
    ...setTitle("Oyuncular", "Oyuncu ara, ayrıntılarını gör; isim düzelt, askıya al, skor tablosundan gizle veya sil."),
    el("div", { class: "toolbar" }, search, el("label", {}, "Filtre", status), el("button", { class: "secondary", onclick: cleanup }, "🧹 Eski hesapları temizle")),
    results);

  async function load() {
    try {
      const p = new URLSearchParams({ sort: playersState.sort, dir: playersState.dir, page: playersState.page });
      if (playersState.q) p.set("q", playersState.q);
      if (playersState.status) p.set("status", playersState.status);
      const d = await api("/players?" + p);
      const cols = [
        { label: "İsim", sort: "name", render: (x) => [el("a", { href: `#/players/${x.id}` }, x.name), x.suspicious ? el("span", { class: "badge red", title: x.suspicious }, " şüpheli") : null], csv: (x) => x.name },
        { label: "Puan", sort: "score", num: true, render: (x) => num(x.score), key: "score" },
        { label: "Altın", num: true, key: "coins" },
        { label: "Bölüm", sort: "level", num: true, key: "level" },
        { label: "Seviye", render: (x) => cefrBadge(x.cefr), csv: (x) => x.cefr },
        { label: "Öğrendiği", sort: "learned", num: true, key: "learned" },
        { label: "Kayıt", sort: "created", render: (x) => day(x.createdAt), csv: (x) => x.createdAt },
        { label: "Son oynama", sort: "last", render: (x) => dt(x.lastPlayedAt), csv: (x) => x.lastPlayedAt },
        { label: "Durum", render: (x) => [el("span", { class: "badge " + (x.status === "banned" ? "red" : "green") }, STATUS_TR[x.status] || x.status), x.hidden ? el("span", { class: "badge gray" }, "gizli") : null], csv: (x) => x.status + (x.hidden ? " gizli" : "") },
      ];
      results.replaceChildren(
        el("div", { class: "toolbar" }, el("span", { class: "grow" }), csvButton("oyuncular", cols, d.items)),
        table(cols, d.items, { sort: playersState.sort, dir: playersState.dir, onSort: (s, dir) => { playersState.sort = s; playersState.dir = dir; load(); }, rowClass: (x) => (x.status === "banned" ? "muted" : "") }),
        pager(d.total, d.page, 50, (pg) => { playersState.page = pg; load(); }));
    } catch (e) { results.replaceChildren(el("p", { class: "error" }, e.message)); }
  }

  async function cleanup() {
    modal(loader());
    try {
      const list = await api("/players/cleanup");
      if (!list.length) return modal(el("h2", {}, "Eski hesapları temizle"), el("p", {}, "6 aydan uzun süredir oynamamış ve 0 puanlı hesap yok."), el("div", { class: "actions" }, el("button", { onclick: closeModal }, "Tamam")));
      const go = action(async () => {
        if (!(await confirmBox("Hesapları sil", `${list.length} hesap kalıcı olarak silinecek. İstatistikleri anonim olarak kalır.`, { ok: "Sil", danger: true, requireText: "SIL" }))) return;
        const r = await api("/players/cleanup", { method: "POST", body: { ids: list.map((x) => x.id) } });
        toast(`${r.deleted} hesap silindi.`, "ok"); load();
      });
      modal(el("h2", {}, "Eski hesapları temizle"), el("p", {}, `6 aydan uzun süredir oynamamış ve 0 puanlı ${list.length} hesap:`),
        table([{ label: "İsim", key: "name" }, { label: "Kayıt", render: (x) => day(x.createdAt) }, { label: "Son oynama", render: (x) => dt(x.lastPlayedAt) }], list.slice(0, 100)),
        el("div", { class: "actions" }, el("button", { class: "secondary", onclick: closeModal }, "Vazgeç"), el("button", { class: "danger", onclick: go }, `${list.length} hesabı sil`)));
    } catch (e) { closeModal(); fail(e); }
  }
  load();
}

async function pagePlayer(view, id) {
  view.replaceChildren(loader());
  let d;
  try { d = await api("/players/" + id); } catch (e) { return view.replaceChildren(el("p", { class: "error" }, e.status === 404 ? "Oyuncu bulunamadı." : e.message), el("a", { href: "#/players" }, "← Oyuncular")); }
  const p = d.player;
  const reload = () => pagePlayer(view, id);
  const post = (act, msg) => action(async () => { await api(`/players/${id}/${act}`, { method: "POST" }); toast(msg, "ok"); reload(); });

  const rename = () => {
    const input = el("input", { value: p.name, maxlength: 20 });
    const err = el("p", { class: "error", hidden: true });
    modal(el("h2", {}, "İsmi düzelt"), el("label", {}, "Yeni isim", input), err,
      el("div", { class: "actions" }, el("button", { class: "secondary", onclick: closeModal }, "Vazgeç"),
        el("button", { onclick: action(async () => { try { await api(`/players/${id}/name`, { method: "PUT", body: { name: input.value } }); closeModal(); toast("İsim değişti.", "ok"); reload(); } catch (e) { err.textContent = e.message; err.hidden = false; } }) }, "Kaydet")));
    input.focus();
  };
  const adjust = () => {
    const score = el("input", { type: "number", value: 0, step: 1 }), coins = el("input", { type: "number", value: 0, step: 1 });
    const reason = el("input", { placeholder: "örn. hata nedeniyle kaybolan puan", maxlength: 200 });
    const err = el("p", { class: "error", hidden: true });
    modal(el("h2", {}, "Puan / altın düzelt"), el("p", { class: "muted small" }, "Eksi değer düşürür. Sebep denetim kaydına yazılır."),
      el("div", { class: "form-grid" }, el("label", {}, "Puan farkı", score), el("label", {}, "Altın farkı", coins), el("label", { class: "full" }, "Sebep *", reason)), err,
      el("div", { class: "actions" }, el("button", { class: "secondary", onclick: closeModal }, "Vazgeç"),
        el("button", { onclick: action(async () => { try { const r = await api(`/players/${id}/adjust`, { method: "POST", body: { score: +score.value || 0, coins: +coins.value || 0, reason: reason.value } }); closeModal(); toast(`Yeni puan ${num(r.score)}, altın ${num(r.coins)}.`, "ok"); reload(); } catch (e) { err.textContent = e.message; err.hidden = false; } }) }, "Uygula")));
  };
  const recovery = action(async () => {
    if (!(await confirmBox("Yeni kurtarma kodu", "Oyuncunun eski kurtarma kodu geçersiz olur. Yeni kodu oyuncuya güvenli bir yoldan iletin.", { ok: "Kod oluştur" }))) return;
    const r = await api(`/players/${id}/recovery`, { method: "POST" });
    modal(el("h2", {}, "Yeni kurtarma kodu"), el("p", {}, "Bu kod sadece şimdi gösteriliyor, bir daha görülemez:"),
      el("div", { class: "code-box" }, r.recoveryCode),
      el("div", { class: "actions" }, el("button", { class: "secondary", onclick: () => navigator.clipboard?.writeText(r.recoveryCode).then(() => toast("Kopyalandı.", "ok")) }, "Kopyala"), el("button", { onclick: () => { closeModal(); reload(); } }, "Tamam")));
  });
  const revoke = action(async () => {
    if (!(await confirmBox("Tüm cihazlardan çıkış", "Oyuncu tüm cihazlarda oturumdan çıkar; tekrar girmek için kurtarma kodu gerekir.", { ok: "Çıkış yaptır", danger: true }))) return;
    const r = await api(`/players/${id}/revoke-tokens`, { method: "POST" });
    toast(`${r.revoked} cihaz oturumu kapatıldı.`, "ok"); reload();
  });
  const del = action(async () => {
    if (!(await confirmBox("Oyuncuyu sil", `${p.name} ve tüm ilerlemesi kalıcı olarak silinir (DSGVO talebi). Oyun istatistikleri anonim olarak kalır.`, { ok: "Kalıcı olarak sil", danger: true, requireText: "SIL" }))) return;
    await api(`/players/${id}?confirm=SIL`, { method: "DELETE" });
    toast("Oyuncu silindi.", "ok"); location.hash = "#/players";
  });
  const ban = action(async () => {
    if (p.status === "banned") return post("unban", "Askı kaldırıldı.")();
    if (!(await confirmBox("Askıya al", `${p.name} oyuna giremez ve skor tablosunda görünmez.`, { ok: "Askıya al", danger: true }))) return;
    await api(`/players/${id}/ban`, { method: "POST" }); toast("Oyuncu askıya alındı.", "ok"); reload();
  });

  const lc = Object.fromEntries(d.learnedByCefr.map((x) => [x.cefr, x.count]));
  view.replaceChildren(
    el("p", {}, el("a", { href: "#/players" }, "← Oyuncular")),
    ...setTitle(p.name, `Kayıt ${dt(p.createdAt)} · son oynama ${dt(p.lastPlayedAt)} · ${p.hasRecoveryCode ? "kurtarma kodu var" : "kurtarma kodu yok"}`),
    p.suspicious ? el("p", { class: "badge red" }, "⚠ " + p.suspicious) : null,
    el("div", { class: "stat-grid" },
      statCard("Puan", p.score), statCard("Altın", p.coins), statCard("Bölüm", p.level), statCard("Toplam yıldız", p.totalStars),
      statCard("Bitirilen bölüm", p.completedLevels), statCard("Öğrenilen kelime", d.learned.length),
      el("div", { class: "stat-card" }, el("div", { class: "label" }, "Seviyelere göre"), el("div", { class: "small" }, ["A1", "A2", "B1", "B2"].map((c) => [cefrBadge(c), " ", num(lc[c] || 0), "  "])))),
    el("div", { class: "toolbar card" },
      el("span", { class: "badge " + (p.status === "banned" ? "red" : "green") }, STATUS_TR[p.status] || p.status), p.hidden ? el("span", { class: "badge gray" }, "skor tablosunda gizli") : null,
      el("span", { class: "grow" }),
      el("button", { class: "secondary", onclick: rename }, "✏ İsmi düzelt"),
      el("button", { class: "secondary", onclick: adjust }, "± Puan/altın"),
      el("button", { class: "secondary", onclick: p.hidden ? post("show", "Skor tablosunda görünüyor.") : post("hide", "Skor tablosundan gizlendi.") }, p.hidden ? "Tabloda göster" : "Tablodan gizle"),
      el("button", { class: "secondary", onclick: recovery }, "🔑 Yeni kurtarma kodu"),
      el("button", { class: "secondary", onclick: revoke }, `Cihazlardan çıkış (${d.tokens.length})`),
      el("button", { class: p.status === "banned" ? "secondary" : "danger", onclick: ban }, p.status === "banned" ? "Askıyı kaldır" : "Askıya al"),
      el("button", { class: "danger", onclick: del }, "🗑 Sil")),
    el("div", { class: "card" }, el("h3", {}, "Son bölümler"), table([
      { label: "Başlangıç", render: (s) => dt(s.startedAt) },
      { label: "Bölüm", num: true, key: "levelNo" },
      { label: "Durum", render: (s) => (s.completedAt ? el("span", { class: "badge green" }, "bitti") : el("span", { class: "badge gray" }, "yarım")) },
      { label: "Süre (sn)", num: true, render: (s) => s.durationSec ?? "–" },
      { label: "Yıldız", num: true, render: (s) => (s.stars ? "★".repeat(s.stars) : "–") },
      { label: "İpucu", num: true, key: "hintsUsed" },
      { label: "Puan", num: true, render: (s) => num(s.score) },
      { label: "Platform", render: (s) => (PLATFORM_NAMES[s.platform] || s.platform || "–") + (s.isPwa ? " (uygulama)" : "") },
    ], d.sessions, { empty: "Kayıt yok." })),
    el("div", { class: "card" }, el("h3", {}, "Öğrendiği kelimeler"), table([
      { label: "Seviye", render: (w) => cefrBadge(w.cefr) },
      { label: "Kelime", render: (w) => [articleSpan(w.article), " ", w.german] },
      { label: "Türkçe", key: "turkish" },
      { label: "Kutu", num: true, key: "box" },
      { label: "Bulma", num: true, key: "timesFound" },
      { label: "Son görülme", render: (w) => dt(w.lastSeen) },
    ], d.learned, { empty: "Henüz kelime öğrenmedi." })),
    el("div", { class: "card" }, el("h3", {}, "Yönetim geçmişi"), auditList(d.history)));
}

// ---------------- KEL-60: Denetim kaydı ----------------
const ACTION_TR = {
  "login": "giriş", "login.failed": "hatalı giriş", "word.create": "kelime eklendi", "word.update": "kelime düzenlendi", "word.delete": "kelime silindi",
  "word.deactivate": "kelime pasif yapıldı", "word.bulk": "toplu kelime işlemi", "import.apply": "içe aktarma", "import.revert": "içe aktarma geri alındı",
  "backup.create": "yedek alındı", "player.rename": "isim düzeltildi", "player.ban": "askıya alındı", "player.unban": "askı kaldırıldı",
  "player.hide": "tablodan gizlendi", "player.show": "tabloda gösterildi", "player.revoke-tokens": "cihazlardan çıkış", "player.recovery": "yeni kurtarma kodu",
  "player.adjust": "puan/altın düzeltildi", "player.delete": "oyuncu silindi", "player.cleanup": "eski hesaplar silindi",
  "setting.update": "ayar değişti", "guess.ignore": "deneme yok sayıldı",
  "improvement.create": "iyileştirme eklendi", "improvement.update": "iyileştirme düzenlendi", "improvement.approval-dropped": "metin değişti, onay düştü",
  "improvement.proposed": "yeniden değerlendirmeye alındı", "improvement.approved": "iyileştirme onaylandı", "improvement.in_progress": "yapılıyor", "improvement.awaiting_push": "push bekliyor",
  "improvement.released": "yayında", "improvement.deferred": "iyileştirme ertelendi", "improvement.rejected": "iyileştirme reddedildi",
  "feedback.link": "mesaj bağlandı", "feedback.status": "mesaj durumu değişti", "feedback.delete": "mesaj silindi", "agent.read": "Claude okudu",
};
function parseJson(s) { if (!s) return null; try { return JSON.parse(s); } catch { return s; } }
function diffView(before, after) {
  const b = parseJson(before), a = parseJson(after);
  if ((b && typeof b !== "object") || (a && typeof a !== "object")) return el("code", { class: "small" }, JSON.stringify(b ?? a));
  const keys = [...new Set([...Object.keys(b || {}), ...Object.keys(a || {})])];
  const show = (v) => (v === null || v === undefined || v === "" ? "–" : typeof v === "object" ? JSON.stringify(v) : String(v));
  return el("div", { class: "diff-list small" }, keys.map((k) => {
    const x = b?.[k], y = a?.[k];
    if (b && a && JSON.stringify(x) === JSON.stringify(y)) return null;
    return el("div", {}, el("strong", {}, k + ": "), b ? el("span", { class: "old" }, show(x)) : null, b && a ? " → " : "", a ? el("span", { class: "new" }, show(y)) : null);
  }));
}
function auditList(items) {
  return table([
    { label: "Zaman", render: (a) => dt(a.at) },
    { label: "Yönetici", key: "admin" },
    { label: "İşlem", render: (a) => ACTION_TR[a.action] || a.action },
    { label: "Değişiklik", render: (a) => diffView(a.before, a.after) },
  ], items || [], { empty: "Kayıt yok." });
}

const auditState = { action: "", entity: "", from: "", to: "", page: 1 };
async function pageAudit(view) {
  const results = el("div", {}, loader());
  const actionSel = el("select", {}, el("option", { value: "" }, "Tüm işlemler"));
  actionSel.addEventListener("change", () => { auditState.action = actionSel.value; auditState.page = 1; load(); });
  const entity = select([["", "Tümü"], ["word", "kelime"], ["player", "oyuncu"], ["import", "içe aktarma"], ["setting", "ayar"], ["backup", "yedek"], ["improvement", "iyileştirme"], ["feedback", "mesaj"]], auditState.entity);
  entity.addEventListener("change", () => { auditState.entity = entity.value; auditState.page = 1; load(); });
  const from = el("input", { type: "date", value: auditState.from }), to = el("input", { type: "date", value: auditState.to });
  const dates = () => { auditState.from = from.value; auditState.to = to.value; auditState.page = 1; load(); };
  from.addEventListener("change", dates); to.addEventListener("change", dates);
  view.replaceChildren(...setTitle("Denetim kaydı", "Panelde yapılan her değişiklik: kim, ne zaman, neyi neye çevirdi. Kayıtlar 1 yıl saklanır."),
    el("div", { class: "toolbar" }, el("label", {}, "İşlem", actionSel), el("label", {}, "Kayıt türü", entity), el("label", {}, "Başlangıç", from), el("label", {}, "Bitiş", to)),
    results);
  async function load() {
    try {
      const p = new URLSearchParams({ page: auditState.page });
      for (const k of ["action", "entity", "from", "to"]) if (auditState[k]) p.set(k, auditState[k]);
      const d = await api("/audit?" + p);
      if (actionSel.options.length === 1) for (const a of d.actions) actionSel.append(el("option", { value: a, selected: a === auditState.action }, ACTION_TR[a] || a));
      const link = (a) => a.entityType === "word" && a.entityId ? el("button", { class: "link", onclick: () => wordForm(+a.entityId) }, "kelime #" + a.entityId)
        : a.entityType === "player" && a.entityId ? el("a", { href: `#/players/${a.entityId}` }, "oyuncu #" + a.entityId)
        : a.entityType === "improvement" && a.entityId ? el("a", { href: `#/improvements/${a.entityId}` }, "IY-" + a.entityId)
        : a.entityType === "feedback" && a.entityId ? "MSJ-" + a.entityId
        : a.entityType === "import" && a.entityId ? el("a", { href: `#/words?batch=${a.entityId}` }, "yükleme #" + a.entityId)
        : [a.entityType, a.entityId].filter(Boolean).join(" ");
      results.replaceChildren(table([
        { label: "Zaman", render: (a) => dt(a.at) },
        { label: "Yönetici", key: "admin" },
        { label: "İşlem", render: (a) => ACTION_TR[a.action] || a.action },
        { label: "Kayıt", render: link },
        { label: "Değişiklik", render: (a) => diffView(a.before, a.after) },
        { label: "IP", render: (a) => el("small", { class: "muted" }, a.ip || "–") },
      ], d.items, { rowClass: (a) => (a.action === "login.failed" ? "row-error" : "") }), pager(d.total, d.page, 50, (pg) => { auditState.page = pg; load(); }));
    } catch (e) { results.replaceChildren(el("p", { class: "error" }, e.message)); }
  }
  load();
}

// ---------------- KEL-60: Oyun ayarları ----------------
async function pageSettings(view) {
  view.replaceChildren(loader());
  let list;
  try { list = await api("/settings"); } catch (e) { return view.replaceChildren(el("p", { class: "error" }, e.message)); }
  const groups = [...new Set(list.map((s) => s.group))];
  view.replaceChildren(...setTitle("Oyun ayarları", "Değişiklikler kaydedildiği anda yeni bölümlerde geçerli olur; yeniden başlatma gerekmez. Boş bırakıp kaydetmek varsayılana döndürür."),
    ...groups.map((g) => el("div", { class: "card" }, el("h3", {}, g), list.filter((s) => s.group === g).map(settingRow))));

  function settingRow(s) {
    const textLike = s.kind === "text" || s.kind === "lines";
    const input = s.kind === "int" ? el("input", { type: "number", value: s.value, min: s.min, max: s.max, step: 1 })
      : s.kind === "bool" ? el("select", {}, el("option", { value: "1", selected: s.value === "1" }, "Açık"), el("option", { value: "0", selected: s.value !== "1" }, "Kapalı"))
      : s.kind === "choice" ? el("select", {}, s.options.map((o) => el("option", { value: o.value, selected: o.value === s.value }, o.label)))
      : s.kind === "lines" ? el("textarea", { rows: 4, spellcheck: "false", maxlength: s.max || 5000 }, s.value)
      : s.kind === "mix" || s.kind === "counts" ? el("textarea", { rows: 3, spellcheck: "false" }, s.value.split(/;\s*/).join(";\n"))
      : el("input", { value: s.value, maxlength: s.max || 200 });
    const err = el("p", { class: "error small", hidden: true });
    const state = el("span", { class: "badge " + (s.isDefault ? "gray" : "yellow") }, s.isDefault ? "varsayılan" : "değiştirildi");
    const save = (value) => action(async () => {
      err.hidden = true;
      try {
        const r = await api("/settings/" + encodeURIComponent(s.key), { method: "PUT", body: { value } });
        s.value = r.value; s.isDefault = r.isDefault;
        input.value = s.kind === "mix" || s.kind === "counts" ? r.value.split(/;\s*/).join(";\n") : r.value;
        state.className = "badge " + (r.isDefault ? "gray" : "yellow"); state.textContent = r.isDefault ? "varsayılan" : "değiştirildi";
        toast(`${s.label} kaydedildi.`, "ok");
      } catch (e) { err.textContent = e.message; err.hidden = false; }
    });
    const value = () => (s.kind === "lines" ? input.value : input.tagName === "TEXTAREA" ? input.value.split("\n").map((x) => x.trim()).filter(Boolean).join("; ").replace(/;\s*;/g, ";") : input.value);
    return el("div", { class: "setting" },
      el("div", { class: "setting-head" }, el("strong", {}, s.label), state),
      s.help ? el("p", { class: "muted small" }, s.help) : null,
      el("div", { class: "toolbar" }, input,
        el("button", { onclick: (e) => save(value())(e) }, "Kaydet"),
        el("button", { class: "secondary", title: "Varsayılan: " + s.default, onclick: (e) => save(textLike ? s.default : "")(e) }, "Varsayılana dön")),
      el("p", { class: "muted small" }, "Varsayılan: ", el("code", {}, s.kind === "bool" ? (s.default === "1" ? "Açık" : "Kapalı") : s.kind === "choice" ? s.options.find((o) => o.value === s.default)?.label : s.default || "(boş)")), err);
  }
}
// ---------------- KEL-92: İyileştirmeler ve gelen mesajlar ----------------
const IMP = {
  status: { proposed: ["Önerildi", ""], approved: ["Onaylandı", "green"], in_progress: ["Yapılıyor", "yellow"], awaiting_push: ["Push bekliyor", "orange"], released: ["Yayında", "green"], deferred: ["Ertelendi", "gray"], rejected: ["Reddedildi", "red"] },
  priority: { urgent: ["Acil", "red"], high: ["Yüksek", "orange"], medium: ["Orta", "yellow"], low: ["Düşük", "gray"] },
  kind: { bug: "Hata", word: "Kelime", gameplay: "Oynanış", look: "Görünüm", tech: "Teknik" },
  size: { small: "Küçük", medium: "Orta", large: "Büyük" },
  timing: { week: "Bu hafta", month: "Bu ay", later: "Sonra" },
};
const SCREEN_TR = { map: "harita", game: "oyun", account: "hesabım", dict: "sözlük", lb: "skorlar" };
const impBadge = (group, v) => el("span", { class: "badge " + (IMP[group][v]?.[1] || "") }, IMP[group][v]?.[0] || v);
const impOptions = (group) => Object.entries(IMP[group]).map(([k, v]) => [k, Array.isArray(v) ? v[0] : v]);
const dateOnly = (s) => (s ? s.split("-").reverse().join(".") : "–");
const improvementsState = { filter: "waiting" };
const messagesState = { status: "new", q: "", page: 1 };

function improvementTabs(active, waiting, newMessages) {
  const tab = (key, href, label) => el("button", { class: key === active ? "on" : "", onclick: () => (location.hash = href) }, label);
  return el("div", { class: "tabs" },
    tab("list", "#/improvements", waiting ? `İyileştirmeler (${waiting} karar bekliyor)` : "İyileştirmeler"),
    tab("messages", "#/improvements/messages", newMessages ? `Gelen mesajlar (${newMessages} yeni)` : "Gelen mesajlar"));
}

async function pageImprovements(view) {
  view.replaceChildren(loader());
  const d = await api("/improvements");
  const order = Object.keys(IMP.priority);
  const filters = {
    waiting: ["Karar bekleyen", (x) => x.waiting],
    active: ["Onaylanan ve yapılan", (x) => ["approved", "in_progress", "awaiting_push"].includes(x.status)],
    released: ["Yayında", (x) => x.status === "released"],
    deferred: ["Ertelenen", (x) => x.status === "deferred"],
    rejected: ["Reddedilen", (x) => x.status === "rejected"],
    all: ["Tümü", () => true],
  };
  const results = el("div");
  const chips = el("div", { class: "toolbar chips" });
  const draw = () => {
    chips.replaceChildren(...Object.entries(filters).map(([k, [label, test]]) =>
      el("button", { class: "chip" + (improvementsState.filter === k ? " on" : ""), onclick: () => { improvementsState.filter = k; draw(); } }, `${label} (${d.items.filter(test).length})`)));
    const rows = d.items.filter(filters[improvementsState.filter][1]).sort((a, b) => order.indexOf(a.priority) - order.indexOf(b.priority) || b.players - a.players || b.id - a.id);
    results.replaceChildren(table([
      { label: "Kod", render: (x) => el("a", { href: "#/improvements/" + x.id }, x.code) },
      { label: "Başlık", render: (x) => el("a", { href: "#/improvements/" + x.id }, x.title) },
      { label: "Öncelik", render: (x) => impBadge("priority", x.priority) },
      { label: "Tür", render: (x) => IMP.kind[x.kind] },
      { label: "Oyuncu", num: true, key: "players" },
      { label: "Büyüklük", render: (x) => IMP.size[x.size] },
      { label: "Zaman", render: (x) => IMP.timing[x.timing] },
      { label: "Durum", render: (x) => [impBadge("status", x.status), x.status === "deferred" ? el("span", { class: "muted small" }, " " + dateOnly(x.deferUntil)) : null, x.releasedVersion ? el("span", { class: "muted small" }, " v" + x.releasedVersion) : null] },
    ], rows, { empty: "Bu listede iyileştirme yok." }));
  };
  view.replaceChildren(
    ...setTitle("İyileştirmeler", "Oyuncu mesajlarından çıkan öneriler. Her önerinin kodu (IY-7) değişmez. Sen onaylamadan hiçbiri yapılmaz."),
    improvementTabs("list", d.items.filter((x) => x.waiting).length, d.newMessages),
    el("div", { class: "toolbar" }, chips, el("span", { class: "grow" }), el("button", { onclick: () => improvementForm(null) }, "＋ Yeni iyileştirme")),
    results);
  draw();
}

/** Yeni öneri ya da metni düzenleme. feedback verilirse mesaj öneriye bağlanır. */
function improvementForm(item, { feedback, approved, onSaved } = {}) {
  const x = item || { title: "", rationale: "", idea: "", plan: "", risks: "", priority: "medium", kind: "gameplay", size: "medium", timing: "later", jiraKey: "" };
  const f = {
    title: el("input", { value: x.title, maxlength: 120 }),
    priority: select(impOptions("priority"), x.priority), kind: select(impOptions("kind"), x.kind),
    size: select(impOptions("size"), x.size), timing: select(impOptions("timing"), x.timing),
    rationale: el("textarea", { rows: 3, maxlength: 4000 }, x.rationale), plan: el("textarea", { rows: 4, maxlength: 4000 }, x.plan),
    idea: el("textarea", { rows: 3, maxlength: 4000 }, x.idea), risks: el("textarea", { rows: 2, maxlength: 4000 }, x.risks),
    jiraKey: el("input", { value: x.jiraKey || "", placeholder: "KEL-92", maxlength: 20 }),
  };
  const err = el("p", { class: "error", hidden: true });
  const save = action(async () => {
    err.hidden = true;
    const fields = Object.fromEntries(Object.entries(f).map(([k, n]) => [k, n.value]));
    try {
      if (item) {
        const r = await api("/improvements/" + item.id, { method: "PUT", body: { fields, rev: item.rev } });
        closeModal(); toast(r.approvalDropped ? "Metin değişti, onay düştü. Yeniden onaylaman gerekiyor." : "Kaydedildi.", "ok"); onSaved?.();
      } else {
        const r = await api("/improvements", { method: "POST", body: { fields, feedbackIds: feedback ? [feedback.id] : [] } });
        closeModal(); toast(`${r.code} eklendi.`, "ok"); location.hash = "#/improvements/" + r.id;
      }
      refreshSummary();
    } catch (e) { err.textContent = e.message; err.hidden = false; }
  });
  modal(el("h2", {}, item ? `${item.code} düzenle` : "Yeni iyileştirme"),
    approved ? el("p", { class: "badge yellow" }, "Metin alanlarını değiştirirsen onay düşer.") : null,
    feedback ? el("blockquote", { class: "msg-text" }, feedback.text) : null,
    el("div", { class: "form-grid" }, el("label", { class: "full" }, "Başlık *", f.title),
      el("label", {}, "Öncelik", f.priority), el("label", {}, "Tür", f.kind), el("label", {}, "Büyüklük", f.size), el("label", {}, "Önerilen zaman", f.timing),
      el("label", { class: "full" }, "Gerekçe", f.rationale), el("label", { class: "full" }, "Yapılacaklar", f.plan),
      el("label", { class: "full" }, "Claude'un fikri", f.idea), el("label", { class: "full" }, "Riskler", f.risks), el("label", {}, "Jira kodu", f.jiraKey)),
    err, el("div", { class: "actions" }, el("button", { class: "secondary", onclick: closeModal }, "Vazgeç"), el("button", { onclick: save }, "Kaydet")));
  f.title.focus();
}

async function pageImprovement(view, id) {
  view.replaceChildren(loader());
  let d;
  try { d = await api("/improvements/" + id); }
  catch (e) { return view.replaceChildren(el("p", { class: "error" }, e.status === 404 ? "İyileştirme bulunamadı." : e.message), el("a", { href: "#/improvements" }, "← İyileştirmeler")); }
  const x = d.item;
  const reload = () => { refreshSummary(); return pageImprovement(view, id); };
  const move = (status, extra, msg) => async () => {
    await api(`/improvements/${id}/status`, { method: "POST", body: { status, rev: x.rev, textHash: d.textHash, ...extra } });
    closeModal(); toast(msg, "ok"); await reload();
  };
  /** Not (ve gerekirse tarih/sürüm) soran küçük pencere */
  const ask = (title, status, msg, { field, label, type, value, danger, ok } = {}) => () => {
    const input = field ? el("input", { type, value }) : null, note = el("textarea", { rows: 2, maxlength: 1000 });
    const err = el("p", { class: "error", hidden: true });
    const go = action(async () => {
      try { await move(status, { note: note.value, ...(field ? { [field]: input.value || null } : {}) }, msg)(); }
      catch (e) { err.textContent = e.message; err.hidden = false; }
    });
    modal(el("h2", {}, title), input ? el("label", {}, label, input) : null, el("label", {}, "Not (isteğe bağlı)", note), err,
      el("div", { class: "actions" }, el("button", { class: "secondary", onclick: closeModal }, "Vazgeç"), el("button", { class: danger ? "danger" : "", onclick: go }, ok)));
    (input || note).focus();
  };
  const inDays = (n) => iso(new Date(Date.now() + n * 864e5));
  const buttons = {
    approved: () => (x.status === "in_progress" ? el("button", { class: "secondary", onclick: action(move("approved", {}, "Onaylandı durumuna döndü.")) }, "↩ Başlamadı")
      : el("button", { class: "ok", onclick: action(move("approved", {}, `${x.code} onaylandı.`)) }, "✓ Onayla")),
    in_progress: () => el("button", { class: "secondary", onclick: action(move("in_progress", {}, "Yapılıyor.")) }, x.status === "awaiting_push" ? "↩ Yapılıyor'a döndür" : "Yapılıyor"),
    awaiting_push: () => el("button", { class: "secondary", onclick: action(move("awaiting_push", {}, "Push bekliyor.")) }, "Push bekliyor"),
    released: () => el("button", { onclick: ask("Yayında", "released", "Yayında olarak işaretlendi.", { field: "version", label: "Yayınlandığı sürüm", type: "text", value: "", ok: "Kaydet" }) }, "🚀 Yayında"),
    proposed: () => el("button", { class: "secondary", onclick: action(move("proposed", {}, "Yeniden karar bekliyor.")) }, x.status === "approved" ? "Onayı geri al" : "Yeniden değerlendir"),
    deferred: () => el("button", { class: "secondary", onclick: ask("Ertele", "deferred", "Ertelendi.", { field: "until", label: "Ne zaman yeniden sorulsun?", type: "date", value: inDays(30), ok: "Ertele" }) }, "⏳ Ertele"),
    rejected: () => el("button", { class: "danger", onclick: ask("Reddet", "rejected", "Reddedildi.", { danger: true, ok: "Reddet" }) }, "✕ Reddet"),
  };
  const priority = select(impOptions("priority"), x.priority);
  priority.addEventListener("change", async () => {
    try { await api("/improvements/" + id, { method: "PUT", body: { fields: { priority: priority.value }, rev: x.rev } }); toast("Öncelik değişti.", "ok"); reload(); }
    catch (e) { fail(e); priority.value = x.priority; }
  });
  const note = el("textarea", { rows: 2, maxlength: 1000, placeholder: "Notun…" });
  const addNote = action(async () => {
    if (!note.value.trim()) return;
    await api("/improvements/" + id, { method: "PUT", body: { addNote: note.value, rev: x.rev } }); toast("Not eklendi.", "ok"); reload();
  });
  const section = (title, text) => [el("h3", {}, title), el("p", { class: "pre" + (text ? "" : " muted") }, text || "–")];
  view.replaceChildren(
    el("p", {}, el("a", { href: "#/improvements" }, "← İyileştirmeler")),
    ...setTitle(`${x.code} · ${x.title}`, `${IMP.kind[x.kind]} · ${IMP.size[x.size]} iş · ${IMP.timing[x.timing]} · ekleyen ${x.createdBy}, ${dt(x.createdAt)}`),
    el("div", { class: "toolbar card" }, impBadge("status", x.status),
      x.status === "deferred" ? el("span", { class: "muted small" }, dateOnly(x.deferUntil) + " tarihine kadar") : null,
      x.approvedAt ? el("span", { class: "muted small" }, `Onay: ${x.approvedBy}, ${dt(x.approvedAt)}`) : null,
      x.releasedVersion ? el("span", { class: "muted small" }, "Sürüm " + x.releasedVersion) : null,
      x.jiraKey ? el("a", { href: "https://mehmetkarahuyuk.atlassian.net/browse/" + x.jiraKey, target: "_blank", rel: "noopener noreferrer" }, x.jiraKey) : null,
      el("span", { class: "grow" }), el("label", {}, "Öncelik", priority),
      d.next.map((s) => buttons[s]()),
      x.status === "released" ? null : el("button", { class: "secondary", onclick: () => improvementForm(x, { approved: !!x.approvedHash, onSaved: reload }) }, "✏ Düzenle")),
    el("div", { class: "card" }, section("Gerekçe", x.rationale), section("Yapılacaklar", x.plan), section("Claude'un fikri", x.idea), section("Riskler", x.risks)),
    el("div", { class: "card" }, el("h3", {}, "Notlar"), x.notes ? el("p", { class: "pre" }, x.notes) : null,
      el("div", { class: "toolbar" }, el("label", { class: "grow" }, note), el("button", { class: "secondary", onclick: addNote }, "Not ekle"))),
    el("div", { class: "card" }, el("h3", {}, `Bağlı mesajlar (${d.messages.length})`), d.messages.length ? d.messages.map((m) => messageCard(m, reload)) : el("p", { class: "muted" }, "Bu öneriye bağlı mesaj yok.")),
    el("div", { class: "card" }, el("h3", {}, "Geçmiş"), auditList(d.history)));
}

function messageCard(m, reload) {
  const act = (fn, msg) => action(async () => { await fn(); toast(msg, "ok"); refreshSummary(); await reload(); });
  const post = (path, body) => () => api(`/feedback/${m.id}/${path}`, { method: "POST", body });
  const link = async () => {
    const list = (await api("/improvements")).items.filter((x) => !["released", "rejected"].includes(x.status));
    if (!list.length) return toast("Bağlanacak açık iyileştirme yok. Önce yeni bir tane ekle.", "err");
    const sel = select(list.map((x) => [x.id, `${x.code} · ${x.title}`]), list[0].id);
    modal(el("h2", {}, `${m.code} hangi iyileştirmeye ait?`), el("label", {}, "İyileştirme", sel),
      el("div", { class: "actions" }, el("button", { class: "secondary", onclick: closeModal }, "Vazgeç"),
        el("button", { onclick: act(async () => { await post("link", { improvementId: +sel.value })(); closeModal(); }, "Bağlandı.") }, "Bağla")));
  };
  const del = action(async () => {
    if (!(await confirmBox("Mesajı sil", `${m.code} kalıcı olarak silinir, geri alınamaz.`, { ok: "Sil", danger: true }))) return;
    await api("/feedback/" + m.id, { method: "DELETE" }); toast("Mesaj silindi.", "ok"); refreshSummary(); await reload();
  });
  return el("div", { class: "msg" },
    el("div", { class: "msg-head small muted" }, el("strong", {}, m.code), dt(m.createdAt), el("a", { href: "#/players/" + m.playerId }, m.playerName),
      [`bölüm ${m.levelNo}`, m.screen && (SCREEN_TR[m.screen] || m.screen), PLATFORM_NAMES[m.platform] || m.platform, "v" + m.appVersion].filter(Boolean).join(" · "),
      m.status === "new" ? el("span", { class: "badge yellow" }, "yeni") : m.status === "junk" ? el("span", { class: "badge gray" }, "gereksiz") : null,
      m.improvementId ? el("a", { class: "badge", href: "#/improvements/" + m.improvementId }, "IY-" + m.improvementId) : null),
    el("p", { class: "msg-text" }, m.text),
    el("div", { class: "toolbar" },
      m.improvementId ? el("button", { class: "secondary", onclick: act(post("link", { improvementId: null }), "Bağ kaldırıldı.") }, "Bağı kaldır")
        : [el("button", { class: "secondary", onclick: () => improvementForm(null, { feedback: m }) }, "＋ Yeni iyileştirme"), el("button", { class: "secondary", onclick: action(link) }, "🔗 Var olana bağla")],
      m.status === "junk" ? el("button", { class: "secondary", onclick: act(post("status", { status: "new" }), "Yeniler arasına alındı.") }, "Geri al")
        : el("button", { class: "secondary", onclick: act(post("status", { status: "junk" }), "Gereksiz olarak işaretlendi.") }, "Gereksiz"),
      el("button", { class: "danger", onclick: del }, "🗑 Sil")));
}

async function pageMessages(view) {
  const results = el("div", {}, loader()), tabs = el("div");
  const search = el("input", { type: "search", placeholder: "Mesajlarda ara", value: messagesState.q, class: "grow" });
  let t;
  search.addEventListener("input", () => { clearTimeout(t); t = setTimeout(() => { messagesState.q = search.value.trim(); messagesState.page = 1; load(); }, 250); });
  const status = select([["new", "Yeni"], ["processed", "İşlendi"], ["junk", "Gereksiz"], ["", "Tümü"]], messagesState.status);
  status.addEventListener("change", () => { messagesState.status = status.value; messagesState.page = 1; load(); });
  view.replaceChildren(...setTitle("İyileştirmeler", "Oyuncuların 💬 Fikrini yaz kutusundan gönderdiği mesajlar. 12 ay sonra kendiliğinden silinir."), tabs,
    el("div", { class: "toolbar" }, search, el("label", {}, "Durum", status)), results);
  async function load() {
    try {
      const p = new URLSearchParams({ status: messagesState.status, q: messagesState.q, page: messagesState.page });
      const d = await api("/feedback?" + p);
      if (!d.items.length && d.page > 1) { messagesState.page--; return load(); }   // sayfadaki son mesaj silindi
      tabs.replaceChildren(improvementTabs("messages", 0, d.newMessages));
      results.replaceChildren(d.items.length ? el("div", { class: "card" }, d.items.map((m) => messageCard(m, load))) : el("p", { class: "muted" }, messagesState.q ? "Aramaya uyan mesaj yok." : "Bu durumda mesaj yok."),
        pager(d.total, d.page, 50, (pg) => { messagesState.page = pg; load(); }));
    } catch (e) { results.replaceChildren(el("p", { class: "error" }, e.message)); }
  }
  await load();
}

// ---------------- KEL-51: Menü, yönlendirme ve giriş ----------------
const ROUTES = {
  dashboard: pageDashboard, words: pageWords, import: pageImport, export: pageExport, players: pagePlayers,
  stats: pageStats, "word-stats": pageWordStats, audit: pageAudit, settings: pageSettings, improvements: pageImprovements,
};
let routeSeq = 0;
async function route() {
  const seq = ++routeSeq;
  const [path, query] = (location.hash.replace(/^#\/?/, "") || "dashboard").split("?");
  const parts = path.split("/");
  const params = Object.fromEntries(new URLSearchParams(query || ""));
  const view = $("view");
  clearCharts();
  closeModal();
  document.querySelectorAll("#sidebar a").forEach((a) => a.classList.toggle("active", a.dataset.page === parts[0]));
  document.body.classList.remove("menu-open");
  const fresh = el("div");
  view.replaceChildren(fresh);
  try {
    if (parts[0] === "players" && parts[1]) await pagePlayer(fresh, +parts[1]);
    else if (parts[0] === "improvements" && parts[1]) await (parts[1] === "messages" ? pageMessages(fresh) : pageImprovement(fresh, +parts[1]));
    else if (ROUTES[parts[0]]) await ROUTES[parts[0]](fresh, params);
    else { location.hash = "#/dashboard"; return; }
  } catch (e) { if (seq === routeSeq) fresh.replaceChildren(el("p", { class: "error" }, e.message)); }
  view.focus({ preventScroll: true });
}

async function refreshSummary() {
  try {
    const s = await api("/summary");
    $("top-version").textContent = "v" + s.version;
    $("top-words").textContent = num(s.words) + " aktif kelime";
    $("nav-messages").textContent = s.newMessages || "";
    $("top-players").textContent = num(s.players) + " oyuncu";
  } catch { /* üst bilgi zorunlu değil */ }
}

function initPanel() {
  const d = $("modal");
  d.addEventListener("click", (e) => { if (e.target === d) closeModal(); });   // pencere dışına tıklayınca kapan
  $("menu-toggle").addEventListener("click", () => document.body.classList.toggle("menu-open"));
  $("logout").addEventListener("click", async () => { try { await api("/logout", { method: "POST" }); } finally { location.href = "/admin/login"; } });
  api("/me").then((me) => ($("who").textContent = me.user)).catch(() => {});
  window.addEventListener("hashchange", route);
  refreshSummary();
  setInterval(refreshSummary, 60_000);
  route();
}

function initLogin() {
  const form = $("login-form"), err = $("error");
  form.addEventListener("submit", async (e) => {
    e.preventDefault();
    const btn = form.querySelector("button");
    btn.disabled = true; err.hidden = true;
    try {
      await api("/login", { method: "POST", allow401: true, body: { user: $("user").value, password: $("password").value } });
      location.href = "/admin" + (location.hash || "");
    } catch (ex) {
      err.textContent = ex.message; err.hidden = false;
      $("password").value = "";
    } finally { btn.disabled = false; }
  });
}

if ($("login-form")) initLogin();
else if ($("view")) initPanel();
