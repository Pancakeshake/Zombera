/* enviro-microsplat-bridge.js - Connects Unity MicroSplat terrain/road/lot shaders and
   Enviro 3 sky/fog/weather/time-of-day cleanly to viewport3d, Workbench UI, and Unity HUD. */

import * as THREE from 'three';
import { createMicroSplatTerrainSystem } from './microsplat-terrain.js';
import { createEnviroWeatherSystem } from './enviro-weather.js';
import { createUnityAudioEngine } from './unity-audio.js';
import { createGameCloneDirector } from './game-clone-director.js';

const WEATHER_BUTTONS = ['Clear', 'Cloudy', 'Rain', 'Storm', 'Foggy', 'Snow'];

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}

export function createEnviroMicroSplatBridge(vp, st, onHourOverride, extra) {
  const microSplat = createMicroSplatTerrainSystem(THREE);
  const enviro = createEnviroWeatherSystem(THREE, vp.scene, vp.sun, vp.hemi);
  const audio = createUnityAudioEngine();
  const cloneDirector = createGameCloneDirector(THREE, vp, st, extra || {}, microSplat, audio);

  let ready = false;
  let manifest = null;
  let lastTerrainMesh = null;
  let lastRoadMesh = null;
  let lastLotsMesh = null;
  let statusBadge = null;
  let hourLabel = null;
  let weatherBtns = new Map();

  async function init() {
    try {
      const r = await fetch('/api/game-sim/enviro-microsplat/manifest', { cache: 'no-store' });
      const d = await r.json();
      if (d && d.ok && d.manifest) {
        manifest = d.manifest;
        microSplat.initFromManifest(manifest);
        enviro.initFromManifest(manifest);
        ready = true;
        syncWorldMeshes();
        refreshUi();
      }
    } catch { /* fallback defaults already initialized */ }
  }

  function syncWorldMeshes() {
    const w = vp.world;
    if (!w) return;
    if (w.terrainApi && w.terrainApi.mesh && w.terrainApi.mesh !== lastTerrainMesh) {
      lastTerrainMesh = w.terrainApi.mesh;
      const macroUrl = `/api/world/viewer/${encodeURIComponent(w.seedId || 'seed-1')}/terrain.png`;
      microSplat.attachTerrain(w.terrainApi.mesh, w.terrain, macroUrl);
    }
    if (w.realRoadMesh && w.realRoadMesh !== lastRoadMesh) {
      lastRoadMesh = w.realRoadMesh;
      microSplat.attachRoadMesh(w.realRoadMesh);
    }
    if (w.lotsMesh && w.lotsMesh !== lastLotsMesh) {
      lastLotsMesh = w.lotsMesh;
      microSplat.attachLotsMesh(w.lotsMesh);
    }
  }

  function mountWorkbenchBox() {
    const leftRail = document.querySelector('.gs-left');
    if (!leftRail || document.getElementById('gs-enviro-box')) return;

    const box = el('section', 'gs-box');
    box.id = 'gs-enviro-box';
    const head = el('div', 'gs-head');
    statusBadge = el('span', 'gs-sub', 'Cloudy · 250m');
    head.append(el('span', null, 'Enviro 3 & MicroSplat'), statusBadge);
    box.appendChild(head);

    const grid = el('div', 'gs-btn-grid');
    for (const wid of WEATHER_BUTTONS) {
      const b = el('button', 'gs-btn', wid);
      b.type = 'button';
      b.dataset.weather = wid;
      b.addEventListener('click', () => {
        enviro.setWeather(wid, false);
        refreshUi();
      });
      weatherBtns.set(wid.toLowerCase(), b);
      grid.appendChild(b);
    }
    box.appendChild(grid);

    const todRow = el('div', 'gs-head');
    todRow.style.marginTop = '6px';
    hourLabel = el('span', 'gs-sub', 'Clock Sync');
    const resetTod = el('button', 'gs-btn', 'Sync');
    resetTod.type = 'button';
    resetTod.style.padding = '1px 6px';
    resetTod.addEventListener('click', () => {
      enviro.setTimeOfDayOverride(null);
      if (todSlider) todSlider.value = String(Math.round(enviro.getState().hour * 10) / 10);
      if (onHourOverride) onHourOverride(null);
      refreshUi();
    });
    todRow.append(el('span', 'gs-sub', 'Time of Day'), hourLabel, resetTod);

    const todSlider = el('input');
    todSlider.type = 'range';
    todSlider.min = '0';
    todSlider.max = '24';
    todSlider.step = '0.25';
    todSlider.value = '10';
    todSlider.style.width = '100%';
    todSlider.style.accentColor = '#f2b938';
    todSlider.addEventListener('input', () => {
      const hr = Number(todSlider.value);
      enviro.setTimeOfDayOverride(hr);
      if (onHourOverride) onHourOverride(hr);
      refreshUi();
    });

    const toggles = el('div', 'gs-layers');
    toggles.style.marginTop = '4px';
    const addChk = (id, lbl, onChange) => {
      const l = el('label');
      const cb = el('input'); cb.type = 'checkbox'; cb.id = id; cb.checked = true;
      cb.addEventListener('change', () => onChange(cb.checked));
      l.append(cb, document.createTextNode(' ' + lbl));
      toggles.appendChild(l);
    };
    addChk('ly-microsplat', 'MicroSplat PBR', v => microSplat.setEnabled(v));
    addChk('ly-enviro', 'Enviro 3 Sky/Fog', v => enviro.setEnabled(v));
    addChk('ly-shadows', 'Sun Shadows', v => { vp.renderer.shadowMap.enabled = v; vp.sun.castShadow = v; });
    addChk('ly-audio', 'Unity Audio', v => audio.setMuted(!v));

    box.append(todRow, todSlider, toggles);
    const scenBox = leftRail.querySelector('.gs-box');
    if (scenBox && scenBox.nextSibling) leftRail.insertBefore(box, scenBox.nextSibling);
    else leftRail.appendChild(box);
  }

  function refreshUi() {
    const s = enviro.getState();
    if (statusBadge) statusBadge.textContent = `${s.weatherId} · ${s.visibilityMeters}m`;
    if (hourLabel) {
      const hh = Math.floor(s.hour);
      const mm = Math.floor((s.hour - hh) * 60);
      hourLabel.textContent = `${String(hh).padStart(2, '0')}:${String(mm).padStart(2, '0')}`;
    }
    for (const [k, btn] of weatherBtns) {
      btn.classList.toggle('primary', k === s.weatherId.toLowerCase());
    }
  }

  function onFrame(frame) {
    if (!frame) return;
    if (typeof frame.timeOfDayHours === 'number') enviro.setSimHour(frame.timeOfDayHours);
    syncWorldMeshes();
    refreshUi();
  }

  function tick(dt) {
    syncWorldMeshes();
    const waterMesh = vp.world && vp.world.terrainApi ? vp.world.terrainApi.waterMesh : null;
    const focus = (vp.playerState && vp.playerState.active) ? vp.getPlayerPos() : vp.controls.target;
    const envState = enviro.tick(dt, vp.camera, waterMesh, focus);
    microSplat.applyAtmosphere(envState);
    cloneDirector.tick(dt, envState);
  }

  mountWorkbenchBox();
  init();

  return {
    enviro,
    microSplat,
    audio,
    cloneDirector,
    onFrame,
    tick,
    syncWorldMeshes,
    setWeather: (id, immediate) => { enviro.setWeather(id, immediate); refreshUi(); },
    setHour: hr => { enviro.setTimeOfDayOverride(hr); if (onHourOverride) onHourOverride(hr); refreshUi(); },
    isReady: () => ready
  };
}
