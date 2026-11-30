/* playtest-ui-world.js - Pure-DOM renderers for Survival (Health/Needs/Crafting),
   Base (Building/Power/Farming/Fire), and World Meta (Economy/Wanted/Prison/Driving/Riding/Factions). */

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}

function btn(cls, txt, onClick) {
  const b = el('button', cls, txt);
  b.type = 'button';
  b.addEventListener('click', onClick);
  return b;
}

export function renderSurvivalSubTab(host, state, catalog, act, runProbe) {
  const h = state.health || {};
  const n = state.needs || {};
  const cr = state.crafting || {};

  const hBox = el('section', 'gs-box');
  const hHd = el('div', 'gs-head');
  hHd.append(el('span', null, 'Health & Limbs (HealthRules)'), el('span', 'gs-tag ' + (h.healthState === 'Healthy' ? 'shared' : 'warn'), h.healthState || 'Healthy'));
  const hKv = el('dl', 'gs-kv');
  const addKv = (dl, k, v) => { const d = el('div'); d.append(el('dt', null, k), el('dd', null, v)); dl.appendChild(d); };
  addKv(hKv, 'HP / Blood Lost', (h.hp || 0) + ' / ' + (h.maxHp || 100) + ' (lost ' + (h.bloodLost || 0) + ')');
  addKv(hKv, 'Bleed / Move Mult', (h.bleedRate || 0) + '/s · Move ' + (h.moveMultiplier || 1) + 'x');
  addKv(hKv, 'Crippled / KO', ((h.crippledLimbs && h.crippledLimbs.length) ? h.crippledLimbs.join(', ') : 'None') + (h.isKnockedOut ? ' · KO!' : ''));
  const hBtns = el('div', 'gs-btn-grid');
  hBtns.append(
    btn('gs-btn danger', 'Zombie Bite (Arm)', () => act('health.damage', { damage: 22, part: 'LeftArm', kind: 'ZombieBite' })),
    btn('gs-btn warn', 'Bullet Hit (Leg)', () => act('health.damage', { damage: 30, part: 'LeftLeg', kind: 'Bullet' })),
    btn('gs-btn primary', 'Apply Bandage', () => act('health.heal', { kind: 'bandage' })),
    btn('gs-btn', 'Splint Leg', () => act('health.heal', { kind: 'splint', part: 'LeftLeg' })),
    btn('gs-btn', 'Full Med Reset', () => act('health.heal', { kind: 'full_heal' })),
    btn('gs-btn', '24h Survival Probe', () => runProbe({ probe: 'survival_24h', hours: 24 }))
  );
  hBox.append(hHd, hKv, hBtns);
  host.appendChild(hBox);

  const nBox = el('section', 'gs-box');
  const nHd = el('div', 'gs-head');
  nHd.append(el('span', null, 'Body & Needs (BodyModel)'), el('span', 'gs-tag shared', n.weightBand || 'Healthy'));
  const nKv = el('dl', 'gs-kv');
  addKv(nKv, 'Body Weight', (n.bodyKg || 75) + ' / ' + (n.healthyKg || 75) + ' kg');
  addKv(nKv, 'Fed / Hydration', (n.fedKcal || 0) + ' kcal · ' + Math.round((n.hydration || 0) * 100) + '%');
  addKv(nKv, 'Activity / Fatigue', (n.activity || 'Rest') + ' · ' + Math.round((n.fatigue || 0) * 100) + '%');
  const nBtns = el('div', 'gs-btn-grid');
  const firstFood = (catalog && catalog.foods && catalog.foods[0]) ? catalog.foods[0].id : '';
  nBtns.append(
    btn('gs-btn', '+6h Fast Forward', () => act('needs.fast_forward', { hours: 6, activity: 'Average' })),
    btn('gs-btn warn', '+24h Work Drain', () => act('needs.fast_forward', { hours: 24, activity: 'Work' })),
    btn('gs-btn primary', 'Give & Eat Food', async () => {
      if (firstFood) { await act('inventory.give', { itemId: firstFood, qty: 1 }); await act('needs.consume', { itemId: firstFood }); }
    }),
    btn('gs-btn', '+8h Rest', () => act('needs.fast_forward', { hours: 8, activity: 'Rest' }))
  );
  nBox.append(nHd, nKv, nBtns);
  host.appendChild(nBox);

  const cBox = el('section', 'gs-box');
  const cHd = el('div', 'gs-head');
  cHd.append(el('span', null, 'Crafting (' + (cr.totalRecipes || 0) + ' real recipes)'), el('span', 'gs-sub', 'Crafted: ' + (cr.craftedCount || 0)));
  const cList = el('div', 'gs-pt-list');
  for (const r of (cr.featuredRecipes || []).slice(0, 12)) {
    const row = el('div', 'gs-row');
    const top = el('div', 'gs-row-top');
    top.append(el('strong', null, r.displayName),
      btn('gs-mini-btn', r.canCraft ? 'Craft' : 'Sandbox Craft', () => act('craft.execute', { recipeId: r.recipeId, autoGrant: !r.canCraft })));
    row.append(top, el('div', 'gs-sub', (r.ingredientsText || 'None') + ' -> ' + (r.outputsText || 'Output')));
    cList.appendChild(row);
  }
  cBox.append(cHd, cList);
  host.appendChild(cBox);
}

