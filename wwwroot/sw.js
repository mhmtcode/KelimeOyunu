// KelimeOyunu service worker (KEL-33)
// {{v}} sunucu tarafından wwwroot dosyalarının özetiyle değiştirilir: her yayında yeni cache.
const VERSION = "{{v}}";
const CACHE = "kelimeoyunu-" + VERSION;
const PRECACHE = [
  "/css/game.css?v=" + VERSION,
  "/js/sfx.js?v=" + VERSION,
  "/js/ads.js?v=" + VERSION,
  "/js/game.js?v=" + VERSION,
  "/offline.html",
  "/manifest.webmanifest",
  "/icons/icon-192.png",
  "/icons/icon-512.png",
  "/icons/apple-touch-icon.png",
  "/favicon.ico",
];

self.addEventListener("install", (e) => {
  e.waitUntil(caches.open(CACHE).then((c) => c.addAll(PRECACHE.map((u) => new Request(u, { cache: "reload" })))));
});

self.addEventListener("activate", (e) => {
  e.waitUntil((async () => {
    for (const key of await caches.keys())
      if (key.startsWith("kelimeoyunu-") && key !== CACHE) await caches.delete(key);
    await self.clients.claim();
  })());
});

// Sayfadaki "Yenile" butonu → yeni sürümü hemen etkinleştir
self.addEventListener("message", (e) => { if (e.data === "skip-waiting") self.skipWaiting(); });

self.addEventListener("fetch", (e) => {
  const req = e.request;
  if (req.method !== "GET") return;
  const url = new URL(req.url);
  if (url.origin !== location.origin) return;

  // Puan ve ilerleme hep sunucudan: /api ve /health asla önbelleğe alınmaz
  if (url.pathname.startsWith("/api/") || url.pathname === "/health") return;
  // Yönetim paneli (KEL-50) service worker'dan tamamen geçmez
  if (url.pathname === "/admin" || url.pathname.startsWith("/admin/")) return;

  // Sayfa açılışı: her zaman ağdan (oyun sunucuya bağlı); internet yoksa "Bağlantı yok" ekranı
  if (req.mode === "navigate") {
    e.respondWith((async () => {
      try {
        return await fetch(req);
      } catch {
        const cache = await caches.open(CACHE);
        return (await cache.match("/offline.html")) || Response.error();
      }
    })());
    return;
  }

  // CSS, JS, ikonlar: önce önbellek
  e.respondWith((async () => {
    const cache = await caches.open(CACHE);
    const hit = await cache.match(req);
    if (hit) return hit;
    const res = await fetch(req);
    if (res.ok && res.type === "basic") cache.put(req, res.clone());
    return res;
  })());
});

// ---- Bildirimler: seri hatırlatması (KEL-85), arkadaş ve düello (KEL-143) ----
self.addEventListener("push", (e) => {
  let m = {};
  try { m = e.data?.json() || {}; } catch { /* boş bildirim */ }
  e.waitUntil(self.registration.showNotification(m.title || "Wordfinde", {
    body: m.body || "Bugünün kelimeleri seni bekliyor.",
    icon: "/icons/icon-192.png",
    badge: "/icons/icon-192.png",
    tag: m.tag || "streak",   // aynı türden eskisi durmasın, yenisi yerine geçsin
    renotify: !!m.tag,        // yeni düello haberi, eskisi silinmemiş olsa da ses verir
    lang: "tr",
  }));
});
self.addEventListener("notificationclick", (e) => {
  e.notification.close();
  e.waitUntil((async () => {
    const open = (await self.clients.matchAll({ type: "window", includeUncontrolled: true }))
      .find((c) => !new URL(c.url).pathname.startsWith("/admin"));
    return open ? open.focus() : self.clients.openWindow("/");
  })());
});
