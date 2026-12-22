// KelimeOyunu – ses efektleri (Web Audio) ve Almanca sesli okuma (Web Speech)
// Dosya indirmeden, osilatörle üretilen kısa sesler kullanılır.
// iOS notu: Safari, AudioContext'i ve speechSynthesis'i ilk kullanıcı dokunuşu içinde
// "açılmadan" çalıştırmaz. Bu yüzden ilk pointerdown / keydown'da unlock() çağrılır.
"use strict";

const Sfx = (() => {
  const isIOS = /iPad|iPhone|iPod/.test(navigator.userAgent) ||
    (navigator.platform === "MacIntel" && navigator.maxTouchPoints > 1);

  let ctx = null;
  let master = null;
  let enabled = localStorage.getItem("ko-sfx") !== "off";
  let active = 0;                 // aynı anda çalan ses sayısı
  const MAX_VOICES = 4;
  let lastTap = 0;
  let held = false;               // reklam sırasında sessiz (KEL-66)

  function ensureCtx() {
    if (ctx) return ctx;
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) return null;
    ctx = new AC();
    master = ctx.createGain();
    master.gain.value = 0.22;     // düşük başla, sesli okumayı bastırmasın
    master.connect(ctx.destination);
    return ctx;
  }

  // Tek bir nota: osilatör -> zarf (yumuşak açılış / kapanış) -> master
  function note(freq, { start = 0, dur = 0.07, type = "sine", vol = 1, slideTo = null } = {}) {
    if (!enabled || held || !ensureCtx() || ctx.state === "closed") return;
    if (active >= MAX_VOICES) return;
    const t0 = ctx.currentTime + start;
    const osc = ctx.createOscillator();
    const g = ctx.createGain();
    osc.type = type;
    osc.frequency.setValueAtTime(freq, t0);
    if (slideTo) osc.frequency.exponentialRampToValueAtTime(slideTo, t0 + dur);
    g.gain.setValueAtTime(0.0001, t0);
    g.gain.exponentialRampToValueAtTime(vol, t0 + 0.006);
    g.gain.exponentialRampToValueAtTime(0.0001, t0 + dur);
    osc.connect(g).connect(master);
    active++;
    osc.onended = () => { active--; osc.disconnect(); g.disconnect(); };
    osc.start(t0);
    osc.stop(t0 + dur + 0.02);
  }

  // Majör gam: sürüklerken her yeni harf bir basamak yükselir (do-re-mi...)
  const SCALE = [0, 2, 4, 5, 7, 9, 11, 12, 14, 16, 17, 19, 21, 23, 24];
  const BASE = 523.25; // C5
  const pitch = (step) => BASE * Math.pow(2, SCALE[Math.min(step, SCALE.length - 1)] / 12);

  const api = {
    get enabled() { return enabled; },
    isIOS,
    /** Reklam sırasında geçici sessizlik; kullanıcı ayarını değiştirmez. */
    hold(on) { held = !!on; },
    setEnabled(on) {
      enabled = on;
      localStorage.setItem("ko-sfx", on ? "on" : "off");
      if (on) api.unlock();
    },

    /** İlk kullanıcı dokunuşunda çağrılır: AudioContext'i ve konuşmayı açar. */
    unlock() {
      if (ensureCtx() && ctx.state !== "running") ctx.resume?.();
      // iOS: sessiz kısa bir tampon çalmak context'i kesin olarak açar
      if (ctx) {
        try {
          const b = ctx.createBuffer(1, 1, 22050);
          const s = ctx.createBufferSource();
          s.buffer = b; s.connect(ctx.destination); s.start(0);
        } catch { /* yoksay */ }
      }
      Speech.unlock();
    },

    tap(step = 0) {
      const now = performance.now();
      if (now - lastTap < 28) return;        // hızlı sürüklemede cızırtı olmasın
      lastTap = now;
      note(pitch(step), { dur: 0.06, type: "triangle", vol: 0.9 });
    },
    undo() { note(330, { dur: 0.08, type: "sine", vol: 0.7, slideTo: 220 }); },
    correct() {
      [523.25, 659.25, 783.99, 1046.5].forEach((f, i) =>
        note(f, { start: i * 0.055, dur: 0.22, type: "triangle", vol: 0.6 }));
    },
    wrong() { note(180, { dur: 0.16, type: "sine", vol: 0.9, slideTo: 95 }); },
    levelUp() {
      [523.25, 659.25, 783.99, 659.25, 1046.5].forEach((f, i) =>
        note(f, { start: i * 0.11, dur: i === 4 ? 0.4 : 0.14, type: "triangle", vol: 0.6 }));
    },
    coin() {
      note(987.77, { dur: 0.07, type: "square", vol: 0.25 });
      note(1318.5, { start: 0.07, dur: 0.18, type: "square", vol: 0.25 });
    },
  };
  return api;
})();