export function renderBaseSubTab(host, state, catalog, act, runProbe) {
  const b = state.base || {};

  const bBox = el('section', 'gs-box');
  bBox.appendChild(el('div', 'gs-head', 'Building (' + (b.catalogPieceCount || 0) + ' BuildCatalog pcs)'));
  const pieceSel = el('select', 'gs-sel');
  for (const p of ((catalog && catalog.buildPieces) || []).slice(0, 40)) {
    const o = el('option', null, p.id + ' (' + p.category + ' · ' + p.hp + 'HP)'); o.value = p.id; pieceSel.appendChild(o);
  }
  const tierSel = el('select', 'gs-sel');
  for (let t = 1; t <= 4; t++) { const o = el('option', null, 'T' + t); o.value = String(t); tierSel.appendChild(o); }
  const bRow = el('div', 'gs-pt-row');
  bRow.append(pieceSel, tierSel, btn('gs-btn primary', 'Place 3D', () => act('build.place', { pieceId: pieceSel.value, tier: Number(tierSel.value), free: true })));
  bBox.appendChild(bRow);
  for (const p of (b.placedPieces || []).slice(-6)) {
    const r = el('div', 'gs-row-top');
    r.append(el('span', 'gs-sub', '#' + p.id + ' ' + p.pieceId + ' T' + p.tier + ' (' + p.hp + 'HP)'),
      btn('gs-mini-btn', 'Del', () => act('build.remove', { id: p.id })));
    bBox.appendChild(r);
  }
  host.appendChild(bBox);

  const pBox = el('section', 'gs-box');
  const pHd = el('div', 'gs-head');
  pHd.append(el('span', null, 'Power Grid (PowerNetworkBuilder)'),
    el('span', 'gs-tag ' + (b.powerOverload ? 'critical' : 'shared'), (b.powerProducedWatts || 0) + 'W / ' + (b.powerDemandWatts || 0) + 'W'));
  const pBtns = el('div', 'gs-chips');
  pBtns.append(
    btn('gs-mini-btn', '+Generator', () => act('power.add', { kind: 'generator' })),
    btn('gs-mini-btn', '+Pump 800W', () => act('power.add', { kind: 'water_pump' })),
    btn('gs-mini-btn', '+Flood 500W', () => act('power.add', { kind: 'floodlight' })),
    btn('gs-mini-btn', 'Probe Grid', () => runProbe({ probe: 'power_grid_24h' }))
  );
  pBox.append(pHd, pBtns);
  for (const n of (b.powerNodes || []).slice(0, 8)) {
    const r = el('div', 'gs-row-top');
    r.append(el('span', 'gs-sub', n.id + ' (' + n.watts + 'W · ' + n.loadState + ')'),
      btn('gs-mini-btn', n.online ? 'Turn Off' : 'Turn On', () => act('power.toggle', { nodeId: n.id })));
    pBox.appendChild(r);
  }
  host.appendChild(pBox);

  const fBox = el('section', 'gs-box');
  fBox.appendChild(el('div', 'gs-head', 'Farming & Butchery (FarmField)'));
  const fActs = el('div', 'gs-btn-grid');
  fActs.append(
    btn('gs-btn', 'Plant Plot #2', () => act('farm.plant', { plotId: 2 })),
    btn('gs-btn', 'Water Plot #1', () => act('farm.water', { plotId: 1 })),
    btn('gs-btn primary', '+48h Grow', () => act('farm.grow', { hours: 48 })),
    btn('gs-btn', 'Butcher Carcass', () => act('farm.butcher', {}))
  );
  fBox.appendChild(fActs);
  for (const pl of (b.farmPlots || [])) {
    const r = el('div', 'gs-row-top');
    r.append(el('span', 'gs-sub', 'Plot #' + pl.plotId + ': ' + (pl.cropId || 'Empty') + ' · ' + pl.stage + ' (' + Math.round((pl.progress01 || 0) * 100) + '%)'),
      pl.ready ? btn('gs-mini-btn', 'Harvest', () => act('farm.harvest', { plotId: pl.plotId })) : el('span', 'gs-sub', pl.watered ? 'Wet' : 'Dry'));
    fBox.appendChild(r);
  }
  host.appendChild(fBox);

  const fiBox = el('section', 'gs-box');
  fiBox.appendChild(el('div', 'gs-head', 'Fire & BurnTable (' + (b.fires || []).length + ' fires)'));
  const fiBtns = el('div', 'gs-btn-grid');
  fiBtns.append(
    btn('gs-btn danger', 'Ignite Fire in 3D', () => act('fire.ignite', { fuel: 4 })),
    btn('gs-btn', 'Extinguish All', () => act('fire.extinguish', {}))
  );
  fiBox.appendChild(fiBtns);
  host.appendChild(fiBox);
}

