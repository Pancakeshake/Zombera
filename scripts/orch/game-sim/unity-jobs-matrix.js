/* unity-jobs-matrix.js - Standalone ES module porting Unity Zombera's
   JobsTabController.cs, JobsTabController.Grid.cs, and JobsTabController.Schedule.cs
   into Game Sim's F7 JOBS tab. Pure DOM (createElement + textContent only). */

const STYLE_ID = 'uh-jobs-matrix-style';
const JOB_COLUMNS = Object.freeze([
  ['Doctor', 'DOC'], ['Firefight', 'FIR'], ['Guard', 'GRD'], ['Cook', 'COK'], ['Farm', 'FRM'],
  ['Build', 'BLD'], ['Craft', 'CRF'], ['Haul', 'HAL'], ['Scavenge', 'SCV'], ['Dig', 'DIG'], ['Repair', 'REP']
].map(([name, glyph]) => Object.freeze({ name, glyph })));
const SCHEDULE_SLOTS = Object.freeze(['Work', 'Sleep', 'Free', 'Any']);
const PRESET_LABELS = Object.freeze(['DAY SHIFT', 'NIGHT WATCH', 'ANY']);
const DEFAULT_ROSTER = Object.freeze([
  { id: 'survivor', name: 'Survivor', isLeader: true, role: 'Leader', power: 15 },
  { id: 'elena', name: 'Elena', isLeader: false, role: 'Medic', power: 12 },
  { id: 'marcus', name: 'Marcus', isLeader: false, role: 'Guard', power: 14 },
  { id: 'devon', name: 'Devon', isLeader: false, role: 'Scout', power: 11 }
]);
const DEFAULT_PRIORITIES = Object.freeze([
  [2, 1, 1, 3, 3, 2, 2, 3, 2, 3, 2], [1, 1, 3, 1, 2, 0, 3, 3, 2, 0, 4],
  [0, 1, 1, 4, 0, 1, 2, 2, 3, 2, 1], [4, 2, 2, 3, 2, 2, 1, 1, 1, 1, 2]
]);
const BASE_OPS = Object.freeze([
  ['PLANT POTATO', 'farm.plant', { cropId: 'potato' }, 'gold'], ['WATER + GROW', 'farm.water', {}, ''],
  ['HARVEST ALL', 'farm.harvest', {}, 'green'], ['+ GENERATOR', 'power.add_source', { kind: 'generator' }, 'gold'],
  ['DIG TRENCH', 'jobs.enqueue', { kind: 'dig' }, '']
]);

