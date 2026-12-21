// KelimeOyunu – reklam katmanı (KEL-66): Google AdSense H5 Games Ads / Ad Placement API
// https://developers.google.com/ad-placement/apis
// Kurallar:
//  * Panelde "Reklamlar açık" kapalıysa ya da yayıncı kimliği yoksa Google kodu HİÇ yüklenmez.
//  * Test modunda data-adbreak-test="on": Google test reklamı gösterir, gelir/sayım olmaz.
//  * Reklam sırasında ses ve bölüm süresi durur (Ads.onPause / Ads.onResume ile oyun bağlanır).
//  * Reklam gelmezse (engelleyici, ağ, stok yok) oyun her zaman kaldığı yerden devam eder.
//  * Çerez izni (DSGVO, KEL-64): AdSense > "Gizlilik ve mesajlaşma" ile yayınlanan Google'ın kendi
//    TCF 2.2 izin penceresi kullanılır. Pencereyi adsbygoogle.js kendisi açar (AB'de ilk ziyarette,
//    giriş ekranında). Reklam, izin kararı gelmeden istenmez; tercih Ayarlar'dan değiştirilebilir.
//    https://developers.google.com/funding-choices/fc-api-docs
"use strict";

const Ads = (() => {
  const SRC = "https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js";
  const TIMEOUT_MS = 8000;          // reklam bu sürede cevap vermezse oyuna dön
  let cfg = { enabled: false };
  let loading = null;               // yükleme sözü (bir kez)
  let ready = false;                // adConfig onReady geldi mi
  let failed = false;               // betik yüklenemedi (engelleyici vb.)
  let showing = false;              // şu an reklam açık mı

  const hooks = { pause: () => {}, resume: () => {} };

  // ---- İzin durumu (KEL-64) ----
  // "unknown": henüz bilinmiyor · "not-required": AB dışı (TCF uygulanmaz) · "decided": kullanıcı seçti
  // "no-cmp": izin penceresi yok (AdSense'te mesaj yayınlanmamış ya da engellendi)
  let consent = "unknown";
  let consentWaiters = [];
  const CONSENT_WAIT_MS = 10000;
  function setConsent(state) {
    consent = state;
    if (state !== "unknown") { consentWaiters.forEach((f) => f()); consentWaiters = []; }
  }
  function watchConsent() {
    window.googlefc = window.googlefc || {};
    window.googlefc.callbackQueue = window.googlefc.callbackQueue || [];
    window.googlefc.callbackQueue.push({
      CONSENT_DATA_READY: () => {
        if (typeof window.__tcfapi !== "function") return setConsent("no-cmp");
        window.__tcfapi("addEventListener", 2, (tc, ok) => {
          if (!ok || !tc) return;
          if (tc.gdprApplies === false) return setConsent("not-required");
          if (tc.eventStatus === "tcloaded" || tc.eventStatus === "useractioncomplete") setConsent("decided");
        });
      },
    });
  }
  /** İzin kararını bekler; en fazla 10 sn (pencere hiç gelmezse oyun takılmasın). */
  function consentReady() {
    if (consent !== "unknown") return Promise.resolve();
    return new Promise((resolve) => {
      consentWaiters.push(resolve);
      setTimeout(() => { if (consent === "unknown") setConsent("no-cmp"); resolve(); }, CONSENT_WAIT_MS);
    });
  }

  function load() {
    if (loading) return loading;
    loading = new Promise((resolve) => {
      window.adsbygoogle = window.adsbygoogle || [];
      window.adBreak = window.adConfig = function (o) { window.adsbygoogle.push(o); };
      watchConsent();
      const s = document.createElement("script");
      s.async = true;
      s.src = SRC + "?client=" + encodeURIComponent(cfg.client);
      s.crossOrigin = "anonymous";
      s.setAttribute("data-ad-client", cfg.client);
      if (cfg.testMode) s.setAttribute("data-adbreak-test", "on");
      s.setAttribute("data-ad-frequency-hint", Math.max(30, (cfg.minMinutesBetween || 0) * 60) + "s");
      s.onload = () => resolve(true);
      s.onerror = () => { failed = true; resolve(false); };
      document.head.appendChild(s);
      window.adConfig({
        preloadAdBreaks: "on",
        sound: "on",
        onReady: () => { ready = true; },
      });
    });
    return loading;
  }

  /** Sunucudan gelen ayarlarla başlatır (/api/config içindeki "ads"). */
  function init(c) {
    cfg = Object.assign({ enabled: false }, c || {});
    if (cfg.enabled && cfg.client) load();
  }

  function beforeAd() {
    showing = true;
    try { hooks.pause(); } catch { /* yoksay */ }
  }
  function afterAd() {
    if (!showing) return;
    showing = false;
    try { hooks.resume(); } catch { /* yoksay */ }
  }

  /**
   * Tek bir reklam molası. Sonuç: { shown, status } — status Google'ın breakStatus değeri
   * ("viewed", "dismissed", "notReady", "frequencyCapped", "noAdPreloaded", "error" …) ya da
   * "disabled" / "blocked" / "timeout". Söz asla reddedilmez: oyun her durumda devam eder.
   */
  function adBreakAsync(type, name) {
    return new Promise(async (resolve) => {
      if (!cfg.enabled || !cfg.client) return resolve({ shown: false, status: "disabled" });
      const ok = await load();
      if (!ok || failed) return resolve({ shown: false, status: "blocked" });
      await consentReady();   // izin penceresi açıkken reklam istenmez
      let done = false, viewed = false;
      const finish = (status) => {
        if (done) return;
        done = true;
        clearTimeout(timer);
        afterAd();
        resolve({ shown: viewed || status === "viewed", status });
      };
      // Reklam hiç açılmazsa takılmayalım; açıldıysa kullanıcı kapatana kadar bekleriz
      const timer = setTimeout(() => { if (!showing) finish("timeout"); }, TIMEOUT_MS);
      const o = {
        type, name,
        beforeAd,
        afterAd,
        adBreakDone: (info) => finish(info?.breakStatus || "done"),
      };
      if (type === "reward") {
        o.beforeReward = (showAdFn) => showAdFn();     // oyuncu zaten "izle" düğmesine bastı
        o.adDismissed = () => { };
        o.adViewed = () => { viewed = true; };
      }
      try { window.adBreak(o); } catch { finish("error"); }
    });
  }

  return {
    init,
    get config() { return cfg; },
    get enabled() { return !!(cfg.enabled && cfg.client); },
    get ready() { return ready; },
    get blocked() { return failed; },
    get showing() { return showing; },
    get consent() { return consent; },
    /** Çerez tercihleri değiştirilebilir mi? (Google izin penceresi yüklendiyse) */
    get canChangeConsent() { return !!(window.googlefc && typeof window.googlefc.showRevocationMessage === "function"); },
    /** Google izin penceresini yeniden açar (Ayarlar → Çerez tercihleri). */
    showPrivacyOptions() {
      if (!this.canChangeConsent) return false;
      window.googlefc.callbackQueue.push(window.googlefc.showRevocationMessage);
      return true;
    },
    /** Reklam sırasında oyunu durdurup devam ettirecek fonksiyonlar. */
    onPause(fn) { hooks.pause = fn; },
    onResume(fn) { hooks.resume = fn; },
    /** Bölümler arası ara reklam (KEL-67 yerleştirir). */
    interstitial(name = "level-next") { return adBreakAsync("next", name); },
    /** Ödüllü reklam: { shown:true } yalnızca sonuna kadar izlenince (KEL-68 sunucuda doğrular). */
    rewarded(name = "reward-coins") { return adBreakAsync("reward", name); },
  };
})();
