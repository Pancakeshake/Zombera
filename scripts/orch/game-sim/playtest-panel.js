/* playtest-panel.js - Unified 'Playtest' right-rail workbench controller & API client
   driving all 18 real Unity Core/SimCore gameplay systems with live hotkeys (F/R/V). */

import { renderInventorySubTab, renderCombatSubTab } from './playtest-ui-combat.js';
import { renderSurvivalSubTab, renderBaseSubTab, renderWorldSubTab } from './playtest-ui-world.js';

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}

function clear(n) { while (n && n.firstChild) n.removeChild(n.firstChild); }

export function createPlaytestController(host, st, getCsrf, stepNow) {
  if (!host) return { loadAll: () => {}, onTabActivated: () => {} };

  const ui = {
    subTab: 'inv',
    itemQuery: '',
    itemCat: 'all',
    catalog: null,
    state: null,
    lastMsg: 'Loading real Unity .asset catalog...',
    lastProbe: null,
    rerender: () => renderBody()
  };

  const nav = el('div', 'gs-seg gs-seg-5');
  const subBtns = [];
  for (const [id, lbl] of [['inv', 'Inv'], ['combat', 'Combat'], ['survival', 'Survival'], ['base', 'Base'], ['world', 'World']]) {
    const b = el('button', 'gs-seg-btn', lbl);
    b.type = 'button';
    b.dataset.pt = id;
    b.setAttribute('aria-pressed', id === ui.subTab ? 'true' : 'false');
    b.addEventListener('click', () => {
      ui.subTab = id;
      subBtns.forEach(x => x.setAttribute('aria-pressed', x.dataset.pt === id ? 'true' : 'false'));
      renderBody();
    });
    subBtns.push(b);
    nav.appendChild(b);
  }

  const banner = el('div', 'gs-pt-banner', ui.lastMsg);
  const probeBox = el('div', 'gs-pt-probe'); probeBox.hidden = true;
  const body = el('div', 'gs-tab-body');
  host.append(nav, banner, probeBox, body);

  async function loadCatalog(forceReload) {
    try {
      const tok = await getCsrf();
      if (forceReload) {
        await fetch('/api/game-sim/catalog/reload', { method: 'POST', headers: { 'X-Orch-Token': tok } });
      }
      const r = await fetch('/api/game-sim/catalog?limit=400', { cache: 'no-store' });
      if (r.ok) ui.catalog = await r.json();
    } catch { }
  }

  async function refreshState() {
    try {
      const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/playtest/state', { cache: 'no-store' });
      if (!r.ok) return;
      const j = await r.json();
      if (j && j.ok && j.state) {
        ui.state = j.state;
        const sum = j.state.catalog || {};
        if (ui.lastMsg.startsWith('Loading'))
          ui.lastMsg = 'Loaded ' + (sum.itemCount || 0) + ' items · ' + (sum.weaponCount || 0) + ' weapons · ' + (sum.recipeCount || 0) + ' recipes · ' + (sum.buildPieceCount || 0) + ' build pcs';
        renderBody();
      }
    } catch { }
  }

  async function act(action, args) {
    try {
      const tok = await getCsrf();
      const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/playtest/action', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok },
        body: JSON.stringify({ action, args: args || {} })
      });
      if (!r.ok) return null;
      const j = await r.json();
      if (j) {
        ui.lastMsg = (j.ok ? '✓ ' : '✗ ') + (j.summary || action);
        if (j.state) ui.state = j.state;
        renderBody();
        stepNow(1);
      }
      return j;
    } catch { return null; }
  }

  async function runProbe(req) {
    if (req && req.probe === '_reload_catalog') {
      ui.lastMsg = 'Reloading Unity .asset YAML & JSON catalogs...';
      banner.textContent = ui.lastMsg;
      await loadCatalog(true);
      await refreshState();
      ui.lastMsg = '✓ Reloaded Unity .asset catalog from disk';
      renderBody();
      return;
    }
    try {
      const tok = await getCsrf();
      const r = await fetch('/api/game-sim/' + encodeURIComponent(st.seedId) + '/playtest/probe', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Orch-Token': tok },
        body: JSON.stringify(req || { probe: 'full_suite' })
      });
      if (!r.ok) return;
      const j = await r.json();
      ui.lastProbe = j;
      ui.lastMsg = '⚡ Probe ' + (j.probe || '') + ' (' + (j.elapsedMs || 0) + 'ms): ' + (j.summary || '');
      renderBody();
    } catch { }
  }

  function renderBody() {
    banner.textContent = ui.lastMsg;
    clear(probeBox);
    if (ui.lastProbe && ui.lastProbe.summary) {
      probeBox.hidden = false;
      probeBox.appendChild(el('strong', null, 'Probe [' + ui.lastProbe.probe + '] · ' + ui.lastProbe.elapsedMs + 'ms'));
      probeBox.appendChild(el('div', 'gs-sub', ui.lastProbe.summary));
      const m = ui.lastProbe.metrics || {};
      for (const [k, v] of Object.entries(m)) {
        if (typeof v === 'string') probeBox.appendChild(el('div', 'gs-sub', k + ': ' + v));
      }
    } else {
      probeBox.hidden = true;
    }
    clear(body);
    if (!ui.state) {
      body.appendChild(el('div', 'gs-sub', 'Initializing real Unity Core session...'));
      return;
    }
    if (ui.subTab === 'inv') renderInventorySubTab(body, ui.state, ui.catalog, act, ui);
    else if (ui.subTab === 'combat') renderCombatSubTab(body, ui.state, ui.catalog, act, runProbe);
    else if (ui.subTab === 'survival') renderSurvivalSubTab(body, ui.state, ui.catalog, act, runProbe);
    else if (ui.subTab === 'base') renderBaseSubTab(body, ui.state, ui.catalog, act, runProbe);
    else renderWorldSubTab(body, ui.state, ui.catalog, act, runProbe);
  }

  window.addEventListener('keydown', ev => {
    if (ev.target && (ev.target.tagName === 'INPUT' || ev.target.tagName === 'SELECT' || ev.target.tagName === 'TEXTAREA')) return;
    if (ev.code === 'KeyF') act('combat.fire', {});
    else if (ev.code === 'KeyR') act('combat.reload', {});
    else if (ev.code === 'KeyV') act('combat.melee', { heavy: false });
  });

  async function loadAll() {
    if (!ui.catalog) await loadCatalog(false);
    await refreshState();
  }

  return { loadAll, onTabActivated: () => loadAll(), act, runProbe, getState: () => ui.state, getCatalog: () => ui.catalog };
}
