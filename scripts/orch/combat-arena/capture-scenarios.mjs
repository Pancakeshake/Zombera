/* capture-scenarios.mjs - Declarative clip-audit items and live combat scenario capture configs
   for capture-combat-arena.mjs (contact sheets 1..6 + synchronized PiP insets). */

export const MELEE_AUDIT_ITEMS = [
  { clip: 'UAL_Sword_Light_A', t: 0.45, weapon: 'Katana' },
  { clip: 'UAL_Sword_Heavy_A', t: 0.42, weapon: 'Katana', insetPreset: 'audit_heavy_katana_grip', insetLabel: 'Grip', insetCorner: 'tr', insetW: 166, insetH: 124 },
  { clip: 'KI_1H_Slash_R1', t: 0.27, weapon: 'Sword1H', insetPreset: 'audit_slash_blade', insetLabel: 'Blade Grip', insetCorner: 'tr', insetW: 166, insetH: 124 },
  { clip: 'KI_1H_Parry_Loop', t: 0.50, weapon: 'Sword1H' },
  { clip: 'KI_2H_Swing_1', t: 0.36, weapon: 'FireAxe2H' },
  { clip: 'KI_Pole_Attack_1', t: 0.20, weapon: 'Polearm', insetPreset: 'audit_polearm_grip', insetLabel: 'Grips', insetCorner: 'br', insetW: 184, insetH: 132 },
  { clip: 'KI_Shield_Block_Loop', t: 0.50, weapon: 'SwordAndShield', insetPreset: 'audit_shield_inner', insetLabel: 'Inner Grip' },
  { clip: 'KI_Knockdown_Fall', t: 0.65, weapon: 'Unarmed' },
];

export const RANGED_ZOMBIE_AUDIT_ITEMS = [
  { clip: 'KI_Bow_Hold', t: 0.50, weapon: 'Bow', insetPreset: 'audit_bow_grip', insetLabel: 'Grip', insetCorner: 'tr', insetW: 184, insetH: 128 },
  { clip: 'KI_Gun_Shoot', t: 0.45, weapon: 'Pistol', insetPreset: 'audit_pistol_grip', insetLabel: 'Grip', insetCorner: 'tl', insetW: 184, insetH: 132 },
  { clip: 'KI_Rifle_Shoot', t: 0.45, weapon: 'Rifle', insetPreset: 'audit_rifle_grip', insetLabel: 'Grip', insetW: 176, insetH: 132 },
  { clip: 'KI_AR_Shoot', t: 0.45, weapon: 'AssaultRifle', insetPreset: 'audit_ar_grip', insetLabel: 'Grip', insetCorner: 'tl', insetW: 192, insetH: 132 },
  { clip: 'KI_Grenade_Throw', t: 0.55, weapon: 'Grenade' },
  { clip: 'ZF_Attack_Combo_1', t: 0.45, weapon: 'ZombieClaw' },
  { clip: 'ZF_Attack_Lunge_1', t: 0.22, weapon: 'ZombieLunge' },
  { clip: 'ZF_Grab_Bite', t: 0.50, weapon: 'ZombieLunge', insetPreset: 'audit_grab_contact', insetLabel: 'Grab Contact', insetCorner: 'tl', insetW: 184, insetH: 132 },
];