const MATRIX_CSS = [
  '.uh-jm{flex:1 1 auto;min-height:0;display:flex;flex-direction:column;gap:8px;background:#14161a;color:#efe6d0;border:1px solid rgba(242,185,56,.34);border-radius:6px;padding:10px 12px;font-family:"Segoe UI",system-ui,sans-serif;user-select:none;overflow:hidden}',
  '.uh-jm-titlebar,.uh-jm-brushbar,.uh-jm-ops{display:flex;align-items:center;gap:8px;flex-wrap:wrap;padding:7px 10px;background:#1b1e24;border:1px solid rgba(242,185,56,.22);border-radius:4px}.uh-jm-title{font-size:18px;font-weight:900;letter-spacing:.1em;color:#f6e6be;margin-right:4px}',
  '.uh-jm-btn{border:1px solid rgba(242,185,56,.34);background:#232730;color:#d8d1be;font:800 10.5px/1 inherit;letter-spacing:.06em;padding:6px 10px;border-radius:3px;cursor:pointer;text-transform:uppercase;transition:border-color .12s,background .12s}.uh-jm-btn:hover{border-color:#f2b938;background:#312d20;color:#fff}',
  '.uh-jm-btn.active{background:#2d6a4f;border-color:#52b788;color:#ecfdf5}.uh-jm-btn.gold{background:#b8841c;border-color:#f2b938;color:#111317}.uh-jm-btn.gold:hover{background:#d99b26}.uh-jm-btn.green{background:#255f38;border-color:#40c057;color:#e9fce9}.uh-jm-btn.green:hover{background:#2f7a47}',
  '.uh-jm-pill{padding:5px 10px;border-radius:3px;font-size:10.5px;font-weight:900;letter-spacing:.07em;border:1px solid transparent}.uh-jm-pill.calm{background:#1c2e22;border-color:#3b7a4a;color:#8ce99a}.uh-jm-pill.wary{background:#3a2c12;border-color:#d99b26;color:#ffd43b}.uh-jm-pill.alert{background:#47181b;border-color:#e5484d;color:#ff8787}',
  '.uh-jm-summary{font-size:11.5px;font-weight:700;color:#b4bac6}.uh-jm-paused{margin-left:auto;font-size:11px;font-weight:700;color:#f2b938;letter-spacing:.02em}',
  '.uh-jm-brushbar{padding:5px 10px;gap:6px}.uh-jm-brush-lbl{font-size:10px;font-weight:800;letter-spacing:.08em;color:#9aa3b2;text-transform:uppercase;margin-right:2px}.uh-jm-hint{margin-left:auto;font-size:10.5px;color:#8e97a8}',
  '.uh-jm-brush{display:inline-flex;align-items:center;gap:5px;padding:4px 9px;border-radius:3px;border:1px solid #353b47;background:#1e222a;color:#cfd6e0;font:800 10px/1 inherit;letter-spacing:.06em;cursor:pointer}.uh-jm-brush:hover{border-color:#f2b938;color:#fff}.uh-jm-brush.active{border-color:#f2b938;background:#2f2a1d;color:#fff;box-shadow:0 0 0 1px rgba(242,185,56,.45)}.uh-jm-swatch{width:9px;height:9px;border-radius:2px;display:inline-block}',
  '.uh-jm-grid-head,.uh-jm-row-top{display:grid;grid-template-columns:minmax(152px,1.4fr) repeat(11,minmax(38px,1fr));gap:4px;align-items:center}.uh-jm-grid-head{padding:5px 8px;background:#101216;border:1px solid rgba(242,185,56,.26);border-radius:4px}.uh-jm-col-member{font-size:11px;font-weight:800;letter-spacing:.09em;color:#a0a8b8}',
  '.uh-jm-col{display:flex;flex-direction:column;align-items:center;justify-content:center;gap:2px;padding:3px 2px;background:#1b1f27;border:1px solid #2b303a;border-radius:3px}.uh-jm-col-glyph{font-size:11px;font-weight:900;letter-spacing:.05em;color:#f4ead2}.uh-jm-col-cnt{font-size:9.5px;font-weight:800;padding:0 5px;border-radius:8px;background:rgba(242,185,56,.16);color:#f2b938}.uh-jm-col-cnt.zero{background:#232730;color:#626b7a}',
  '.uh-jm-rows{flex:1 1 auto;min-height:0;overflow-y:auto;display:flex;flex-direction:column;gap:6px;padding-right:2px}.uh-jm-row{display:flex;flex-direction:column;gap:5px;padding:6px 8px;background:#191c22;border:1px solid rgba(255,255,255,.07);border-radius:4px}.uh-jm-row:nth-child(even){background:#16191f}.uh-jm-row:hover{border-color:rgba(242,185,56,.34)}',
  '.uh-jm-member{display:flex;flex-direction:column;gap:2px;min-width:0}.uh-jm-mname{font-size:12.5px;font-weight:800;color:#f4ead2;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}.uh-jm-mbadge{font-size:9.5px;font-weight:700;letter-spacing:.05em;color:#f2b938;text-transform:uppercase}',
  '.uh-jm-cell{height:30px;border-radius:3px;border:1px solid #2c323d;background:#1c2028;color:#727b8a;font:900 13px/1 inherit;cursor:pointer;display:flex;align-items:center;justify-content:center;transition:transform .08s,border-color .1s}.uh-jm-cell:hover{border-color:#f2b938;transform:translateY(-1px)}',
  '.uh-jm-cell.p1,.uh-jm-cell.p-on{background:#184a2c;border-color:#2fb364;color:#b2f2bb}.uh-jm-cell.p2{background:#4d3810;border-color:#f2b938;color:#ffe066}.uh-jm-cell.p3{background:#23374d;border-color:#5c85b0;color:#c5dff8}.uh-jm-cell.p4{background:#2a2e38;border-color:#565e70;color:#a4adbd}.uh-jm-cell.p0{background:#161920;border-color:#262b35;color:#555d6b}',
  '.uh-jm-sched{display:flex;align-items:center;gap:6px;padding-top:3px;border-top:1px solid rgba(255,255,255,.05)}.uh-jm-sched-lbl{width:30px;flex:0 0 auto;font-size:9.5px;font-weight:800;letter-spacing:.06em;color:#8b94a5}.uh-jm-hours{flex:1 1 auto;display:grid;grid-template-columns:repeat(24,minmax(14px,1fr));gap:2px}',
  '.uh-jm-hr{height:18px;border:1px solid rgba(0,0,0,.35);border-radius:2px;font:700 8.5px/1 monospace;padding:0;cursor:crosshair;display:flex;align-items:center;justify-content:center}.uh-jm-hr:hover{outline:1px solid #f2b938;z-index:1}.uh-jm-hr.s-work,.uh-jm-swatch.s-work{background:#d99b26;color:#111317}.uh-jm-hr.s-sleep,.uh-jm-swatch.s-sleep{background:#3b5bdb;color:#eef2ff}.uh-jm-hr.s-free,.uh-jm-swatch.s-free{background:#2f9e44;color:#ebfbee}.uh-jm-hr.s-any,.uh-jm-swatch.s-any{background:#2b303a;color:#9aa3b2}',
  '.uh-jm-presets{display:flex;align-items:center;gap:4px;flex:0 0 auto}.uh-jm-preset{border:1px solid #353b47;background:#20242c;color:#b8c0ce;font:800 9px/1 inherit;letter-spacing:.05em;padding:4px 6px;border-radius:3px;cursor:pointer}.uh-jm-preset:hover{border-color:#f2b938;color:#fff}.uh-jm-preset.active{background:#3b3117;border-color:#f2b938;color:#ffe066}',
  '.uh-jm-ops{justify-content:space-between;padding:6px 10px}.uh-jm-ops-btns{display:flex;align-items:center;gap:6px;flex-wrap:wrap}.uh-jm-ops-meta{font-size:11px;font-weight:700;color:#9aa3b2}'
].join('\n');