export function renderWorldSubTab(host, state, catalog, act, runProbe) {
  const m = state.worldMeta || {};

  const eBox = el('section', 'gs-box');
  eBox.appendChild(el('div', 'gs-head', 'Economy (Trader $' + (m.traderCash || 0) + ' · You $' + (m.playerCash || 0) + ')'));
  const eBtns = el('div', 'gs-btn-grid');
  eBtns.append(
    btn('gs-btn primary', 'Buy Bandage', () => act('economy.buy', { itemId: 'med_bandage', qty: 1 })),
    btn('gs-btn', 'Buy 9mm x10', () => act('economy.buy', { itemId: 'ammo_9mm', qty: 10 })),
    btn('gs-btn', 'Buy Glock', () => act('economy.buy', { itemId: 'weapon_glock', qty: 1 })),
    btn('gs-btn', 'Sell Mug', () => act('economy.sell', { itemId: 'clutter_mug', qty: 1 }))
  );
  eBox.append(eBtns, el('div', 'gs-sub', m.lastTradeSummary || ''));
  host.appendChild(eBox);

  const wBox = el('section', 'gs-box');
  const wHd = el('div', 'gs-head');
  wHd.append(el('span', null, 'Wanted & Prison'), el('span', 'gs-tag ' + (m.wantedStars > 0 ? 'critical' : 'shared'), (m.wantedStars || 0) + '★ · Heat ' + (m.wantedHeat || 0)));
  const crimeSel = el('select', 'gs-sel');
  for (const cr of ((catalog && catalog.crimes) || ['Assault', 'VehicleTheft', 'Murder', 'GunDischarge'])) {
    const o = el('option', null, cr); o.value = cr; crimeSel.appendChild(o);
  }
  const wRow = el('div', 'gs-pt-row');
  wRow.append(crimeSel, btn('gs-btn danger', 'Commit', () => act('wanted.commit', { crime: crimeSel.value })), btn('gs-btn', 'Clear', () => act('wanted.clear', {})));
  const prBtns = el('div', 'gs-chips');
  prBtns.append(
    btn('gs-mini-btn', 'Book Prison', () => act('prison.book', { hours: 10 })),
    btn('gs-mini-btn', 'Release', () => act('prison.release', {})),
    btn('gs-mini-btn', 'Probe 1..5★', () => runProbe({ probe: 'wanted_escalation' }))
  );
  wBox.append(wHd, wRow, el('div', 'gs-sub', (m.wantedDispatchSummary || '') + ' | Officer: ' + (m.officerDecision || '') + ' | ' + (m.prisonStatus || '')), prBtns);
  host.appendChild(wBox);

  const vBox = el('section', 'gs-box');
  vBox.appendChild(el('div', 'gs-head', 'Driving & Riding (Core Physics Rules)'));
  const vBtns = el('div', 'gs-chips');
  vBtns.append(
    btn('gs-mini-btn', m.inVehicle ? 'Exit Car' : 'Enter Car', () => act('vehicle.enter', {})),
    btn('gs-mini-btn', 'Hotwire', () => act('vehicle.hotwire', {})),
    btn('gs-mini-btn', 'Crash 22m/s', () => act('vehicle.crash', { speed: 22 })),
    btn('gs-mini-btn', 'Repair', () => act('vehicle.repair', {})),
    btn('gs-mini-btn', '+Armour', () => act('vehicle.armour', {}))
  );
  const rBtns = el('div', 'gs-chips');
  rBtns.append(
    btn('gs-mini-btn', m.mountedHorse ? 'Dismount' : 'Mount Horse', () => act('riding.mount', {})),
    btn('gs-mini-btn', 'Gallop', () => act('riding.gallop', {})),
    btn('gs-mini-btn', 'Couched Lance', () => act('riding.lance', {}))
  );
  vBox.append(vBtns, el('div', 'gs-sub', m.vehicleSummary || ''), rBtns, el('div', 'gs-sub', m.ridingSummary || ''));
  host.appendChild(vBox);

  const mBox = el('section', 'gs-box');
  mBox.appendChild(el('div', 'gs-head', 'Factions, Perception, Social & Jobs'));
  const facChips = el('div', 'gs-chips');
  for (const [k, v] of Object.entries(m.factionStandings || {})) facChips.appendChild(el('span', 'gs-chip', k + ': ' + v));
  const mBtns = el('div', 'gs-btn-grid');
  mBtns.append(
    btn('gs-btn', '+Civilians Rep', () => act('meta.faction', { faction: 'Civilians', delta: 8 })),
    btn('gs-btn', 'Emit 45m Noise', () => act('meta.perception_noise', { radius: 45 })),
    btn('gs-btn', 'Social Chat', () => act('meta.social', {})),
    btn('gs-btn', 'Landscape 12m³', () => act('meta.landscape', { volume: 12 }))
  );
  mBox.append(facChips, mBtns, el('div', 'gs-sub', 'Awareness: ' + (m.perceptionActivePairs || 0) + ' pairs (' + Math.round((m.maxAwareness01 || 0) * 100) + '%) · ' + (m.landscapeEstimate || '')), el('div', 'gs-sub', m.lastSocialLine || ''));
  host.appendChild(mBox);
}
