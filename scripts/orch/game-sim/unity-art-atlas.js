/* unity-art-atlas.js - Crimson Containment Toolkit art loader & Montserrat font injector.
   Serves official Toolkit Scenario-Style portraits, Main Menu / Pause / Settings backdrops,
   plus real Inventory itemIcons and Build Catalog buildingIcons from /api/game-sim/unity-art/.
   Zero legacy uGUI sprite-sheet slicing — loads instantaneously with zero broken images. */

import { CRIMSON_ART, crimsonPortraitUrl, toolkitArtUrl } from './unity-crimson-icons.js';

let cachedPromise = null;

function injectUnityFonts() {
  if (typeof document === 'undefined' || !document.head) return;
  if (document.getElementById('zombera-unity-fonts')) return;
  const rules = CRIMSON_ART.fonts.map(
    ([weight, url]) =>
      `@font-face{font-family:'ZomberaMontserrat';font-style:normal;font-weight:${weight};font-display:swap;src:url('${url}') format('truetype');}`
  );
  const style = document.createElement('style');
  style.id = 'zombera-unity-fonts';
  style.textContent = rules.join('\n');
  document.head.appendChild(style);
}

function makeAtlasObject(manifest) {
  const itemIcons = (manifest && manifest.itemIcons) || {};
  const buildingIcons = (manifest && manifest.buildingIcons) || [];
  const direct = (manifest && manifest.direct) || {};

  function itemIcon(itemId) {
    if (!itemId) return '';
    const rel = itemIcons[itemId] || itemIcons[String(itemId).toLowerCase()];
    return rel ? toolkitArtUrl(rel) : '';
  }

  function buildingIcon(index) {
    if (!buildingIcons.length) return '';
    const idx = Math.abs(index | 0) % buildingIcons.length;
    return toolkitArtUrl(buildingIcons[idx]);
  }

  function directUrl(key) {
    if (key === 'pauseMenu') return CRIMSON_ART.pauseSafehouse;
    if (key === 'settingsBg') return CRIMSON_ART.settingsBackdrop;
    if (key === 'mainPeace') return CRIMSON_ART.mainPeace;
    if (key === 'mainNightmare') return CRIMSON_ART.mainNightmare;
    return direct[key] ? toolkitArtUrl(direct[key]) : '';
  }

  function dayNightSpriteName(hour) {
    const h = ((Number(hour) || 0) % 24 + 24) % 24;
    if (h >= 5 && h < 7.5) return 'Dawn';
    if (h >= 7.5 && h < 17) return 'Day';
    if (h >= 17 && h < 20) return 'Dusk';
    return 'Night';
  }

  function applyRootCssVars(el) {
    if (!el) return;
    el.style.setProperty('--zc-pause-bg', `url("${CRIMSON_ART.pauseSafehouse}")`);
    el.style.setProperty('--zc-settings-bg', `url("${CRIMSON_ART.settingsBackdrop}")`);
    el.style.setProperty('--zc-main-peace', `url("${CRIMSON_ART.mainPeace}")`);
    el.style.setProperty('--zc-main-nightmare', `url("${CRIMSON_ART.mainNightmare}")`);
    el.style.setProperty('--uh-pause-bg', `url("${CRIMSON_ART.pauseSafehouse}")`);
    el.style.setProperty('--uh-settings-bg', `url("${CRIMSON_ART.settingsBackdrop}")`);
  }

  return {
    manifest: manifest || { sheets: {}, direct: {}, itemIcons: {}, buildingIcons: [], layout: {} },
    layout: (manifest && manifest.layout) || {},
    toolkitArt: CRIMSON_ART,
    sprite: () => '',
    spriteRect: () => null,
    spriteAspect: (_s, _n, fallback = 1) => fallback,
    direct: directUrl,
    itemIcon,
    buildingIcon,
    dayNightPlate: () => '',
    dayNightSpriteName,
    portraitUrl: crimsonPortraitUrl,
    applyRootCssVars
  };
}

async function buildAtlas() {
  injectUnityFonts();
  let manifest = { sheets: {}, direct: {}, itemIcons: {}, buildingIcons: [], layout: {} };
  try {
    const r = await fetch('/api/game-sim/unity-art/manifest', { cache: 'no-store' });
    const d = await r.json();
    if (d && d.ok && d.manifest) manifest = d.manifest;
  } catch { /* Toolkit art & fonts remain ready without manifest */ }
  return makeAtlasObject(manifest);
}

export function createImmediateCrimsonAtlas() {
  injectUnityFonts();
  return makeAtlasObject(null);
}

export function loadUnityUiArt() {
  injectUnityFonts();
  if (!cachedPromise) cachedPromise = buildAtlas();
  return cachedPromise;
}
