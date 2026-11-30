/* unity-character-creator.js - Faithful Game Sim port of Unity Zombera's CharacterCreatorController.cs,
   CharacterCreatorDnaHelper.cs, and SquadCustomizerTabController.cs with live 3D UMA DNA & wardrobe swaps. */
import { el, clear } from './unity-hud-chrome.js';

const STYLE_ID = 'uh-char-creator-style';
const HEIGHT_DNA_MIN = 0.20, HEIGHT_DNA_MAX = 0.50, HEIGHT_DNA_NEUTRAL = 0.35, NEUTRAL_HEIGHT_CM = 171;
const ROLES = ['Leader', 'Medic', 'Scout', 'Engineer', 'Guard'];
const SKIN_HEXES = [0xe8bea2, 0xd8a382, 0xbf8664, 0x8e5b3e, 0xf2ccb3, 0xc99271];
const HAIR_HEXES = [0x261b14, 0x4a2f1e, 0x161414, 0x7a5735, 0x6b3220, 0x9b7a49];
const WARDROBE_SLOTS = [
  ['Chest', 'CHEST', ['Brown_Leather_Jacket', 'Denim_Jacket', 'Plaid_Jacket', 'Hi_Vis_Jacket', 'High_Collared_Jacket', 'Button_Up_Shirt', 'Long_shirt', 'White_Shirt', 'Singlet_Shirt', 'Fur_Rimmed_Jacket', 'Police_Shirt']],
  ['Legs', 'LEGS', ['Camo_Pants', 'Suit_Pants', 'Leather_Pants', 'Hi_Vis_Pants', 'Police_Pants', 'Denim_Shorts', 'Gym_Shorts']],
  ['Feet', 'FEET', ['Black_Canvas_Shoes', 'Black_Dress_Shoes', 'Brown_Cowboy_Boots', 'Camo_boots', 'Red_Joggers']],
  ['Helmet', 'HELMET', ['None', 'Camo_Hat', 'Police_Hat', 'Fire_Man_Helmet', 'Swat_Helmet']],
  ['Hands', 'HANDS', ['None', 'Black_Tactical_Gloves', 'Brown_Leather_Gloves', 'Swat_Gloves']],
  ['Cape', 'BACK / BACKPACK', ['None', 'Backpack']]
];
const mkOutfit = (Chest, Legs, Feet, Helmet = 'None', Hands = 'None', Cape = 'None') => ({ Chest, Legs, Feet, Helmet, Hands, Cape });
const PRESETS = [
  { id: 'leather-survivor', name: 'Leather Survivor', role: 'Leader', heightDna: 0.35, upperWeight: 0.56, lowerWeight: 0.52, outfit: mkOutfit('Brown_Leather_Jacket', 'Camo_Pants', 'Camo_boots', 'None', 'Black_Tactical_Gloves', 'Backpack') },
  { id: 'tactical-scout', name: 'Tactical Scout', role: 'Scout', heightDna: 0.34, upperWeight: 0.44, lowerWeight: 0.46, outfit: mkOutfit('High_Collared_Jacket', 'Camo_Pants', 'Black_Canvas_Shoes', 'Swat_Helmet', 'Swat_Gloves', 'Backpack') },
  { id: 'plaid-woodsman', name: 'Plaid Woodsman', role: 'Guard', heightDna: 0.40, upperWeight: 0.68, lowerWeight: 0.60, outfit: mkOutfit('Plaid_Jacket', 'Leather_Pants', 'Brown_Cowboy_Boots', 'Camo_Hat', 'Brown_Leather_Gloves', 'Backpack') },
  { id: 'metro-police', name: 'Metro Police', role: 'Guard', heightDna: 0.37, upperWeight: 0.58, lowerWeight: 0.54, outfit: mkOutfit('Police_Shirt', 'Police_Pants', 'Black_Dress_Shoes', 'Police_Hat', 'Black_Tactical_Gloves', 'None') },
  { id: 'hi-vis-engineer', name: 'Hi-Vis Engineer', role: 'Engineer', heightDna: 0.36, upperWeight: 0.54, lowerWeight: 0.55, outfit: mkOutfit('Hi_Vis_Jacket', 'Hi_Vis_Pants', 'Red_Joggers', 'Fire_Man_Helmet', 'Brown_Leather_Gloves', 'Backpack') },
  { id: 'urban-medic', name: 'Urban Medic', role: 'Medic', heightDna: 0.33, upperWeight: 0.46, lowerWeight: 0.48, outfit: mkOutfit('White_Shirt', 'Suit_Pants', 'Black_Canvas_Shoes', 'None', 'Swat_Gloves', 'Backpack') }
];
const DEFAULT_SQUAD = [
  { slot: 0, name: 'Survivor', sex: 'male', role: 'Leader', heightDna: 0.35, upperWeight: 0.54, lowerWeight: 0.50, skinTone: 0, hairColor: 0, outfit: { ...PRESETS[0].outfit } },
  { slot: 1, name: 'Elena', sex: 'female', role: 'Medic', heightDna: 0.32, upperWeight: 0.44, lowerWeight: 0.46, skinTone: 4, hairColor: 4, outfit: mkOutfit('Denim_Jacket', 'Camo_Pants', 'Black_Canvas_Shoes', 'None', 'None', 'Backpack') },
  { slot: 2, name: 'Marcus', sex: 'male', role: 'Guard', heightDna: 0.40, upperWeight: 0.66, lowerWeight: 0.60, skinTone: 3, hairColor: 2, outfit: mkOutfit('Plaid_Jacket', 'Leather_Pants', 'Brown_Cowboy_Boots', 'Camo_Hat', 'Brown_Leather_Gloves', 'None') },
  { slot: 3, name: 'Devon', sex: 'male', role: 'Scout', heightDna: 0.36, upperWeight: 0.48, lowerWeight: 0.48, skinTone: 5, hairColor: 5, outfit: mkOutfit('High_Collared_Jacket', 'Suit_Pants', 'Red_Joggers', 'None', 'Black_Tactical_Gloves', 'Backpack') }
];

