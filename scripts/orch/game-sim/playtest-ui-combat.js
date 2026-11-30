/* playtest-ui-combat.js - Pure-DOM renderers for Inventory/Equipment/Catalog
   and Firearms/Melee Combat/Skills/Probes playtest sub-tabs (pure DOM only). */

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

export function renderInventorySubTab(host, state, catalog, act, ui) {
  const inv = state.inventory || {};
  const sumBox = el('section', 'gs-box');
  const hd = el('div', 'gs-head');
  hd.append(el('span', null, 'Inventory & Carry'), el('span', 'gs-tag shared', inv.carryBand || 'Light'));
  const kv = el('dl', 'gs-kv');
  const addKv = (k, v) => { const d = el('div'); d.append(el('dt', null, k), el('dd', null, v)); kv.appendChild(d); };
  addKv('Weight / Limit', (inv.usedWeightKg || 0) + ' / ' + (inv.limitWeightKg || 0) + ' kg');
  addKv('Move Mult / Sprint', (inv.speedMultiplier || 1) + 'x · ' + (inv.canSprint ? 'Sprint OK' : 'No Sprint'));
  addKv('Armor / Cash', (inv.armorRating || 0) + ' AR · $' + (inv.cash || 0));
  const topActs = el('div', 'gs-btn-grid');
  topActs.append(
    btn('gs-btn', 'Reset Loadout', () => act('inventory.reset_loadout', {})),
    btn('gs-btn', 'Refill Loot Box', () => act('inventory.refill_loot', {}))
  );
  sumBox.append(hd, kv, topActs);
  host.appendChild(sumBox);

  const eqBox = el('section', 'gs-box');
  eqBox.appendChild(el('div', 'gs-head', 'Equipped Slots'));
  const slots = Object.entries(inv.equippedSlots || {});
  if (!slots.length) eqBox.appendChild(el('div', 'gs-sub', 'Nothing equipped'));
  for (const [slot, itemId] of slots) {
    const r = el('div', 'gs-row-top');
    r.append(el('span', 'gs-sub', slot + ': ' + itemId), btn('gs-mini-btn', 'Unequip', () => act('inventory.unequip', { slot })));
    eqBox.appendChild(r);
  }
  host.appendChild(eqBox);

  const bagBox = el('section', 'gs-box');
  const bagHd = el('div', 'gs-head');
  bagHd.append(el('span', null, 'Player Bag (' + (inv.items || []).length + ' stacks)'), el('span', 'gs-sub', 'ItemContainer'));
  bagBox.appendChild(bagHd);
  const bagList = el('div', 'gs-pt-list');
  for (const it of (inv.items || []).slice(0, 20)) {
    const row = el('div', 'gs-row');
    const top = el('div', 'gs-row-top');
    top.append(el('strong', null, it.displayName + (it.quantity > 1 ? ' x' + it.quantity : '')), el('span', 'gs-sub', it.totalWeightKg + 'kg'));
    const bar = el('div', 'gs-chips');
    if (it.equippedSlot) bar.appendChild(el('span', 'gs-tag shared', it.equippedSlot));
    if (it.stolen) bar.appendChild(el('span', 'gs-tag critical', 'Stolen'));
    if (it.canEquip) bar.appendChild(btn('gs-mini-btn', 'Equip', () => act('inventory.equip', { instanceId: it.instanceId })));
    if (it.canConsume) bar.appendChild(btn('gs-mini-btn', 'Use', () => act('needs.consume', { itemId: it.itemId })));
    if (it.category !== 'Currency') bar.appendChild(btn('gs-mini-btn', 'Sell', () => act('economy.sell', { itemId: it.itemId, qty: 1 })));
    bar.appendChild(btn('gs-mini-btn', 'Drop', () => act('inventory.drop', { instanceId: it.instanceId, qty: 1 })));
    row.append(top, bar);
    bagList.appendChild(row);
  }
  bagBox.appendChild(bagList);
  host.appendChild(bagBox);

  const lootBox = el('section', 'gs-box');
  lootBox.appendChild(el('div', 'gs-head', inv.nearbyContainerLabel || 'Nearby Loot Container'));
  for (const it of (inv.nearbyLoot || []).slice(0, 8)) {
    const r = el('div', 'gs-row-top');
    r.append(el('span', 'gs-sub', it.displayName + ' x' + it.quantity + (it.stolen ? ' [Owned]' : '')),
      btn('gs-mini-btn', 'Take', () => act('inventory.loot', { instanceId: it.instanceId })));
    lootBox.appendChild(r);
  }
  host.appendChild(lootBox);

  const catBox = el('section', 'gs-box');
  const catHd = el('div', 'gs-head');
  catHd.append(el('span', null, 'Unity .asset Item Catalog'), el('span', 'gs-sub', ((state.catalog && state.catalog.itemCount) || 0) + ' items'));
  const searchRow = el('div', 'gs-pt-row');
  const inp = el('input', 'gs-sel'); inp.type = 'text'; inp.placeholder = 'Search real Unity items...'; inp.value = ui.itemQuery || '';
  inp.addEventListener('input', () => { ui.itemQuery = inp.value; ui.rerender(); });
  const catSel = el('select', 'gs-sel');
  for (const c of ['all', 'Weapon', 'Melee', 'Armor', 'Food', 'Medical', 'Ammo', 'Material']) {
    const opt = el('option', null, c); opt.value = c; if ((ui.itemCat || 'all') === c) opt.selected = true; catSel.appendChild(opt);
  }
  catSel.addEventListener('change', () => { ui.itemCat = catSel.value; ui.rerender(); });
  searchRow.append(inp, catSel);
  catBox.append(catHd, searchRow);

  const q = (ui.itemQuery || '').trim().toLowerCase();
  const catF = ui.itemCat || 'all';
  const matches = ((catalog && catalog.items) || []).filter(i => {
    if (catF !== 'all' && String(i.category).toLowerCase() !== catF.toLowerCase()) return false;
    return !q || i.itemId.toLowerCase().includes(q) || i.displayName.toLowerCase().includes(q);
  }).slice(0, 14);
  const catList = el('div', 'gs-pt-list');
  for (const it of matches) {
    const r = el('div', 'gs-row-top');
    r.append(el('span', 'gs-sub', it.displayName + ' (' + it.category + ')'),
      btn('gs-mini-btn', '+Give', () => act('inventory.give', { itemId: it.itemId, qty: it.stackable ? 5 : 1 })));
    catList.appendChild(r);
  }
  catBox.appendChild(catList);
  host.appendChild(catBox);
}