const el = (tag, cls, txt) => {
  const n = document.createElement(tag);
  if (cls) n.className = cls;
  if (txt !== undefined && txt !== null) n.textContent = String(txt);
  return n;
};
const mkBtn = (cls, txt, onClick) => {
  const b = el('button', cls, txt);
  b.type = 'button';
  if (onClick) b.addEventListener('click', onClick);
  return b;
};
const clear = node => { while (node && node.firstChild) node.removeChild(node.firstChild); };

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style');
  s.id = STYLE_ID;
  s.textContent = MATRIX_CSS;
  document.head.appendChild(s);
}

function slotForPresetHour(presetIndex, h) {
  if (presetIndex === 0) return h === 6 ? 'Any' : (h >= 7 && h <= 18 ? 'Work' : (h >= 19 && h <= 21 ? 'Free' : 'Sleep'));
  if (presetIndex === 1) return h === 6 ? 'Any' : (h >= 7 && h <= 14 ? 'Sleep' : (h >= 15 && h <= 19 ? 'Free' : 'Work'));
  return 'Any';
}

const buildPresetSchedule = p => Array.from({ length: 24 }, (_, h) => slotForPresetHour(p, h));
const PRESET_SCHEDULES = Object.freeze([0, 1, 2].map(i => Object.freeze(buildPresetSchedule(i))));
const detectPresetIndex = sched => PRESET_SCHEDULES.findIndex(ref => ref.every((s, h) => sched[h] === s));