const CREATOR_CSS = [
  '.uh-cc-drawer{position:fixed;left:14px;top:54px;bottom:16px;width:min(440px,calc(100vw - 28px));z-index:96;display:flex;flex-direction:column;background:linear-gradient(180deg,rgba(14,16,22,.97),rgba(8,10,15,.98));border:1.5px solid rgba(242,185,56,.78);border-radius:6px;box-shadow:0 20px 52px rgba(0,0,0,.84),inset 0 0 20px rgba(242,185,56,.08);color:#f3ebd8;font-family:\'ZomberaMontserrat\',\'Segoe UI\',system-ui,sans-serif;user-select:none;overflow:hidden}.uh-cc-drawer[hidden],.uh-cc-notice[hidden]{display:none}',
  '.uh-cc-head{display:flex;align-items:center;justify-content:space-between;gap:8px;padding:11px 14px;background:linear-gradient(90deg,rgba(242,185,56,.18),rgba(14,16,22,.94) 65%);border-bottom:1px solid rgba(242,185,56,.4)}.uh-cc-title{font-size:14px;font-weight:800;letter-spacing:.1em;color:#f6e6be;text-transform:uppercase}.uh-cc-row,.uh-cc-pills,.uh-cc-tabs,.uh-cc-foot{display:flex;align-items:center;gap:6px}',
  '.uh-cc-pills{padding:8px 12px;background:rgba(16,19,26,.92);border-bottom:1px solid rgba(255,255,255,.07);flex-wrap:wrap}.uh-cc-tabs{padding:8px 12px 0;background:rgba(12,14,20,.95);border-bottom:1px solid rgba(242,185,56,.28)}.uh-cc-tab{flex:1 1 0;padding:7px 6px;border:1px solid rgba(242,185,56,.24);border-bottom:none;border-radius:4px 4px 0 0;background:rgba(18,21,28,.88);color:#b7becc;font-family:inherit;font-size:10.5px;font-weight:800;letter-spacing:.06em;cursor:pointer;text-transform:uppercase}.uh-cc-tab.active{background:rgba(46,37,20,.96);border-color:rgba(242,185,56,.78);color:#ffe49c}',
  '.uh-cc-btn{border:1px solid rgba(242,185,56,.45);background:rgba(22,25,33,.94);color:#efe6d0;font-family:inherit;font-size:11px;font-weight:800;letter-spacing:.05em;padding:5px 9px;border-radius:3px;cursor:pointer;text-transform:uppercase}.uh-cc-btn:hover{border-color:#f2b938;background:rgba(52,42,22,.95);color:#fff}.uh-cc-btn.active,.uh-cc-btn.gold{background:linear-gradient(180deg,#edc052,#bc8822);color:#111317;border-color:#ffe082}.uh-cc-pill{flex:1 1 0;min-width:0;padding:5px 6px;font-size:11px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis}',
  '.uh-cc-notice{padding:6px 14px;font-size:11px;font-weight:700;color:#f3d58c;background:rgba(242,185,56,.11);border-bottom:1px solid rgba(242,185,56,.22)}.uh-cc-body{flex:1 1 auto;overflow-y:auto;padding:12px 14px;display:flex;flex-direction:column;gap:10px}.uh-cc-field{display:flex;flex-direction:column;gap:5px}.uh-cc-lbl{display:flex;justify-content:space-between;align-items:center;font-size:10.5px;font-weight:800;letter-spacing:.08em;color:#d9bc77;text-transform:uppercase}.uh-cc-val{color:#f5efe0;font-weight:700;letter-spacing:.03em;text-transform:none}',
  '.uh-cc-input,.uh-cc-select{width:100%;box-sizing:border-box;background:rgba(18,21,29,.96);border:1px solid rgba(242,185,56,.38);border-radius:3px;color:#f5efe0;font-family:inherit;font-size:12px;font-weight:700;padding:6px 8px}.uh-cc-range{width:100%;accent-color:#f2b938;cursor:pointer}.uh-cc-swatches{display:flex;gap:8px;flex-wrap:wrap}.uh-cc-swatch{width:28px;height:28px;border-radius:4px;border:2px solid rgba(255,255,255,.22);cursor:pointer;padding:0}.uh-cc-swatch.active{border-color:#ffe082;box-shadow:0 0 0 2px rgba(242,185,56,.45)}',
  '.uh-cc-ward-row{display:grid;grid-template-columns:30px 1fr 30px;gap:6px;align-items:center}.uh-cc-presets{display:grid;grid-template-columns:1fr 1fr;gap:8px}.uh-cc-preset{display:flex;flex-direction:column;align-items:flex-start;gap:3px;padding:9px 10px;text-align:left;background:rgba(19,22,30,.94);border:1px solid rgba(242,185,56,.3);border-radius:4px;color:#f4eedf;cursor:pointer;font-family:inherit}.uh-cc-preset:hover{border-color:#f2b938;background:rgba(42,35,20,.92)}.uh-cc-preset-name{font-size:12px;font-weight:800;color:#f6e2ae}.uh-cc-preset-meta{font-size:10.5px;color:#a7afbe}',
  '.uh-cc-foot{padding:10px 12px;border-top:1px solid rgba(242,185,56,.32);background:rgba(12,14,20,.98);justify-content:space-between}'
].join('\n');