export const LIVE_SCENARIO_CONFIGS = [
  {
    scenario: '1v1_katana_vs_zombie',
    camPreset: 'broadcast',
    debugOverlay: true,
    maxTicks: 180,
    targetEvents: ['TraceHit', 'StaggerLight', 'StaggerHeavy', 'Death'],
    fileName: '03-1v1-katana-vs-zombie.png',
    title: 'Sheet 3: 1v1 Katana vs Zombie (Traces + Capsules + Impact)',
    opts: {
      stepChunk: 1,
      postPivotFrames: 12,
      offsets: [-5, -1, 0, 1, 2, 4, 6, 9],
      releaseSyncInset: { preset: 'katana_approach_inset', label: 'Approach', corner: 'tr', w: 166, h: 124, hideFx: false, keepOffsets: [-1, 0] },
    },
  },
  {
    scenario: '1v1_2h_knockdown',
    camPreset: 'side',
    debugOverlay: true,
    maxTicks: 240,
    targetEvents: ['Knockdown'],
    fileName: '04-1v1-2h-knockdown.png',
    title: 'Sheet 4: 1v1 2H Heavy Knockdown vs Zombie (Impact -> Ground Landing)',
    opts: {
      stepChunk: 1,
      secondaryTargets: ['StaggerHeavy', 'TraceHit'],
      postPivotFrames: 36,
      offsets: [-6, -1, 0, 3, 12, 16, 19, 32],
      releaseSyncInset: { preset: 'sledge_top34_inset', label: 'Contact', corner: 'tl', w: 166, h: 124, keepOffsets: [-1, 0] },
      postPivotInsets: [
        { preset: 'sledge_floor_inset', label: 'Floor Contact', corner: 'tr', w: 168, h: 124, offsets: [16, 19], dynamicFloorContact: true },
      ],
    },
  },
  {
    scenario: '1v1_human_duel',
    camPreset: 'broadcast',
    debugOverlay: true,
    maxTicks: 360,
    targetEvents: ['Parried', 'Blocked'],
    fileName: '05-1v1-human-duel.png',
    title: 'Sheet 5: 1v1 Human Duel (Shield vs Polearm)',
    opts: {
      stepChunk: 1,
      secondaryTargets: ['GuardBroken', 'TraceHit'],
      postPivotFrames: 36,
      showDefenderPhase: true,
      dynamicDuelSequence: true,
      pivotInset: { preset: 'duel_block_inset', label: 'Block Contact', corner: 'tr', w: 172, h: 128, hideDebug: true, hideBlockLeaders: true },
      dynamicCounterInset: { preset: 'duel_counter_inset', label: 'Counter', corner: 'tr', cornersBySlot: ['tr', 'tl'], w: 164, h: 120 },
      offsets: [-1, 0, 3, 8, 12, 14, 20],
      resolveTitle: ev => ev === 'Parried'
        ? 'Sheet 5: 1v1 Human Duel (Shield vs Polearm — Parry & Riposte)'
        : (ev === 'Blocked' ? 'Sheet 5: 1v1 Human Duel (Shield vs Polearm — Shield Block & Counter)'
          : `Sheet 5: 1v1 Human Duel (Shield vs Polearm — ${ev || 'Guard'} Exchange)`),
    },
  },
  {
    scenario: 'combined_arms_choke',
    camPreset: 'choke',
    debugOverlay: true,
    maxTicks: 260,
    targetEvents: ['GrenadeBlast'],
    fileName: '06-combined-arms-choke.png',
    title: 'Sheet 6: Combined Arms Choke Defense (Melee Wall + Tracers + Grenade Blast)',
    opts: {
      stepChunk: 2,
      secondaryTargets: ['ProjectileHit'],
      postPivotFrames: 14,
      closeupEventKind: 'ProjectileHit',
      closeupCamPreset: 'choke_closeup',
      closeupInset: { preset: 'choke_proj_inset', label: 'Impact', corner: 'br', w: 166, h: 124, hideDebug: true, hideFx: false },
      traceHitInset: { preset: 'choke_hit_inset', label: 'Contact', corner: 'bl', w: 172, h: 128, hideDeathBadges: true, keepOffsets: [-1] },
      pivotInset: { preset: 'choke_blast_edge_inset', label: 'Edge Target', labelFromEdgeTarget: true, corner: 'tr', w: 172, h: 128 },
      postPivotInsets: [
        { preset: 'choke_blast_edge_inset', label: 'Edge Target', labelFromEdgeTarget: true, corner: 'tr', w: 172, h: 128, offsets: [10] },
        { preset: 'peak_drift_inset', labelFromPeak: true, corner: 'br', w: 196, h: 128, offsets: [5] },
      ],
      windupCamPreset: 'choke_windup',
      windupMinNorm: 0.40,
      pivotCamPreset: 'choke_blast',
      lastTileCamPreset: 'choke_kick',
      lastTileOffset: 12,
      lastTileHideDeathBadges: true,
      offsets: [-18, -12, -10, -1, 0, 5, 10, 12],
    },
  },
];