function resolveJobIndex(job) {
  if (typeof job === 'number' && Number.isInteger(job) && job >= 0 && job < JOB_COLUMNS.length) return job;
  const k = String(job || '').trim().toLowerCase();
  return JOB_COLUMNS.findIndex(c => c.name.toLowerCase() === k || c.glyph.toLowerCase() === k);
}

function resolvePresetIndex(preset) {
  if (typeof preset === 'number' && preset >= 0 && preset < PRESET_LABELS.length) return Math.floor(preset);
  const k = String(preset || '').trim().toUpperCase();
  if (k === 'DAY SHIFT' || k === 'DAY' || k === '0') return 0;
  if (k === 'NIGHT WATCH' || k === 'NIGHT' || k === '1') return 1;
  return (k === 'ANY' || k === '2') ? 2 : -1;
}

function computePosture(frame, state) {
  const zombies = Array.isArray(frame && frame.zombies) ? frame.zombies.length : 0;
  const wanted = (state && state.wanted) || {};
  const stars = Number(wanted.stars ?? (frame && frame.wantedStars) ?? 0);
  const heat = Number(wanted.heat ?? (frame && frame.wantedHeat) ?? 0);
  if (zombies >= 6 || stars >= 3 || heat >= 60) return 'ALERT';
  return (zombies >= 1 || stars >= 1 || heat >= 15) ? 'WARY' : 'CALM';
}

function cyclePriority(current, mode, reverse) {
  if (mode === 'Simple') return current > 0 ? 0 : 2;
  if (reverse) return current === 0 ? 4 : current - 1;
  return current === 0 ? 1 : (current >= 4 ? 0 : current + 1);
}

function clampPriority(val) {
  const n = Math.round(Number(val));
  return !Number.isFinite(n) || n <= 0 ? 0 : (n > 4 ? 4 : n);
}