const clamp01 = v => Math.max(0, Math.min(1, Number.isFinite(Number(v)) ? Number(v) : 0));
const clampSlot = i => Math.max(0, Math.min(DEFAULT_SQUAD.length - 1, Math.trunc(Number(i) || 0)));
const sliderToHeightDna = s => +(HEIGHT_DNA_MIN + clamp01(s) * (HEIGHT_DNA_MAX - HEIGHT_DNA_MIN)).toFixed(4);
const heightDnaToSlider = d => clamp01((Number(d ?? HEIGHT_DNA_NEUTRAL) - HEIGHT_DNA_MIN) / (HEIGHT_DNA_MAX - HEIGHT_DNA_MIN));
const heightDnaToScale = d => +(0.8 + heightDnaToSlider(d) * 0.4).toFixed(4);
const heightDnaToCm = d => Math.round(NEUTRAL_HEIGHT_CM * heightDnaToScale(d));
const hexCss = h => '#' + h.toString(16).padStart(6, '0');
const prettyId = id => String(id || 'None').replace(/_/g, ' ');
const pickRand = arr => arr[Math.floor(Math.random() * arr.length)];
const cloneProfile = src => ({ ...src, outfit: { ...src.outfit } });

function ensureStyles() {
  if (typeof document === 'undefined' || !document.head || document.getElementById(STYLE_ID)) return;
  const s = document.createElement('style'); s.id = STYLE_ID; s.textContent = CREATOR_CSS; document.head.appendChild(s);
}
function mkBtn(cls, txt, onClick) {
  const b = el('button', cls, txt); b.type = 'button'; b.addEventListener('click', onClick); return b;
}
function mkSelect(items, curVal, fmt, onChange) {
  const sel = el('select', 'uh-cc-select');
  for (const id of items) { const o = el('option', null, fmt(id)); o.value = id; if (id === curVal) o.selected = true; sel.appendChild(o); }
  sel.addEventListener('change', () => onChange(sel.value));
  return sel;
}
function makeField(label, valText, child) {
  const field = el('div', 'uh-cc-field'), lbl = el('div', 'uh-cc-lbl');
  const valEl = valText !== null ? el('span', 'uh-cc-val', valText) : null;
  lbl.appendChild(el('span', null, label));
  if (valEl) lbl.appendChild(valEl);
  field.append(lbl, child);
  return { field, valEl };
}
function resolveVisual(vp, idx) {
  if (!vp) return null;
  if (idx === 0) return vp.playerVisual || null;
  const sq = vp.realSquad;
  if (!sq) return null;
  if (typeof sq.get === 'function') return sq.get(idx) || sq.get(String(idx)) || Array.from(sq.values())[idx - 1] || null;
  return Array.isArray(sq) ? (sq[idx - 1] || null) : (sq[idx] || sq[idx - 1] || null);
}
function setCamPose(vp, px, py, pz, tx, ty, tz) {
  if (!vp) return;
  if (typeof vp.setCameraPose === 'function') { vp.setCameraPose(px, py, pz, tx, ty, tz); return; }
  if (vp.camera?.position) vp.camera.position.set(px, py, pz);
  if (vp.controls?.target) { vp.controls.target.set(tx, ty, tz); vp.controls.update?.(); }
}
function setUnityCam(extra, on) {
  if (!extra) return;
  if (typeof extra.toggleUnityCam === 'function') extra.toggleUnityCam(on);
  else extra.unityCam?.setEnabled?.(on);
}
function tintMaterial(mat, skinHex, hairHex) {
  if (!mat?.color || typeof mat.color.setHex !== 'function') return;
  const ud = mat.userData || (mat.userData = {});
  if (!ud._ccSlot) {
    const nm = String(mat.name || '').toLowerCase();
    const curHex = typeof mat.color.getHex === 'function' ? mat.color.getHex() : -1;
    if (/skin|face|hand|head/.test(nm) || SKIN_HEXES.includes(curHex)) ud._ccSlot = 'skin';
    else if (/hair|brow|beard/.test(nm) || HAIR_HEXES.includes(curHex)) ud._ccSlot = 'hair';
  }
  if (ud._ccSlot === 'skin') mat.color.setHex(skinHex);
  else if (ud._ccSlot === 'hair') mat.color.setHex(hairHex);
}
function applyBodyTint(vis, skinTone, hairColor) {
  const host = vis && (vis.bodyPivot || vis.root);
  if (!host || typeof host.traverse !== 'function') return;
  const skinHex = SKIN_HEXES[skinTone] ?? SKIN_HEXES[0], hairHex = HAIR_HEXES[hairColor] ?? HAIR_HEXES[0];
  host.traverse(n => {
    if ((!n.isMesh && !n.isSkinnedMesh) || n.userData?.isGarment) return;
    for (const m of (Array.isArray(n.material) ? n.material : [n.material])) tintMaterial(m, skinHex, hairHex);
  });
}
function snapshotProfile(p) {
  return {
    slot: p.slot, name: p.name, sex: p.sex, role: p.role,
    heightDna: p.heightDna, heightScale: heightDnaToScale(p.heightDna), heightCm: heightDnaToCm(p.heightDna),
    upperWeight: p.upperWeight, lowerWeight: p.lowerWeight, skinTone: p.skinTone, hairColor: p.hairColor,
    dna: { height: p.heightDna, upperWeight: p.upperWeight, lowerWeight: p.lowerWeight },
    outfit: { ...p.outfit }
  };
}