// ---------------- Almanca sesli okuma ----------------
const Speech = (() => {
  const supported = "speechSynthesis" in window;
  let voice = null;
  let unlocked = false;
  let warned = false;
  let held = false;               // reklam sırasında okuma yapılmaz (KEL-66)

  function pickVoice() {
    if (!supported) return;
    const voices = speechSynthesis.getVoices().filter((v) => /^de(-|_|$)/i.test(v.lang));
    // Tercih: de-DE, cihaza yüklü (localService), bilinen kaliteli sesler
    voice =
      voices.find((v) => /de-DE/i.test(v.lang) && /Anna|Helena|Google Deutsch|Katja|Petra/i.test(v.name)) ||
      voices.find((v) => /de-DE/i.test(v.lang) && v.localService) ||
      voices.find((v) => /de-DE/i.test(v.lang)) ||
      voices[0] || null;
  }
  if (supported) {
    pickVoice();
    speechSynthesis.addEventListener?.("voiceschanged", pickVoice);
  }

  // Okuma hızı (Ayarlar): 0.9 normal, 0.7 yavaş
  let rate = parseFloat(localStorage.getItem("ko-rate")) || 0.9;

  function hintOnce(msg) {
    if (warned) return;
    warned = true;
    if (typeof toast === "function") toast(msg, 4000);
  }

  function say(text) {
    if (!supported) return;
    if (!voice) pickVoice();
    const u = new SpeechSynthesisUtterance(text);
    u.lang = "de-DE";
    if (voice) u.voice = voice;
    u.rate = rate;
    let started = false;
    u.onstart = () => { started = true; };
    // iOS: hiç başlamazsa büyük ihtimalle sessiz mod / kilit
    setTimeout(() => {
      if (!started && !speechSynthesis.speaking && Sfx.isIOS)
        hintOnce("Ses gelmiyorsa telefonun sessiz modunu kapat 🔔");
    }, 1800);
    if (speechSynthesis.paused) speechSynthesis.resume();
    speechSynthesis.speak(u);
  }

  return {
    get available() { return supported; },
    get rate() { return rate; },
    setRate(r) { rate = r; localStorage.setItem("ko-rate", String(r)); },
    /** Dokunuş içinde neredeyse sessiz bir cümle konuşturarak iOS kilidini açar. */
    unlock() {
      if (!supported || unlocked) return;
      unlocked = true;
      const u = new SpeechSynthesisUtterance(" ");
      u.volume = 0;
      u.lang = "de-DE";
      speechSynthesis.speak(u);
    },
    hold(on) {
      held = !!on;
      if (held && supported) speechSynthesis.cancel();
    },
    speak(text) {
      if (!supported || held) return;
      if (speechSynthesis.speaking || speechSynthesis.pending) {
        // cancel() hemen ardından gelen speak() iOS'ta bazen yutuluyor: kısa bekle
        speechSynthesis.cancel();
        setTimeout(() => say(text), 80);
      } else {
        say(text);
      }
    },
  };
})();

// İlk dokunuşta ses motorlarını aç (capture: her ekranda ilk etkileşim yakalanır)
["pointerdown", "touchend", "keydown"].forEach((ev) =>
  document.addEventListener(ev, () => Sfx.unlock(), { capture: true, passive: true }));