export function renderCombatSubTab(host, state, catalog, act, runProbe) {
  const c = state.combat || {};
  const hudBox = el('section', 'gs-box');
  const hd = el('div', 'gs-head');
  hd.append(el('span', null, 'Equipped Weapon'), el('span', 'gs-tag shared', c.weaponCategory || 'Unarmed'));
  const kv = el('dl', 'gs-kv');
  const addKv = (k, v) => { const d = el('div'); d.append(el('dt', null, k), el('dd', null, v)); kv.appendChild(d); };
  addKv('Active', c.equippedWeaponName || 'Unarmed');
  addKv('Ammo (Mag / Res)', c.isMelee ? 'Melee' : (c.magRounds + ' / ' + c.magCapacity + ' (Res ' + c.reserveRounds + ')'));
  addKv('Cone / Bloom', (c.coneHalfAngleDeg || 0) + '° · bloom ' + (c.recoilBloomDeg || 0) + '°');
  addKv('Range / Base Dmg', (c.effectiveRange || 0) + 'm · ' + (c.baseDamage || 0) + ' dmg');
  addKv('Shots / Hits / Kills', (c.shotsFired || 0) + ' / ' + (c.hitsLanded || 0) + ' / ' + (c.kills || 0));
  addKv('Stamina / Reload', (c.stamina || 0) + '% · ' + (c.isReloading ? Math.round((c.reloadProgress01 || 0) * 100) + '%' : 'Ready'));

  const actGrid = el('div', 'gs-btn-grid');
  actGrid.append(
    btn('gs-btn primary', 'Fire Shot (F)', () => act('combat.fire', {})),
    btn('gs-btn', 'Reload (R)', () => act('combat.reload', {})),
    btn('gs-btn', 'Melee Light (V)', () => act('combat.melee', { heavy: false })),
    btn('gs-btn warn', 'Melee Heavy', () => act('combat.melee', { heavy: true })),
    btn('gs-btn danger', 'Stealth Takedown', () => act('combat.melee', { heavy: false, takedown: true })),
    btn('gs-btn', '+Spawn Target Zmb', () => act('combat.spawn_target', { distance: 11 }))
  );

  const stRow = el('div', 'gs-chips');
  for (const stName of ['Upright', 'Crouching', 'Crawling']) {
    const b = btn('gs-mini-btn', stName, () => act('combat.stance', { stance: stName }));
    b.setAttribute('aria-pressed', c.stance === stName ? 'true' : 'false');
    stRow.appendChild(b);
  }
  const adsBtn = btn('gs-mini-btn', c.isAiming ? 'ADS: ON' : 'ADS: OFF', () => act('combat.stance', { aiming: !c.isAiming }));
  adsBtn.setAttribute('aria-pressed', c.isAiming ? 'true' : 'false');
  stRow.appendChild(adsBtn);

  hudBox.append(hd, kv, actGrid, stRow, el('div', 'gs-sub', c.lastActionSummary || 'Ready'));
  host.appendChild(hudBox);

  const wBox = el('section', 'gs-box');
  wBox.appendChild(el('div', 'gs-head', 'Real Unity Weapons (' + ((catalog && catalog.weapons && catalog.weapons.length) || 0) + ')'));
  const wList = el('div', 'gs-pt-list');
  for (const w of ((catalog && catalog.weapons) || [])) {
    const r = el('div', 'gs-row-top');
    const info = w.displayName + ' (' + w.categoryName + ' · ' + w.baseDamage + 'dmg' + (w.isMelee ? '' : ' · ' + w.magazineSize + 'r') + ')';
    const b = btn('gs-mini-btn', 'Equip', async () => {
      if (w.itemId) {
        await act('inventory.give', { itemId: w.itemId, qty: 1 });
        if (w.ammoItemId) await act('inventory.give', { itemId: w.ammoItemId, qty: Math.max(20, w.magazineSize * 2) });
        await act('inventory.equip', { itemId: w.itemId });
      }
    });
    r.append(el('span', 'gs-sub', info), b);
    wList.appendChild(r);
  }
  wBox.appendChild(wList);
  host.appendChild(wBox);

  const skBox = el('section', 'gs-box');
  skBox.appendChild(el('div', 'gs-head', 'Skills & Instant Probes'));
  const skSel = el('select', 'gs-sel');
  for (const [k, v] of Object.entries(c.skillLevels || {})) {
    const o = el('option', null, k + ' (L' + Math.round(v) + ')'); o.value = k; skSel.appendChild(o);
  }
  const skRow = el('div', 'gs-pt-row');
  skRow.append(skSel,
    btn('gs-mini-btn', 'L10', () => act('combat.set_skill', { skill: skSel.value, level: 10 })),
    btn('gs-mini-btn', 'L50', () => act('combat.set_skill', { skill: skSel.value, level: 50 })),
    btn('gs-mini-btn', 'L100', () => act('combat.set_skill', { skill: skSel.value, level: 100 }))
  );
  const prGrid = el('div', 'gs-btn-grid');
  prGrid.append(
    btn('gs-btn', '100-Shot Ballistics', () => runProbe({ probe: 'firearm_ballistics', weaponId: c.equippedWeaponId || '', distance: 25, shots: 100, aiming: true })),
    btn('gs-btn', '200-Swing Melee', () => runProbe({ probe: 'melee_matchup', weaponId: c.equippedWeaponId || '', shots: 200, heavy: false })),
    btn('gs-btn primary', 'Run All 5 Probes', () => runProbe({ probe: 'full_suite', distance: 25, shots: 100, hours: 24 })),
    btn('gs-btn', 'Reload Catalog', () => runProbe({ probe: '_reload_catalog' }))
  );
  skBox.append(skRow, prGrid);
  host.appendChild(skBox);
}