export function createUnityCharacterCreator(vp, extra, audio) {
  ensureStyles();
  const profiles = DEFAULT_SQUAD.map(cloneProfile), rotatedPivots = new Set();
  let opened = false, activeSlot = 0, activeTab = 'identity', openOpts = null, savedCam = null, applyCount = 0, lastAppliedSlot = -1;

  const drawer = el('aside', 'uh-cc-drawer');
  drawer.hidden = true; drawer.setAttribute('role', 'dialog'); drawer.setAttribute('aria-label', 'Character Creator');
  const head = el('header', 'uh-cc-head'), headBtns = el('div', 'uh-cc-row');
  headBtns.append(mkBtn('uh-cc-btn', '↺', () => spinPreview(-0.55)), mkBtn('uh-cc-btn', '↻', () => spinPreview(0.55)), mkBtn('uh-cc-btn', 'CLOSE [ESC]', () => close()));
  head.append(el('div', 'uh-cc-title', 'CHARACTER CREATOR'), headBtns);
  const pillsBar = el('div', 'uh-cc-pills'), tabsBar = el('div', 'uh-cc-tabs');
  const noticeEl = el('div', 'uh-cc-notice'); noticeEl.hidden = true;
  const bodyEl = el('div', 'uh-cc-body'), foot = el('footer', 'uh-cc-foot'), footLeft = el('div', 'uh-cc-row');
  footLeft.append(mkBtn('uh-cc-btn', 'RANDOMIZE', () => randomize(activeSlot)), mkBtn('uh-cc-btn', 'RESET DEFAULT', () => resetSlot(activeSlot)));
  foot.append(footLeft, mkBtn('uh-cc-btn gold', 'CONFIRM & APPLY', () => confirmAndApply()));
  drawer.append(head, pillsBar, tabsBar, noticeEl, bodyEl, foot);
  if (typeof document !== 'undefined' && document.body) document.body.appendChild(drawer);

  const sfx = key => { if (audio && typeof audio.playBank === 'function') audio.playBank(key); };
  const setNotice = msg => { noticeEl.textContent = msg || ''; noticeEl.hidden = !msg; };

  function spinPreview(deltaRad) {
    const vis = resolveVisual(vp, activeSlot);
    if (!vis?.bodyPivot?.rotation) return;
    vis.bodyPivot.rotation.y = (vis.bodyPivot.rotation.y || 0) + deltaRad;
    rotatedPivots.add(vis.bodyPivot); sfx('ui.click');
  }
  function captureCamera() {
    if (savedCam || !vp?.camera?.position) return;
    const cp = vp.camera.position, ct = vp.controls?.target || cp, unityCamOn = Boolean(extra?.unityCam?.isEnabled?.());
    savedCam = { px: cp.x, py: cp.y, pz: cp.z, tx: ct.x, ty: ct.y, tz: ct.z, unityCamOn };
    if (unityCamOn) setUnityCam(extra, false);
  }
  function restoreCamera() {
    for (const piv of rotatedPivots) if (piv?.rotation) piv.rotation.y = 0;
    rotatedPivots.clear();
    if (!savedCam) return;
    const c = savedCam; savedCam = null;
    setCamPose(vp, c.px, c.py, c.pz, c.tx, c.ty, c.tz);
    if (c.unityCamOn) setUnityCam(extra, true);
  }
  function frameCharacter(idx) {
    if (!vp?.camera?.position) return;
    const vis = resolveVisual(vp, idx);
    const sqList = vp.squadStates ? (typeof vp.squadStates.values === 'function' ? Array.from(vp.squadStates.values()) : Object.values(vp.squadStates)) : [];
    const fallbackPos = idx === 0 ? vp.getPlayerPos?.() : (sqList[idx - 1] || vp.getPlayerPos?.());
    const vPos = vis?.root?.position;
    const pos = (idx === 0 && fallbackPos && Math.hypot(fallbackPos.x || 0, fallbackPos.z || 0) > 1)
      ? fallbackPos
      : ((vPos && Math.hypot(vPos.x || 0, vPos.z || 0) > 1) ? vPos : fallbackPos);
    if (!pos || Math.hypot(pos.x || 0, pos.z || 0) < 0.5) return;
    const yaw = (typeof pos.yaw === 'number' ? pos.yaw : (vis?.root?.rotation?.y || 0));
    const fx = Math.sin(yaw), fz = Math.cos(yaw), rx = Math.cos(yaw), rz = -Math.sin(yaw);
    const tx = pos.x - rx * 0.62, ty = (pos.y || 0) + 1.05, tz = pos.z - rz * 0.62;
    setCamPose(vp, tx + fx * 3.15, (pos.y || 0) + 1.42, tz + fz * 3.15, tx, ty, tz);
  }

  function applyToViewport(unitIdx = activeSlot) {
    const idx = clampSlot(unitIdx), p = profiles[idx], vis = resolveVisual(vp, idx);
    const heightScale = heightDnaToScale(p.heightDna);
    const scaleX = +(heightScale * (0.88 + (p.upperWeight * 0.65 + p.lowerWeight * 0.35) * 0.24)).toFixed(4);
    const scaleZ = +(heightScale * (0.90 + (p.upperWeight * 0.40 + p.lowerWeight * 0.60) * 0.20)).toFixed(4);
    const slotsMap = mkOutfit(p.outfit.Chest, p.outfit.Legs, p.outfit.Feet, p.outfit.Helmet || 'None', p.outfit.Hands || 'None', p.outfit.Cape || 'None');
    if (vis) {
      const target = vis.bodyPivot || vis.root;
      if (target?.scale) {
        if (typeof target.scale.set === 'function') target.scale.set(scaleX, heightScale, scaleZ);
        else { target.scale.x = scaleX; target.scale.y = heightScale; target.scale.z = scaleZ; }
      }
      applyBodyTint(vis, p.skinTone, p.hairColor);
      if (typeof vis.anim?.garmentCtrl?.applyOutfit === 'function') vis.anim.garmentCtrl.applyOutfit(slotsMap, p.sex);
      else vis.anim?.syncEquippedOutfit?.(slotsMap);
      vis.labelObj?.draw?.(p.name, p.role, '#f2b938');
      if (vis.root?.userData) vis.root.userData.characterProfile = snapshotProfile(p);
    }
    applyCount++; lastAppliedSlot = idx;
    return { applied: Boolean(vis), slot: idx, heightScale, scaleX, scaleZ, outfit: slotsMap };
  }

  function buildSlider(label, step, val, valText, onInput) {
    const inp = el('input', 'uh-cc-range');
    inp.type = 'range'; inp.min = '0'; inp.max = '1'; inp.step = String(step); inp.value = String(val);
    const { field, valEl } = makeField(label, valText, inp);
    inp.addEventListener('input', () => { valEl.textContent = onInput(Number(inp.value)); });
    return field;
  }
  function buildSwatches(label, hexes, curIdx, onPick) {
    const wrap = el('div', 'uh-cc-swatches');
    hexes.forEach((h, i) => {
      const b = mkBtn('uh-cc-swatch' + (i === curIdx ? ' active' : ''), '', () => onPick(i));
      b.style.background = hexCss(h); b.title = `${label} ${i + 1}`; wrap.appendChild(b);
    });
    return makeField(label, `#${curIdx + 1}`, wrap).field;
  }

  function renderIdentityTab(p) {
    const nameInp = el('input', 'uh-cc-input');
    nameInp.type = 'text'; nameInp.maxLength = 16; nameInp.value = p.name;
    nameInp.addEventListener('input', () => { p.name = nameInp.value; renderPills(); applyToViewport(activeSlot); });
    const sexRow = el('div', 'uh-cc-row');
    for (const sx of ['male', 'female']) {
      const b = mkBtn('uh-cc-btn' + (p.sex === sx ? ' active' : ''), sx.toUpperCase(), () => { p.sex = sx; sfx('ui.click'); applyToViewport(activeSlot); renderAll(); });
      b.style.flex = '1'; sexRow.appendChild(b);
    }
    const roleSel = mkSelect(ROLES, p.role, r => r, val => { p.role = val; sfx('ui.click'); applyToViewport(activeSlot); });
    const hFmt = () => `${heightDnaToCm(p.heightDna)} cm (DNA ${p.heightDna.toFixed(2)})`;
    bodyEl.append(
      makeField('SURVIVOR NAME', '3–16 chars', nameInp).field,
      makeField('SEX', null, sexRow).field,
      makeField('SQUAD ROLE', null, roleSel).field,
      buildSlider('HEIGHT', 0.01, heightDnaToSlider(p.heightDna), hFmt(), v => { p.heightDna = sliderToHeightDna(v); applyToViewport(activeSlot); return hFmt(); }),
      buildSlider('UPPER BUILD', 0.02, p.upperWeight, `${Math.round(p.upperWeight * 100)}%`, v => { p.upperWeight = clamp01(v); applyToViewport(activeSlot); return `${Math.round(p.upperWeight * 100)}%`; }),
      buildSlider('LOWER BUILD', 0.02, p.lowerWeight, `${Math.round(p.lowerWeight * 100)}%`, v => { p.lowerWeight = clamp01(v); applyToViewport(activeSlot); return `${Math.round(p.lowerWeight * 100)}%`; }),
      buildSwatches('SKIN TONE', SKIN_HEXES, p.skinTone, i => { p.skinTone = i; sfx('ui.click'); applyToViewport(activeSlot); renderAll(); }),
      buildSwatches('HAIR COLOR', HAIR_HEXES, p.hairColor, i => { p.hairColor = i; sfx('ui.click'); applyToViewport(activeSlot); renderAll(); })
    );
  }
  function renderWardrobeTab(p) {
    for (const [slotKey, label, items] of WARDROBE_SLOTS) {
      const cur = items.includes(p.outfit[slotKey]) ? p.outfit[slotKey] : items[0];
      const setItem = nextId => { p.outfit[slotKey] = nextId; sfx('ui.click'); applyToViewport(activeSlot); renderAll(); };
      const cycle = d => setItem(items[(items.indexOf(cur) + d + items.length) % items.length]);
      const row = el('div', 'uh-cc-ward-row');
      row.append(mkBtn('uh-cc-btn', '‹', () => cycle(-1)), mkSelect(items, cur, prettyId, setItem), mkBtn('uh-cc-btn', '›', () => cycle(1)));
      bodyEl.appendChild(makeField(label, `${items.indexOf(cur) + 1} / ${items.length}`, row).field);
    }
  }
  function renderPresetsTab() {
    const grid = el('div', 'uh-cc-presets');
    PRESETS.forEach((pr, idx) => {
      const card = mkBtn('uh-cc-preset', '', () => applyPreset(idx, activeSlot));
      card.append(el('span', 'uh-cc-preset-name', pr.name), el('span', 'uh-cc-preset-meta', `${pr.role} · ${prettyId(pr.outfit.Chest)}`));
      grid.appendChild(card);
    });
    bodyEl.appendChild(grid);
  }
  function renderPills() {
    clear(pillsBar);
    profiles.forEach((pr, idx) => {
      const label = (pr.name || DEFAULT_SQUAD[idx].name).trim() || DEFAULT_SQUAD[idx].name;
      pillsBar.appendChild(mkBtn('uh-cc-btn uh-cc-pill' + (idx === activeSlot ? ' active' : ''), label, () => {
        activeSlot = idx; sfx('ui.click'); setNotice(''); frameCharacter(idx); applyToViewport(idx); renderAll();
      }));
    });
  }
  function renderAll() {
    renderPills(); clear(tabsBar);
    for (const [id, title] of [['identity', 'IDENTITY & DNA'], ['wardrobe', 'WARDROBE (38 FITS)'], ['presets', 'PRESETS']]) {
      tabsBar.appendChild(mkBtn('uh-cc-tab' + (activeTab === id ? ' active' : ''), title, () => { activeTab = id; sfx('ui.click'); renderAll(); }));
    }
    clear(bodyEl);
    if (activeTab === 'wardrobe') renderWardrobeTab(profiles[activeSlot]);
    else if (activeTab === 'presets') renderPresetsTab();
    else renderIdentityTab(profiles[activeSlot]);
  }

  function applyPreset(presetRef, unitIdx = activeSlot) {
    const idx = clampSlot(unitIdx), key = String(presetRef ?? '').toLowerCase();
    const pr = typeof presetRef === 'number'
      ? PRESETS[Math.abs(Math.trunc(presetRef)) % PRESETS.length]
      : PRESETS.find(x => x.id === key || x.name.toLowerCase() === key) || PRESETS[0];
    const p = profiles[idx];
    Object.assign(p, { role: pr.role, heightDna: pr.heightDna, upperWeight: pr.upperWeight, lowerWeight: pr.lowerWeight, outfit: { ...pr.outfit } });
    sfx('ui.confirm'); setNotice(`Applied preset: ${pr.name}`); applyToViewport(idx);
    if (opened) renderAll();
    return snapshotProfile(p);
  }
  function randomize(unitIdx = activeSlot) {
    const idx = clampSlot(unitIdx), p = profiles[idx];
    p.sex = Math.random() < 0.5 ? 'male' : 'female'; p.role = pickRand(ROLES);
    p.heightDna = sliderToHeightDna(Math.random()); p.upperWeight = +Math.random().toFixed(2); p.lowerWeight = +Math.random().toFixed(2);
    p.skinTone = Math.floor(Math.random() * SKIN_HEXES.length); p.hairColor = Math.floor(Math.random() * HAIR_HEXES.length);
    for (const [slotKey, , items] of WARDROBE_SLOTS) p.outfit[slotKey] = pickRand(items);
    sfx('ui.confirm'); setNotice(`Randomized ${p.name} (${heightDnaToCm(p.heightDna)} cm).`); applyToViewport(idx);
    if (opened) renderAll();
    return snapshotProfile(p);
  }
  function resetSlot(unitIdx = activeSlot) {
    const idx = clampSlot(unitIdx); profiles[idx] = cloneProfile(DEFAULT_SQUAD[idx]);
    sfx('ui.click'); setNotice(`Reset ${profiles[idx].name} to default.`); applyToViewport(idx);
    if (opened) renderAll();
  }
  function confirmAndApply() {
    const p = profiles[activeSlot], clean = String(p.name || '').trim().slice(0, 16);
    p.name = clean.length >= 3 ? clean : DEFAULT_SQUAD[activeSlot].name;
    applyToViewport(activeSlot); extra?.unityHud?.renderAll?.(); sfx('ui.confirm');
    setNotice(`Saved ${p.name} (${p.role}, ${heightDnaToCm(p.heightDna)} cm).`);
    openOpts?.onConfirm?.(snapshotProfile(p)); renderPills();
  }
  function open(unitIdx = 0, opts = null) {
    activeSlot = clampSlot(unitIdx); openOpts = opts;
    if (!opened) captureCamera();
    opened = true; drawer.hidden = false; setNotice('');
    renderAll(); frameCharacter(activeSlot); applyToViewport(activeSlot); sfx('ui.click');
  }
  function close() {
    if (!opened) return;
    opened = false; drawer.hidden = true; restoreCamera(); openOpts?.onClose?.(); openOpts = null;
  }
  const onKeyDown = ev => { if (opened && ev.key === 'Escape') { ev.preventDefault(); close(); } };
  if (typeof window !== 'undefined' && window.addEventListener) window.addEventListener('keydown', onKeyDown);

  return {
    open, close, isOpen: () => opened, randomize, applyPreset, applyToViewport,
    getProfile: (unitIdx = activeSlot) => snapshotProfile(profiles[clampSlot(unitIdx)]),
    getAllProfiles: () => profiles.map(snapshotProfile),
    importProfiles: list => {
      if (!Array.isArray(list)) return;
      list.slice(0, profiles.length).forEach((raw, i) => {
        if (!raw) return;
        const p = profiles[i];
        if (raw.name) p.name = String(raw.name).slice(0, 16);
        if (raw.sex) p.sex = raw.sex === 'female' ? 'female' : 'male';
        if (raw.role) p.role = String(raw.role);
        if (typeof raw.heightDna === 'number') p.heightDna = Math.max(HEIGHT_DNA_MIN, Math.min(HEIGHT_DNA_MAX, raw.heightDna));
        if (raw.outfit && typeof raw.outfit === 'object') Object.assign(p.outfit, raw.outfit);
        applyToViewport(i);
      });
    },
    getStats: () => ({ open: opened, activeSlot, profileCount: profiles.length, presetCount: PRESETS.length, wardrobeFits: 38, applyCount, lastAppliedSlot, heightDnaRange: [HEIGHT_DNA_MIN, HEIGHT_DNA_MAX] }),
    dispose: () => { close(); if (typeof window !== 'undefined') window.removeEventListener?.('keydown', onKeyDown); drawer.parentNode?.removeChild(drawer); }
  };
}