export function createUnityJobsController() {
  let priorityMode = 'Numbers', quietHours = false, activeBrush = 'Work', lastPosture = 'CALM';
  let lastHost = null, lastCtx = null, activeKeys = [], mouseUpBound = false;
  let drag = { active: false, key: null, slot: 'Work' };
  const members = new Map(), aliases = new Map();

  function bindGlobalMouseUp() {
    if (mouseUpBound) return;
    const t = typeof window !== 'undefined' ? window : (typeof document !== 'undefined' ? document : null);
    if (!t || typeof t.addEventListener !== 'function') return;
    t.addEventListener('mouseup', () => { drag.active = false; drag.key = null; });
    mouseUpBound = true;
  }

  function ensureMember(key, idx, meta) {
    const cleanKey = String(key || `Member_${idx + 1}`);
    let entry = members.get(cleanKey);
    if (!entry) {
      entry = { key: cleanKey, name: cleanKey, priorities: DEFAULT_PRIORITIES[idx % DEFAULT_PRIORITIES.length].slice(), schedule: buildPresetSchedule(0) };
      members.set(cleanKey, entry);
    }
    if (meta && meta.name) entry.name = String(meta.name);
    aliases.set(cleanKey.toLowerCase(), cleanKey);
    if (meta && meta.id !== undefined && meta.id !== null) aliases.set(String(meta.id).toLowerCase(), cleanKey);
    return entry;
  }

  const resolveMemberKey = mk => aliases.get(String(mk ?? '').trim().toLowerCase()) || ensureMember(String(mk ?? '').trim() || 'Survivor', members.size).key;
  const rerender = () => { if (lastHost && lastCtx) renderJobsTab(lastHost, lastCtx); };

  function resolveRoster(pCtx) {
    const list = pCtx && Array.isArray(pCtx.roster) && pCtx.roster.length > 0 ? pCtx.roster : DEFAULT_ROSTER;
    activeKeys = [];
    return list.map((m, i) => {
      const entry = ensureMember((m && m.name) ? String(m.name) : `Squadmate_0${i + 1}`, i, m);
      activeKeys.push(entry.key);
      const role = (m && m.role) || (m && m.isLeader ? 'Leader' : ((m && m.order) || 'Squad'));
      return { key: entry.key, name: entry.name, role, power: (m && m.power != null) ? Number(m.power) : 10 + i, entry };
    });
  }

  function setPriorityMode(mode) {
    const n = String(mode || '').trim().toLowerCase();
    if (n === 'simple' || n === 'numbers') priorityMode = n === 'simple' ? 'Simple' : 'Numbers';
    rerender();
    return priorityMode;
  }

  function toggleQuietHours(force) {
    quietHours = typeof force === 'boolean' ? force : !quietHours;
    rerender();
    return quietHours;
  }

  function applySchedulePreset(memberKey, preset) {
    const pIdx = resolvePresetIndex(preset);
    if (pIdx < 0) return null;
    const entry = ensureMember(resolveMemberKey(memberKey), members.size);
    entry.schedule = buildPresetSchedule(pIdx);
    rerender();
    return entry.schedule.slice();
  }

  function setMemberPriority(memberKey, job, priority) {
    const colIdx = resolveJobIndex(job);
    if (colIdx < 0) return null;
    const entry = ensureMember(resolveMemberKey(memberKey), members.size);
    entry.priorities[colIdx] = clampPriority(priority);
    rerender();
    return entry.priorities[colIdx];
  }

  function applyCellVisual(btn, prio, memberName, jobName) {
    const simple = priorityMode === 'Simple';
    btn.className = 'uh-jm-cell ' + (simple ? (prio > 0 ? 'p-on' : 'p0') : 'p' + prio);
    btn.textContent = prio > 0 ? (simple ? '✓' : String(prio)) : '—';
    btn.title = `${memberName} · ${jobName}: ${prio > 0 ? 'Priority ' + prio : 'Off'} (LMB next · RMB prev)`;
  }

  function applyHourVisual(btn, hour, slot) {
    btn.className = 'uh-jm-hr s-' + slot.toLowerCase();
    btn.title = `${String(hour).padStart(2, '0')}:00 · ${slot}`;
  }

  function buildTitleBar(pCtx, posture) {
    const bar = el('div', 'uh-jm-titlebar');
    const jobs = (pCtx && pCtx.state && pCtx.state.jobs) || {};
    const openN = jobs.activeCount ?? jobs.openCount ?? 0, doneM = jobs.completedCount ?? 0;
    bar.append(
      el('span', 'uh-jm-title', 'JOBS'),
      mkBtn('uh-jm-btn' + (priorityMode === 'Numbers' ? ' active' : ''), 'NUMBERS', () => setPriorityMode('Numbers')),
      mkBtn('uh-jm-btn' + (priorityMode === 'Simple' ? ' active' : ''), 'SIMPLE', () => setPriorityMode('Simple')),
      el('span', 'uh-jm-pill ' + posture.toLowerCase(), 'POSTURE: ' + posture),
      mkBtn('uh-jm-btn' + (quietHours ? ' active' : ''), quietHours ? 'QUIET HOURS: ON' : 'QUIET HOURS: OFF', () => toggleQuietHours()),
      el('span', 'uh-jm-summary', `Open Jobs: ${openN} · Completed: ${doneM}`),
      el('span', 'uh-jm-paused', 'time paused — the clock will not advance while this tab is open')
    );
    return bar;
  }

  function buildBrushBar() {
    const bar = el('div', 'uh-jm-brushbar');
    bar.appendChild(el('span', 'uh-jm-brush-lbl', 'BRUSH'));
    const btns = [];
    for (const slot of SCHEDULE_SLOTS) {
      const b = mkBtn('uh-jm-brush' + (activeBrush === slot ? ' active' : ''), null, () => {
        activeBrush = slot;
        btns.forEach(([s, btn]) => btn.classList.toggle('active', s === activeBrush));
      });
      b.append(el('span', 'uh-jm-swatch s-' + slot.toLowerCase()), el('span', null, slot.toUpperCase()));
      btns.push([slot, b]);
      bar.appendChild(b);
    }
    bar.appendChild(el('span', 'uh-jm-hint', 'drag: LMB paint · RMB sleep · presets per row'));
    return bar;
  }

  function buildHeaderRow(roster) {
    const head = el('div', 'uh-jm-grid-head');
    head.appendChild(el('div', 'uh-jm-col-member', 'MEMBER'));
    JOB_COLUMNS.forEach((col, c) => {
      let count = 0;
      for (const r of roster) if (r.entry.priorities[c] > 0) count++;
      const cell = el('div', 'uh-jm-col');
      cell.title = `${col.name} (${count} assigned)`;
      cell.append(el('span', 'uh-jm-col-glyph', col.glyph), el('span', 'uh-jm-col-cnt' + (count === 0 ? ' zero' : ''), count));
      head.appendChild(cell);
    });
    return head;
  }

  function buildScheduleStrip(key, entry) {
    const strip = el('div', 'uh-jm-sched'), hoursWrap = el('div', 'uh-jm-hours'), presetsWrap = el('div', 'uh-jm-presets');
    const presetBtns = [];
    const syncPresets = () => { const a = detectPresetIndex(entry.schedule); presetBtns.forEach((b, i) => b.classList.toggle('active', i === a)); };
    const paint = (h, btn, slot) => { entry.schedule[h] = slot; applyHourVisual(btn, h, slot); syncPresets(); };
    for (let h = 0; h < 24; h++) {
      const hb = mkBtn('uh-jm-hr', String(h).padStart(2, '0'));
      applyHourVisual(hb, h, entry.schedule[h]);
      hb.addEventListener('contextmenu', ev => ev.preventDefault());
      hb.addEventListener('mousedown', ev => {
        ev.preventDefault();
        const slot = ev.button === 2 ? 'Sleep' : (ev.ctrlKey ? 'Free' : (ev.altKey ? 'Any' : activeBrush));
        drag = { active: true, key, slot };
        paint(h, hb, slot);
      });
      hb.addEventListener('mouseenter', () => { if (drag.active && drag.key === key) paint(h, hb, drag.slot); });
      hb.addEventListener('mouseup', () => { drag.active = false; drag.key = null; });
      hoursWrap.appendChild(hb);
    }
    PRESET_LABELS.forEach((lbl, p) => {
      const pb = mkBtn('uh-jm-preset', lbl, () => applySchedulePreset(key, p));
      presetBtns.push(pb);
      presetsWrap.appendChild(pb);
    });
    syncPresets();
    strip.append(el('span', 'uh-jm-sched-lbl', '24H'), hoursWrap, presetsWrap);
    return strip;
  }

  function buildMemberRow(row) {
    const wrap = el('div', 'uh-jm-row'), top = el('div', 'uh-jm-row-top'), info = el('div', 'uh-jm-member');
    info.append(el('span', 'uh-jm-mname', row.name), el('span', 'uh-jm-mbadge', `${row.role} · PWR ${row.power}`));
    top.appendChild(info);
    JOB_COLUMNS.forEach((col, c) => {
      const btn = mkBtn('uh-jm-cell', null, () => setMemberPriority(row.key, c, cyclePriority(row.entry.priorities[c], priorityMode, false)));
      applyCellVisual(btn, row.entry.priorities[c], row.name, col.name);
      btn.addEventListener('contextmenu', ev => {
        ev.preventDefault();
        setMemberPriority(row.key, c, cyclePriority(row.entry.priorities[c], priorityMode, true));
      });
      top.appendChild(btn);
    });
    wrap.append(top, buildScheduleStrip(row.key, row.entry));
    return wrap;
  }

  function buildBaseOpsBar(pCtx) {
    const bar = el('div', 'uh-jm-ops'), btns = el('div', 'uh-jm-ops-btns');
    const act = pCtx && typeof pCtx.act === 'function' ? pCtx.act : null;
    for (const [label, action, args, tone] of BASE_OPS) {
      btns.appendChild(mkBtn('uh-jm-btn' + (tone ? ' ' + tone : ''), label, () => { if (act) act(action, args); }));
    }
    const st = (pCtx && pCtx.state) || {}, farm = st.farming || {}, pwr = st.power || {};
    bar.append(btns, el('span', 'uh-jm-ops-meta', `Plots: ${farm.plotCount ?? 0} (${farm.matureCount ?? 0} mature) · Grid: ${pwr.supplyWatts ?? 0}W / ${pwr.demandWatts ?? 0}W`));
    return bar;
  }

  function renderJobsTab(host, pCtx) {
    if (!host) return;
    ensureStyles();
    bindGlobalMouseUp();
    drag = { active: false, key: null, slot: activeBrush };
    lastHost = host;
    lastCtx = pCtx || {};
    clear(host);
    const roster = resolveRoster(lastCtx);
    lastPosture = computePosture(lastCtx.frame, lastCtx.state);
    const root = el('div', 'uh-jm'), rowsWrap = el('div', 'uh-jm-rows');
    for (const row of roster) rowsWrap.appendChild(buildMemberRow(row));
    root.append(buildTitleBar(lastCtx, lastPosture), buildBrushBar(), buildHeaderRow(roster), rowsWrap, buildBaseOpsBar(lastCtx));
    host.appendChild(root);
  }

  function getStats() {
    const keys = activeKeys.length > 0 ? activeKeys : Array.from(members.keys());
    const columnWorkerCounts = Object.fromEntries(JOB_COLUMNS.map(c => [c.name, 0]));
    const scheduleSummary = { Work: 0, Sleep: 0, Free: 0, Any: 0 };
    let activeAssignments = 0;
    const memberSnapshots = [];
    for (const k of keys) {
      const m = members.get(k);
      if (!m) continue;
      m.priorities.forEach((p, c) => { if (p > 0) { activeAssignments++; columnWorkerCounts[JOB_COLUMNS[c].name]++; } });
      m.schedule.forEach(s => { if (scheduleSummary[s] !== undefined) scheduleSummary[s]++; });
      memberSnapshots.push({ key: m.key, name: m.name, priorities: m.priorities.slice(), schedule: m.schedule.slice(), presetIndex: detectPresetIndex(m.schedule) });
    }
    return { priorityMode, quietHours, activeBrush, posture: lastPosture, memberCount: memberSnapshots.length, activeAssignments, columnWorkerCounts, scheduleSummary, members: memberSnapshots };
  }

  function exportState() {
    const out = {};
    for (const [k, m] of members.entries()) out[k] = { priorities: m.priorities.slice(), schedule: m.schedule.slice() };
    return { priorityMode, quietHours, members: out };
  }
  function importState(data) {
    if (!data || typeof data !== 'object') return;
    if (data.priorityMode) priorityMode = data.priorityMode;
    if (typeof data.quietHours === 'boolean') quietHours = data.quietHours;
    if (data.members && typeof data.members === 'object') {
      for (const [k, v] of Object.entries(data.members)) {
        const cur = members.get(k);
        if (cur && Array.isArray(v.priorities)) cur.priorities = v.priorities.slice(0, JOB_COLUMNS.length);
        if (cur && Array.isArray(v.schedule)) cur.schedule = v.schedule.slice(0, 24);
      }
    }
  }

  return { renderJobsTab, setPriorityMode, toggleQuietHours, applySchedulePreset, setMemberPriority, exportState, importState, getStats };
}
