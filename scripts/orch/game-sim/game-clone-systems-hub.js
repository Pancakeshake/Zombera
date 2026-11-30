/* game-clone-systems-hub.js - Modular orchestrator for Wave 7-9 Unity clone-parity
   subsystems (Main Menu & Intro, Character Creator, 3D Base Power Grid, Combat Gore &
   Archetype VFX) keeping game-clone-director.js strictly below 500 lines. */

import { createUnityMainMenuAndIntro } from './unity-main-menu-intro.js';
import { createUnityCharacterCreator } from './unity-character-creator.js';
import { createUnityPowerGrid3D } from './unity-power-grid-3d.js';
import { createUnityCombatGoreFx } from './unity-combat-gore-fx.js';
import { createUnityVehicleHudFx } from './unity-vehicle-hud-fx.js';
import { createUnityCraftingQueue } from './unity-crafting-queue.js';
import { createUnityWorldEvents } from './unity-world-events.js';
import { createUnityRadialVignettes } from './unity-radial-vignettes.js';
import { createUnityBuildUpgrades } from './unity-build-upgrades.js';
import { createUnityStealthFlashlights } from './unity-stealth-flashlights.js';
import { createUnityWildlifeAmbient } from './unity-wildlife-ambient.js';
import { createUnityParityAuditHud } from './unity-parity-audit-hud.js';
import { createUnityThrowables3D } from './unity-throwables-3d.js';
import { createUnityRoadTraffic3D } from './unity-road-traffic-3d.js';
import { createUnityEconomySocial } from './unity-economy-social.js';
import { createUnityRealisticLots } from './unity-realistic-lots.js';
import { createUnityStreetFurnishings } from './unity-street-furnishings.js';

