/* unity-audio.js - Web Audio API playback engine streaming Zombera's real Unity SFX,
   Enviro weather/day-night ambience, thunder, combat, footsteps, vehicles, and UI clips
   read-only from /api/game-sim/audio/manifest and /api/game-sim/audio/file/{relPath}. */

const AUDIO_PREFIX = '/api/game-sim/audio/file/';

function clipUrl(relPath) {
  if (!relPath) return '';
  return AUDIO_PREFIX + relPath.split('/').map(encodeURIComponent).join('/');
}

export function createUnityAudioEngine() {
  let ctx = null;
  let masterGain = null;
  let sfxGain = null;
  let ambGain = null;
  let muted = false;
  let unlocked = false;
  let ready = false;
  let manifest = null;

  const bufferCache = new Map();
  const inFlight = new Map();
  const ambChannels = new Map(); // bankKey -> { src, gain, target }
  let stepAccum = 0;

  function ensureContext() {
    if (ctx) return ctx;
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) return null;
    ctx = new AC();
    masterGain = ctx.createGain();
    masterGain.gain.value = muted ? 0 : 0.72;
    masterGain.connect(ctx.destination);
    sfxGain = ctx.createGain();
    sfxGain.gain.value = 0.85;
    sfxGain.connect(masterGain);
    ambGain = ctx.createGain();
    ambGain.gain.value = 0.42;
    ambGain.connect(masterGain);
    return ctx;
  }

  function unlock() {
    const c = ensureContext();
    if (!c) return;
    if (c.state === 'suspended') c.resume().catch(() => {});
    unlocked = true;
  }

  window.addEventListener('pointerdown', unlock, { passive: true });
  window.addEventListener('keydown', unlock, { passive: true });

  async function init() {
    try {
      const r = await fetch('/api/game-sim/audio/manifest', { cache: 'no-store' });
      const j = await r.json();
      if (j && j.ok && j.manifest) {
        manifest = j.manifest;
        ready = true;
      }
    } catch { }
  }

  function pickClip(bankKey) {
    const list = manifest && manifest.banks ? manifest.banks[bankKey] : null;
    if (!list || !list.length) return null;
    return list[Math.floor(Math.random() * list.length)];
  }

  function loadBuffer(relPath) {
    if (!relPath || !unlocked) return Promise.resolve(null);
    const c = ensureContext();
    if (!c) return Promise.resolve(null);
    if (bufferCache.has(relPath)) return Promise.resolve(bufferCache.get(relPath));
    if (inFlight.has(relPath)) return inFlight.get(relPath);
    const p = fetch(clipUrl(relPath))
      .then(r => (r.ok ? r.arrayBuffer() : null))
      .then(buf => (buf ? c.decodeAudioData(buf) : null))
      .then(decoded => {
        if (decoded) bufferCache.set(relPath, decoded);
        inFlight.delete(relPath);
        return decoded;
      })
      .catch(() => { inFlight.delete(relPath); return null; });
    inFlight.set(relPath, p);
    return p;
  }

  function playBank(bankKey, opts) {
    if (muted || !unlocked || !ready) return;
    const rel = pickClip(bankKey);
    if (!rel) return;
    const vol = (opts && typeof opts.volume === 'number') ? opts.volume : 0.75;
    const jitter = (opts && typeof opts.pitchJitter === 'number') ? opts.pitchJitter : 0.06;
    const delayMs = (opts && opts.delayMs) || 0;
    const play = () => {
      loadBuffer(rel).then(buf => {
        if (!buf || !ctx || muted) return;
        const src = ctx.createBufferSource();
        src.buffer = buf;
        src.playbackRate.value = 1 + (Math.random() * 2 - 1) * jitter;
        const g = ctx.createGain();
        g.gain.value = Math.max(0.01, Math.min(1.5, vol));
        src.connect(g);
        g.connect(sfxGain);
        src.start();
      });
    };
    if (delayMs > 0) setTimeout(play, delayMs);
    else play();
  }

  function setAmbienceLevel(bankKey, targetGain) {
    if (!unlocked || !ready || !ctx) return;
    let ch = ambChannels.get(bankKey);
    if (!ch && targetGain > 0.02) {
      const rel = pickClip(bankKey);
      if (!rel) return;
      ch = { src: null, gain: ctx.createGain(), target: targetGain, loading: true };
      ch.gain.gain.value = 0.0001;
      ch.gain.connect(ambGain);
      ambChannels.set(bankKey, ch);
      loadBuffer(rel).then(buf => {
        if (!buf || !ctx) return;
        const src = ctx.createBufferSource();
        src.buffer = buf;
        src.loop = true;
        src.connect(ch.gain);
        src.start();
        ch.src = src;
        ch.loading = false;
      });
    } else if (ch) {
      ch.target = targetGain;
    }
  }

  function syncEnvironment(envState, dt) {
    if (!unlocked || !ready || !envState) return;
    if (envState.lightningTriggered) {
      playBank(Math.random() < 0.5 ? 'thunder.strike' : 'thunder.distant', { volume: 0.85, pitchJitter: 0.08 });
    }
    const day01 = typeof envState.day01 === 'number' ? envState.day01 : 0.8;
    const rain = envState.rain01 || 0;
    setAmbienceLevel('amb.day', Math.max(0, day01 * 0.35 * (1 - rain * 0.7)));
    setAmbienceLevel('amb.night', Math.max(0, (1 - day01) * 0.35 * (1 - rain * 0.6)));
    setAmbienceLevel('amb.rain_light', rain > 0.08 && rain < 0.65 ? rain * 0.65 : 0);
    setAmbienceLevel('amb.rain_heavy', rain >= 0.65 ? rain * 0.75 : 0);
    setAmbienceLevel('amb.storm_wind', rain >= 0.85 ? 0.55 : 0);

    const rate = Math.min(1, (dt || 0.016) * 2.2);
    for (const ch of ambChannels.values()) {
      const cur = ch.gain.gain.value;
      ch.gain.gain.value = cur + (ch.target - cur) * rate;
    }
  }

  function playFirearm(weaponId, weaponName) {
    const s = (String(weaponId || '') + ' ' + String(weaponName || '')).toLowerCase();
    if (s.includes('suppress')) { playBank('gun.suppressed', { volume: 0.8 }); playBank('casing.pistol', { volume: 0.35, delayMs: 220 }); return; }
    if (s.includes('shotgun') || s.includes('remington') || s.includes('mossberg')) {
      playBank('gun.shotgun', { volume: 0.9 }); playBank('casing.shotgun', { volume: 0.45, delayMs: 280 }); return;
    }
    if (s.includes('pistol') || s.includes('glock') || s.includes('9mm') || s.includes('1911')) {
      playBank('gun.pistol', { volume: 0.85 }); playBank('casing.pistol', { volume: 0.38, delayMs: 230 }); return;
    }
    playBank('gun.rifle', { volume: 0.88 });
    playBank('casing.rifle', { volume: 0.4, delayMs: 240 });
  }

  function tickFootsteps(speed, dt, surface) {
    if (!unlocked || muted || speed < 0.45) { stepAccum = 0; return; }
    const cadence = speed > 4.2 ? 0.28 : (speed > 2.2 ? 0.38 : 0.52);
    stepAccum += dt;
    if (stepAccum >= cadence) {
      stepAccum = 0;
      const bank = surface === 'wood' ? 'footstep.wood' : (surface === 'concrete' ? 'footstep.concrete' : 'footstep.dirt');
      playBank(bank, { volume: speed > 4.2 ? 0.36 : 0.24, pitchJitter: 0.1 });
    }
  }

  function setMuted(m) {
    muted = Boolean(m);
    if (masterGain) masterGain.gain.value = muted ? 0 : 0.72;
  }

  init();

  return {
    playBank,
    playFirearm,
    syncEnvironment,
    tickFootsteps,
    setMuted,
    isMuted: () => muted,
    isReady: () => ready,
    getStats: () => ({ ready, muted, unlocked, banks: manifest ? manifest.bankCount : 0, clips: manifest ? manifest.totalClips : 0 })
  };
}

