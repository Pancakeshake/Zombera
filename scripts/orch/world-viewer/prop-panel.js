/* prop-panel.js - Prop Catalogue picker, Selected Fill Palette, Auto-Fill controls,
   and Placed-In-World manager. Uses pure DOM node construction only. */

function el(tag, cls, txt) {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
}

function clearNode(n) {
  while (n && n.firstChild) n.removeChild(n.firstChild);
}

function fmtNum(v) {
  const n = Number(v || 0);
  if (n >= 1e6) return (n / 1e6).toFixed(2) + 'M';
  if (n >= 1e3) return (n / 1e3).toFixed(1) + 'k';
  return String(Math.round(n));
}

export function createPropPanel(hooks) {
  const q = id => document.getElementById(id);
  const state = {
    page: 1,
    totalPages: 1,
    query: '',
    category: 'all',
    rule1000: 'all',
    items: [],
    activeProp: null,
    palette: new Map(), // propId -> prop dto
    tool: 'orbit',
    searchTimer: null
  };

  function setTool(tool) {
    state.tool = tool;
    document.querySelectorAll('#wv-tool-modes .wv-seg-btn').forEach(b => {
      b.setAttribute('aria-pressed', b.dataset.tool === tool ? 'true' : 'false');
    });
    const banner = q('wv-mode-banner');
    if (banner) {
      if (tool === 'orbit') {
        banner.hidden = true;
      } else if (tool === 'place') {
        const nm = state.activeProp ? state.activeProp.assetName : 'select a prop first';
        banner.textContent = 'Click Place: ' + nm + ' · R rotate · [ / ] scale · Esc orbit';
        banner.hidden = false;
      } else if (tool === 'brush') {
        banner.textContent = 'Brush Paint: click or drag over terrain · Esc orbit';
        banner.hidden = false;
      } else if (tool === 'erase') {
        banner.textContent = 'Erase Mode: click near placed props to remove · Esc orbit';
        banner.hidden = false;
      }
    }
    if (hooks.onToolChanged) hooks.onToolChanged(tool);
  }

  function renderPalette() {
    const host = q('wv-palette-chips');
    const cnt = q('wv-palette-count');
    if (!host) return;
    clearNode(host);
    const list = Array.from(state.palette.values());
    if (cnt) cnt.textContent = list.length + ' selected';
    if (!list.length) {
      host.appendChild(el('span', 'wv-empty', 'Click "+ Fill" on props below to build a fill set.'));
      return;
    }
    list.forEach(p => {
      const chip = el('span', 'wv-chip');
      if (p.hasPreview) {
        const img = el('img');
        img.src = '/api/props/item/' + encodeURIComponent(p.id) + '/preview?w=96';
        img.alt = p.assetName;
        chip.appendChild(img);
      }
      chip.appendChild(el('span', null, p.assetName));
      const rm = el('button', null, '×');
      rm.type = 'button';
      rm.title = 'Remove from fill palette';
      rm.addEventListener('click', () => {
        state.palette.delete(p.id);
        renderPalette();
        renderPropList();
      });
      chip.appendChild(rm);
      host.appendChild(chip);
    });
  }

  function selectActiveProp(prop) {
    state.activeProp = prop;
    const lbl = q('wv-active-prop-lbl');
    if (lbl) lbl.textContent = prop ? prop.assetName : 'none selected';
    if (!state.palette.has(prop.id) && state.palette.size === 0) {
      state.palette.set(prop.id, prop);
      renderPalette();
    }
    renderPropList();
    if (state.tool === 'orbit') setTool('place');
    else setTool(state.tool);
  }

  function renderPropList() {
    const host = q('wv-prop-list');
    if (!host) return;
    clearNode(host);
    if (!state.items.length) {
      host.appendChild(el('div', 'wv-empty', 'No Game-Ready props match this filter.'));
      return;
    }
    state.items.forEach(p => {
      const isAct = state.activeProp && state.activeProp.id === p.id;
      const inPal = state.palette.has(p.id);
      const row = el('div', 'wv-prop-item' + (isAct ? ' active' : ''));

      const img = el('img', 'wv-prop-thumb');
      img.loading = 'lazy';
      img.decoding = 'async';
      img.alt = p.assetName;
      if (p.hasPreview) img.src = '/api/props/item/' + encodeURIComponent(p.id) + '/preview?w=96';
      row.appendChild(img);

      const meta = el('div', 'wv-prop-meta');
      meta.appendChild(el('div', 'wv-prop-name', p.assetName));
      const sz = Array.isArray(p.sizeM) && p.sizeM.length >= 3
        ? p.sizeM.map(v => Number(v).toFixed(1)).join('×') + 'm'
        : (p.maxDimM ? p.maxDimM + 'm' : '-');
      const ruleTxt = p.rule1000Status === 'pass' ? '1k/m OK' : (p.rule1000Status === 'stretch' ? 'stretch' : 'over');
      meta.appendChild(el('div', 'wv-prop-sub', p.category + ' · ' + fmtNum(p.finalTris) + ' tris · ' + sz + ' · ' + ruleTxt));
      row.appendChild(meta);

      const addBtn = el('button', 'wv-prop-add' + (inPal ? ' in' : ''), inPal ? 'In Fill' : '+ Fill');
      addBtn.type = 'button';
      addBtn.addEventListener('click', ev => {
        ev.stopPropagation();
        if (state.palette.has(p.id)) state.palette.delete(p.id);
        else state.palette.set(p.id, p);
        if (!state.activeProp) {
          state.activeProp = p;
          const lbl = q('wv-active-prop-lbl');
          if (lbl) lbl.textContent = p.assetName;
        }
        renderPalette();
        renderPropList();
      });
      row.appendChild(addBtn);

      row.addEventListener('click', () => selectActiveProp(p));
      host.appendChild(row);
    });
  }

  function fetchCatalog() {
    const params = new URLSearchParams();
    params.set('stage', 'game-ready');
    params.set('page', String(state.page));
    params.set('pageSize', '24');
    params.set('sort', 'name');
    if (state.query) params.set('q', state.query);
    if (state.category !== 'all') params.set('category', state.category);
    if (state.rule1000 !== 'all') params.set('rule1000', state.rule1000);

    fetch('/api/props/catalog?' + params.toString())
      .then(r => (r.ok ? r.json() : null))
      .then(data => {
        if (!data || !data.ok) return;
        state.items = data.items || [];
        state.totalPages = Math.max(1, Number(data.totalPages || 1));
        const cnt = q('wv-cat-count');
        if (cnt) cnt.textContent = fmtNum(data.totalFiltered) + ' props';
        const pg = q('wv-prop-page');
        if (pg) pg.textContent = 'Page ' + state.page + ' / ' + state.totalPages;
        const prev = q('wv-prop-prev'), next = q('wv-prop-next');
        if (prev) prev.disabled = state.page <= 1;
        if (next) next.disabled = state.page >= state.totalPages;

        const catSel = q('wv-prop-cat');
        if (catSel && catSel.options.length <= 1 && Array.isArray(data.categories)) {
          data.categories.forEach(c => {
            const opt = el('option', null, c.name + ' (' + c.count + ')');
            opt.value = c.name;
            catSel.appendChild(opt);
          });
        }
        renderPropList();
      })
      .catch(() => {
        const cnt = q('wv-cat-count');
        if (cnt) cnt.textContent = 'Catalog unavailable';
      });
  }

  function renderPlacedSummary(summary) {
    const list = q('wv-placed-list');
    const tot = q('wv-placed-total');
    const pInst = q('wv-stat-pinst');
    const pTris = q('wv-stat-ptris');
    const undoBtn = q('wv-undo-props');
    if (tot) tot.textContent = summary.totalInstances + (summary.dirty ? ' *' : '');
    if (pInst) pInst.textContent = fmtNum(summary.totalInstances);
    if (pTris) pTris.textContent = fmtNum(summary.totalTris);
    if (undoBtn) undoBtn.disabled = !summary.canUndo;
    if (!list) return;
    clearNode(list);
    if (!summary.groups.length) {
      list.appendChild(el('div', 'wv-empty', 'Select props on the right to place or auto-fill.'));
      return;
    }
    summary.groups.forEach(g => {
      const row = el('div', 'wv-placed-row');
      const nm = el('span', 'wv-placed-name', g.assetName + ' ×' + g.count);
      nm.title = g.assetName + ' · ' + fmtNum(g.tris) + ' tris total';
      row.appendChild(nm);

      const fly = el('button', 'wv-mini-btn', 'Go');
      fly.type = 'button';
      fly.addEventListener('click', () => hooks.onFocusXZ && hooks.onFocusXZ(g.sampleX, g.sampleZ, 90));
      row.appendChild(fly);

      const del = el('button', 'wv-mini-btn', '×');
      del.type = 'button';
      del.title = 'Remove all ' + g.assetName;
      del.addEventListener('click', () => hooks.onRemoveGroup && hooks.onRemoveGroup(g.propId));
      row.appendChild(del);

      list.appendChild(row);
    });
  }

  function bindUi() {
    document.querySelectorAll('#wv-tool-modes .wv-seg-btn').forEach(b => {
      b.addEventListener('click', () => setTool(b.dataset.tool));
    });
    const search = q('wv-prop-search');
    if (search) {
      search.addEventListener('input', () => {
        clearTimeout(state.searchTimer);
        state.searchTimer = setTimeout(() => {
          state.query = search.value.trim();
          state.page = 1;
          fetchCatalog();
        }, 180);
      });
    }
    const catSel = q('wv-prop-cat');
    if (catSel) catSel.addEventListener('change', () => { state.category = catSel.value; state.page = 1; fetchCatalog(); });
    const ruleSel = q('wv-prop-rule');
    if (ruleSel) ruleSel.addEventListener('change', () => { state.rule1000 = ruleSel.value; state.page = 1; fetchCatalog(); });
    const prev = q('wv-prop-prev'), next = q('wv-prop-next');
    if (prev) prev.addEventListener('click', () => { if (state.page > 1) { state.page--; fetchCatalog(); } });
    if (next) next.addEventListener('click', () => { if (state.page < state.totalPages) { state.page++; fetchCatalog(); } });

    const runFill = q('wv-run-fill');
    if (runFill) {
      runFill.addEventListener('click', () => {
        const pal = Array.from(state.palette.values());
        const useList = pal.length ? pal : (state.activeProp ? [state.activeProp] : []);
        const res = hooks.onAutoFill ? hooks.onAutoFill(useList, {
          zone: q('wv-fill-zone').value,
          count: Number(q('wv-fill-count').value || 40),
          radius: Number(q('wv-fill-radius').value || 180),
          spacing: Number(q('wv-fill-spacing').value || 12),
          scale: Number(q('wv-place-scale').value || 1),
          randomYaw: Boolean(q('wv-rand-yaw').checked),
          scaleJitter: true
        }) : { added: 0 };
        const st = q('wv-fill-status');
        if (st) st.textContent = res.added > 0 ? ('Added ' + res.added + ' prop instances.') : (res.reason || 'Nothing placed.');
      });
    }
    const undoBtn = q('wv-undo-props');
    if (undoBtn) undoBtn.addEventListener('click', () => hooks.onUndo && hooks.onUndo());
    const clearBtn = q('wv-clear-props');
    if (clearBtn) clearBtn.addEventListener('click', () => hooks.onClear && hooks.onClear());
  }

  let initialLoaded = false;
  bindUi();

  return {
    loadInitial: () => { if (!initialLoaded) { initialLoaded = true; fetchCatalog(); } },
    getTool: () => state.tool,
    setTool,
    getActiveProp: () => state.activeProp,
    getPalette: () => Array.from(state.palette.values()),
    getPlaceOpts: () => ({
      scale: Number(q('wv-place-scale').value || 1),
      yawDeg: Number(q('wv-place-yaw').value || 0),
      randomYaw: Boolean(q('wv-rand-yaw').checked)
    }),
    adjustYaw: delta => {
      const inp = q('wv-place-yaw');
      if (!inp) return;
      inp.value = String(((Number(inp.value) || 0) + delta + 360) % 360);
    },
    adjustScale: factor => {
      const inp = q('wv-place-scale');
      if (!inp) return;
      inp.value = String(Math.max(0.2, Math.min(10, Math.round((Number(inp.value) || 1) * factor * 10) / 10)));
    },
    renderPlacedSummary
  };
}