export function createCloneSystemsHub(THREE, vp, st, extra, audio, terrainYAt) {
  const { unityHud, playtest, stepNow, toggleUnityCam } = extra;
  const ctx = { ...extra, terrainYAt };

  const charCreator = createUnityCharacterCreator(vp, ctx, audio);
  const powerGrid = createUnityPowerGrid3D(THREE, vp, ctx, audio);
  const combatGore = createUnityCombatGoreFx(THREE, vp, terrainYAt);
  const vehicleHud = createUnityVehicleHudFx(THREE, vp, { ...ctx, combatGore }, audio);
  const craftingQueue = createUnityCraftingQueue(ctx, audio);
  const worldEvents = createUnityWorldEvents(THREE, vp, ctx, audio);
  const radialVignettes = createUnityRadialVignettes(vp, { ...ctx, worldEvents }, audio);
  const buildUpgrades = createUnityBuildUpgrades(THREE, vp, ctx, audio);
  const stealthFlashlights = createUnityStealthFlashlights(THREE, vp, ctx, audio);
  const wildlife = createUnityWildlifeAmbient(THREE, vp, ctx);
  const throwables = createUnityThrowables3D(THREE, vp, { ...ctx, combatGore, stealthFlashlights, wildlife }, audio);
  const roadTraffic = createUnityRoadTraffic3D(THREE, vp, ctx);
  const economySocial = createUnityEconomySocial(vp, { ...ctx, radialVignettes }, audio);
  const realisticLots = createUnityRealisticLots(THREE, vp, ctx);
  const streetFurnishings = createUnityStreetFurnishings(THREE, vp, ctx);
  const parityAudit = createUnityParityAuditHud(vp, { ...ctx, buildUpgrades, stealthFlashlights, wildlife, throwables, roadTraffic, economySocial, realisticLots, streetFurnishings }, audio);

  function enterLiveGameplay(cfg) {
    if (typeof toggleUnityCam === 'function') toggleUnityCam(true);
    if (unityHud && !unityHud.isEnabled()) unityHud.setEnabled(true);
    if (cfg && cfg.seed && st) st.selectedSeed = cfg.seed;
    if (stepNow) stepNow(1);
  }

  const mainMenu = createUnityMainMenuAndIntro({
    seedId: (vp.world && vp.world.manifest && vp.world.manifest.seedId) || (st && st.seedId) || 'seed-1',
    audio,
    onContinue: () => enterLiveGameplay(),
    onStartNewGame: cfg => enterLiveGameplay(cfg),
    onOpenCharCreator: cfg => {
      if (unityHud && !unityHud.isEnabled()) unityHud.setEnabled(true);
      charCreator.open(0, cfg ? {
        onConfirm: () => {
          charCreator.close();
          mainMenu.playNewGameIntro(() => mainMenu.showLoadingLedger(null, () => enterLiveGameplay(cfg)));
        }
      } : null);
    },
    onOpenLoadGame: () => {
      if (unityHud) {
        unityHud.setEnabled(true);
        unityHud.openPauseMenu('main');
      }
    },
    onOpenSettings: () => {
      if (unityHud) {
        unityHud.setEnabled(true);
        unityHud.openPauseMenu('settings');
      }
    },
    onExitWorkbench: () => {
      if (unityHud) unityHud.setEnabled(false);
    }
  });

  function onCombatEvent(evt) {
    if (!evt) return;
    if (evt.kind === 'melee') {
      combatGore.spawnMeleeSlash(evt.x, evt.y, evt.z, evt.yaw, Boolean(evt.heavy));
      if (evt.hit && evt.target) {
        combatGore.spawnBloodHit(evt.target.x, evt.target.y, evt.target.z, evt.yaw, Boolean(evt.heavy));
        if (evt.killed) combatGore.spawnDeathRagdoll(evt.target.x, evt.target.y, evt.target.z, evt.yaw);
      }
    } else if (evt.kind === 'fire') {
      combatGore.spawnShellCasing(evt.x, evt.y, evt.z, evt.yaw);
      combatGore.spawnSoundWave(evt.x, evt.y, evt.z, evt.noiseRadius || 24, 0xfbbf24);
      stealthFlashlights.registerNoise(94);
      wildlife.spookNear(evt.x, evt.z, 26);
      if (evt.hit && evt.target) {
        combatGore.spawnBloodHit(evt.target.x, evt.target.y, evt.target.z, evt.yaw, Boolean(evt.heavy));
        if (evt.killed) combatGore.spawnDeathRagdoll(evt.target.x, evt.target.y, evt.target.z, evt.yaw);
      }
    }
  }

  function tick(dt, envState) {
    powerGrid.tick(dt, envState);
    combatGore.tick(dt);
    vehicleHud.tick(dt, envState);
    craftingQueue.tick(dt);
    worldEvents.tick(dt, envState);
    const ps = playtest && playtest.getState ? playtest.getState() : null;
    radialVignettes.tick(dt, envState, ps);
    buildUpgrades.tick(dt);
    stealthFlashlights.tick(dt, envState);
    wildlife.tick(dt, envState);
    throwables.tick(dt, envState);
    roadTraffic.tick(dt, envState);
    realisticLots.tick(dt);
    streetFurnishings.tick(dt);
  }

  function syncSlow(frame) {
    const ov = frame && frame.playtestOverlay ? frame.playtestOverlay : null;
    if (ov) powerGrid.syncGrid(ov.powerNodes, ov.structures, terrainYAt);
    combatGore.syncZombieArchetypes(vp);
  }

  function getInteractables() {
    return worldEvents.getInteractables ? worldEvents.getInteractables() : [];
  }

  // Optional Main-Menu-First Boot Mode (?menu=1 or saved preference unless ?play=1)
  try {
    const qs = typeof location !== 'undefined' ? new URLSearchParams(location.search) : null;
    const forcePlay = qs && qs.get('play') === '1';
    const wantMenu = !forcePlay && ((qs && qs.get('menu') === '1') || (typeof localStorage !== 'undefined' && localStorage.getItem('zombera_boot_menu') === '1'));
    if (wantMenu) {
      setTimeout(() => {
        if (typeof toggleUnityCam === 'function') toggleUnityCam(true);
        if (unityHud && !unityHud.isEnabled()) unityHud.setEnabled(true);
        mainMenu.openMainMenu();
      }, 120);
    }
  } catch { }

  const exposed = {
    mainMenu, charCreator, powerGrid, combatGore,
    vehicleHud, craftingQueue, worldEvents, radialVignettes,
    buildUpgrades, buildTiers: buildUpgrades,
    stealthFlashlights, stealthVision: stealthFlashlights,
    wildlife, throwables, roadTraffic, economySocial, realisticLots, streetFurnishings, parityAudit
  };

  return {
    ...exposed, exposed,
    onCombatEvent, tick, syncSlow, getInteractables,
    isModalOpen: () => mainMenu.isOpen() || charCreator.isOpen() || economySocial.isOpen() || parityAudit.isOpen(),
    getStats: () => ({
      mainMenu: mainMenu.getStats(),
      charCreator: charCreator.getStats(),
      powerGrid: powerGrid.getStats(),
      combatGore: combatGore.getStats(),
      vehicleHud: vehicleHud.getStats(),
      craftingQueue: craftingQueue.getStats(),
      worldEvents: worldEvents.getStats(),
      radialVignettes: radialVignettes.getStats(),
      buildUpgrades: buildUpgrades.getStats(),
      buildTiers: buildUpgrades.getStats(),
      stealthFlashlights: stealthFlashlights.getStats(),
      stealthVision: stealthFlashlights.getStats(),
      wildlife: wildlife.getStats(),
      throwables: throwables.getStats(),
      roadTraffic: roadTraffic.getStats(),
      economySocial: economySocial.getStats(),
      realisticLots: realisticLots.getStats(),
      streetFurnishings: streetFurnishings.getStats(),
      parityAudit: parityAudit.getStats()
    }),
    dispose: () => {
      mainMenu.dispose(); charCreator.dispose(); powerGrid.dispose(); combatGore.dispose();
      vehicleHud.dispose(); craftingQueue.dispose(); worldEvents.dispose(); radialVignettes.dispose();
      buildUpgrades.dispose(); stealthFlashlights.dispose(); wildlife.dispose();
      throwables.dispose(); roadTraffic.dispose(); economySocial.dispose(); realisticLots.dispose(); streetFurnishings.dispose(); parityAudit.dispose();
    }
  };
}
