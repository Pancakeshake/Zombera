// GodotFullBleedPanels.SquadDossier.cs — P5 full-bleed [F1] Operator Dossier:
// Live studio portrait header + 6-bar genetics chart, 2-column Vitals/6-Zone Limb Integrity
// & Combat Loadout/Mobility cards, realistic weight-band readout, bottom quick field actions,
// and per-survivor synced 15-skill progression bars seeded from GodotSurvivorDraft + SquadJobs.

using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels
    {
        private static readonly string[] LimbDisplayNames = { "HEAD", "TORSO", "L-ARM", "R-ARM", "L-LEG", "R-LEG" };
        private static readonly string[][] LimbLookupKeys =
        {
            new[] { "Head" }, new[] { "Torso", "Chest", "Body" }, new[] { "LeftArm", "LArm", "L_Arm" },
            new[] { "RightArm", "RArm", "R_Arm" }, new[] { "LeftLeg", "LLeg", "L_Leg" }, new[] { "RightLeg", "RLeg", "R_Leg" }
        };
        private static readonly string[] GeneticShortHints =
            { "+Melee/Str", "+Stealth/Agi", "+End/Farm", "+Med/Craft", "+Fire/Per", "+Cook/Mech" };
        private static readonly Color[] GeneticBarColors =
            { CT.CrimsonBright, CT.StaminaCol, CT.HpGood, new(0.62f, 0.50f, 0.92f), CT.AmberWarn, CT.ThirstCol };

        private GodotSurvivorDraft[] _cachedFallbackDrafts;
        private Func<int, GodotSurvivorDraft, Texture2D> _externalPortraitProvider;
        private readonly int[] _rosterPortHashes = { -1, -1, -1, -1 };

        private Label _dosNameLbl, _dosRolePill, _dosSquadMetaLbl, _dosCondPill, _dosActivityLbl;
        private readonly ProgressBar[] _genBars = new ProgressBar[6], _vitalBars = new ProgressBar[6], _skillBars = new ProgressBar[15];
        private readonly Label[] _genVals = new Label[6], _vitalVals = new Label[6], _limbStateLbls = new Label[6], _combatTileVals = new Label[4];
        private readonly Label[] _skillLvlLbls = new Label[15], _skillStarLbls = new Label[15];
        private readonly PanelContainer[] _limbCards = new PanelContainer[6];
        private Label _wepNameLbl, _wepTypeLbl, _wepAmmoLbl, _armorEncLbl, _vehMountLbl, _activeJobLbl, _skillsSummaryLbl;
        private ProgressBar _encBar, _jobProgBar;
        private StyleBoxFlat _barTrackStyle;

        public void SetSquadPortraitProvider(Func<int, GodotSurvivorDraft, Texture2D> provider)
        {
            _externalPortraitProvider = provider;
            Array.Fill(_rosterPortHashes, -1);
            if (_hdrTitle != null && _activeIndex == 0) RefreshSquad(null, _lastPlaytest);
        }

        private Texture2D ResolveDraftPortrait(int slotIdx, GodotSurvivorDraft draft) =>
            _externalPortraitProvider?.Invoke(slotIdx, draft) ?? ResolvePanelSquadPortrait(slotIdx, draft);

        private void SeedAllHouseholdDraftSkills()
        {
            var jobs = _liveHost?.SquadJobs;
            if (jobs == null) return;
            for (var i = 0; i < 4; i++) jobs.SeedMemberFromDraft($"squad_{i}", GetDraft(i));
        }

        private GodotSurvivorDraft BuildFallbackSquadDraft(int idx)
        {
            _cachedFallbackDrafts ??= new[]
            {
                MakeDefaultDraft("Alex Mercer", "Leader", false, "portrait_01.jpg", 0, 0, 0, 1,
                    new[] { 7, 7, 6, 6, 7, 6 }, new[] { 4, 4, 3, 3, 4, 5, 2, 2, 2, 3, 1, 1, 2, 1, 2 }, new[] { 1, 1, 0, 0, 1, 2, 0, 0, 0, 1, 0, 0, 0, 0, 1 }),
                MakeDefaultDraft("Elena Vance", "Medic", true, "portrait_02.jpg", 1, 1, 1, 0,
                    new[] { 4, 6, 5, 9, 7, 7 }, new[] { 2, 4, 3, 3, 2, 2, 3, 6, 3, 1, 3, 4, 1, 2, 1 }, new[] { 0, 1, 0, 0, 0, 0, 1, 2, 1, 0, 1, 1, 0, 0, 0 }),
                MakeDefaultDraft("Marcus Cole", "Engineer", false, "portrait_03.jpg", 2, 2, 2, 2,
                    new[] { 8, 5, 8, 8, 5, 6 }, new[] { 4, 2, 2, 4, 2, 3, 1, 1, 5, 5, 2, 2, 6, 5, 1 }, new[] { 1, 0, 0, 1, 0, 0, 0, 0, 1, 1, 0, 0, 2, 2, 0 }),
                MakeDefaultDraft("Maya Lin", "Scout", true, "portrait_04.jpg", 3, 0, 3, 1,
                    new[] { 5, 9, 7, 6, 9, 5 }, new[] { 2, 5, 5, 4, 4, 3, 6, 2, 2, 1, 2, 2, 2, 2, 4 }, new[] { 0, 1, 2, 1, 1, 0, 2, 0, 0, 0, 0, 0, 0, 0, 1 })
            };
            return _cachedFallbackDrafts[Math.Clamp(idx, 0, 3)];
        }

        private static GodotSurvivorDraft MakeDefaultDraft(string name, string role, bool female, string port, int j, int p, int h, int s, int[] attr, int[] lvls, int[] insp) =>
            new() { Name = name, Role = role, IsFemale = female, PortraitFile = port, JacketIdx = j, PantsIdx = p, HairTintIdx = h, SkinTintIdx = s, Attributes = attr, SkillLevels = lvls, SkillInspirations = insp };

        private Control BuildSquadView(Control p)
        {
            _barTrackStyle ??= CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 2, 0, 0);
            var row = MakeFullRow(p, 10);

            var rail = MakeCol(row, 230, "SQUAD ROSTER");
            for (var i = 0; i < 4; i++)
            {
                var idx = i; var d = GetDraft(i);
                var b = CT.MakeNavButton($"{d.Name}\n{d.Role.ToUpperInvariant()}", i == 0, ResolveDraftPortrait(i, d), 11);
                b.CustomMinimumSize = new Vector2(0, 52); b.ClipText = true;
                b.Pressed += () => { _selSquad = idx; RefreshStaticSelections(); };
                rail.AddChild(b); _squadBtns[i] = b;
            }
            rail.AddChild(CT.MakeHairline());
            rail.AddChild(CT.MakeLabel("SELECT OPERATOR FOR VITALS, LIMBS, LOADOUT & 15 SKILLS.", 10, CT.Muted));

            var mid = MakeCol(row, 0, "OPERATOR DOSSIER", true);
            BuildDossierHeaderCard(mid);
            BuildDossierMiddleGrid(mid);
            BuildDossierActionBar(mid);

            var right = MakeCol(row, 332, "LIVE SKILLS (15) & PASSIONS");
            BuildDossierSkillsColumn(right);
            return row;
        }

        private void BuildDossierHeaderCard(VBoxContainer mid)
        {
            var card = new PanelContainer();
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelBg, CT.Hairline, 1, 2, 10, 8, 3));
            mid.AddChild(card);

            var hbox = new HBoxContainer(); hbox.AddThemeConstantOverride("separation", 12); card.AddChild(hbox);
            var pFrame = new PanelContainer { CustomMinimumSize = new Vector2(148, 148) };
            pFrame.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.Crimson, 1, 2, 2, 2));
            _squadPort = new TextureRect { CustomMinimumSize = new Vector2(142, 142), ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered };
            pFrame.AddChild(_squadPort); hbox.AddChild(pFrame);

            var info = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; info.AddThemeConstantOverride("separation", 5); hbox.AddChild(info);
            var titleRow = new HBoxContainer(); titleRow.AddThemeConstantOverride("separation", 8); info.AddChild(titleRow);
            _dosNameLbl = CT.MakeLabel("ALEX MERCER", 18, CT.Bone); titleRow.AddChild(_dosNameLbl);
            _dosRolePill = MakeBadgePill("LEADER", CT.CrimsonFill, Colors.White); titleRow.AddChild(_dosRolePill);
            titleRow.AddChild(new Control { SizeFlagsHorizontal = SizeFlags.ExpandFill });
            _dosCondPill = MakeBadgePill("HEALTHY", CT.HpGood, Colors.White); titleRow.AddChild(_dosCondPill);

            var subRow = new HBoxContainer(); subRow.AddThemeConstantOverride("separation", 10); info.AddChild(subRow);
            _dosSquadMetaLbl = CT.MakeLabel("SQUAD ALPHA · SLOT 01/04", 11, CT.Muted); subRow.AddChild(_dosSquadMetaLbl);
            _dosActivityLbl = CT.MakeLabel("STATUS: STANDBY", 11, CT.AmberWarn, HorizontalAlignment.Right);
            _dosActivityLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill; subRow.AddChild(_dosActivityLbl);
            info.AddChild(CT.MakeHairline());

            var genGrid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            genGrid.AddThemeConstantOverride("h_separation", 10); genGrid.AddThemeConstantOverride("v_separation", 4); info.AddChild(genGrid);
            for (var i = 0; i < 6; i++)
            {
                var cell = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; cell.AddThemeConstantOverride("separation", 2);
                var top = new HBoxContainer();
                top.AddChild(CT.MakeLabel(GodotSurvivorDraft.GeneticNames[i], 10, GeneticBarColors[i]));
                var hint = CT.MakeLabel($" {GeneticShortHints[i]}", 9, CT.Muted); hint.ClipText = true; hint.SizeFlagsHorizontal = SizeFlags.ExpandFill; top.AddChild(hint);
                _genVals[i] = CT.MakeLabel("6/10", 10, CT.Bone, HorizontalAlignment.Right); top.AddChild(_genVals[i]);
                cell.AddChild(top);
                _genBars[i] = MakeMiniBar(10f, GeneticBarColors[i], 6); cell.AddChild(_genBars[i]);
                genGrid.AddChild(cell);
            }
        }

        private void BuildDossierMiddleGrid(VBoxContainer mid)
        {
            var split = new HBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            split.AddThemeConstantOverride("separation", 10); mid.AddChild(split);

            var vitCard = MakeSubCard(split, "VITALS & LIMB INTEGRITY");
            string[] vNames = { "HEALTH", "BLOOD VOLUME", "STAMINA", "HYDRATION", "NUTRITION & WEIGHT", "FATIGUE / REST" };
            Color[] vCols = { CT.HpGood, CT.CrimsonBright, CT.StaminaCol, CT.ThirstCol, CT.HungerCol, new(0.64f, 0.54f, 0.90f) };
            for (var i = 0; i < 6; i++)
            {
                var hdr = new HBoxContainer(); hdr.AddChild(CT.MakeLabel(vNames[i], 10, CT.Muted));
                _vitalVals[i] = CT.MakeLabel("100%", 10, CT.Bone, HorizontalAlignment.Right); _vitalVals[i].SizeFlagsHorizontal = SizeFlags.ExpandFill; hdr.AddChild(_vitalVals[i]);
                vitCard.AddChild(hdr); _vitalBars[i] = MakeMiniBar(100f, vCols[i], 8); vitCard.AddChild(_vitalBars[i]);
            }
            vitCard.AddChild(CT.MakeHairline());
            vitCard.AddChild(CT.MakeLabel("LIMB INTEGRITY (6 ZONES)", 10, CT.CrimsonBright));
            var limbGrid = new GridContainer { Columns = 3, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            limbGrid.AddThemeConstantOverride("h_separation", 6); limbGrid.AddThemeConstantOverride("v_separation", 6); vitCard.AddChild(limbGrid);
            for (var i = 0; i < 6; i++)
            {
                var box = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                box.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.HpGood, 1, 2, 6, 4));
                var vb = new VBoxContainer(); vb.AddThemeConstantOverride("separation", 1); box.AddChild(vb);
                vb.AddChild(CT.MakeLabel(LimbDisplayNames[i], 9, CT.Muted, HorizontalAlignment.Center));
                _limbStateLbls[i] = CT.MakeLabel("INTACT", 10, CT.HpGood, HorizontalAlignment.Center); vb.AddChild(_limbStateLbls[i]);
                limbGrid.AddChild(box); _limbCards[i] = box;
            }

            var cbtCard = MakeSubCard(split, "COMBAT LOADOUT & MOBILITY");
            var wepBox = new PanelContainer(); wepBox.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.Crimson, 1, 2, 8, 6, 3));
            var wepCol = new VBoxContainer(); wepCol.AddThemeConstantOverride("separation", 2); wepBox.AddChild(wepCol);
            var wepTop = new HBoxContainer();
            _wepNameLbl = CT.MakeLabel("UNARMED", 14, CT.Bone); _wepNameLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill; wepTop.AddChild(_wepNameLbl);
            _wepTypeLbl = CT.MakeLabel("MELEE", 10, CT.CrimsonBright, HorizontalAlignment.Right); wepTop.AddChild(_wepTypeLbl);
            wepCol.AddChild(wepTop);
            _wepAmmoLbl = CT.MakeLabel("MELEE READY · STANCE: UPRIGHT", 11, CT.Muted); wepCol.AddChild(_wepAmmoLbl);
            cbtCard.AddChild(wepBox);

            var encRow = new HBoxContainer(); encRow.AddChild(CT.MakeLabel("ARMOR & ENCUMBRANCE", 10, CT.Muted));
            _armorEncLbl = CT.MakeLabel("0.0/25 kg · ARM 0", 10, CT.Bone, HorizontalAlignment.Right); _armorEncLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill; encRow.AddChild(_armorEncLbl);
            cbtCard.AddChild(encRow); _encBar = MakeMiniBar(100f, CT.AmberWarn, 8); cbtCard.AddChild(_encBar);

            var metricGrid = new GridContainer { Columns = 2, SizeFlagsHorizontal = SizeFlags.ExpandFill };
            metricGrid.AddThemeConstantOverride("h_separation", 6); metricGrid.AddThemeConstantOverride("v_separation", 6); cbtCard.AddChild(metricGrid);
            string[] mTitles = { "CONFIRMED KILLS", "COMBAT RATING", "MOVE SPEED", "MANIPULATION" };
            for (var i = 0; i < 4; i++)
            {
                var tile = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                tile.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 2, 8, 5));
                var tv = new VBoxContainer(); tv.AddThemeConstantOverride("separation", 1); tile.AddChild(tv);
                tv.AddChild(CT.MakeLabel(mTitles[i], 9, CT.Muted)); _combatTileVals[i] = CT.MakeLabel("0", 13, CT.Bone); tv.AddChild(_combatTileVals[i]);
                metricGrid.AddChild(tile);
            }
            cbtCard.AddChild(CT.MakeHairline());
            _vehMountLbl = CT.MakeLabel("VEHICLE / MOUNT: On Foot · No Mount", 11, CT.Bone); _vehMountLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart; cbtCard.AddChild(_vehMountLbl);
            _activeJobLbl = CT.MakeLabel("ASSIGNED JOB: Standby · SHIFT: WORK", 10, CT.AmberWarn); cbtCard.AddChild(_activeJobLbl);
            _jobProgBar = MakeMiniBar(100f, CT.CrimsonBright, 6); cbtCard.AddChild(_jobProgBar);
        }

        private void BuildDossierActionBar(VBoxContainer mid)
        {
            var bar = new HBoxContainer(); bar.AddThemeConstantOverride("separation", 6); mid.AddChild(bar);
            AddCompactAction(bar, "BANDAGE", () => EmitAction("health.heal|bandage"), true);
            AddCompactAction(bar, "SPLINT", () => EmitAction("health.heal|splint"), false);
            AddCompactAction(bar, "RELOAD", () => EmitAction("combat.reload"), false);
            AddCompactAction(bar, "VEHICLE", () => EmitAction("vehicle.enter"), false);
            AddCompactAction(bar, "EQUIP WEP", () => EmitAction("equip_weapon"), false);
            AddCompactAction(bar, "FORMATION", () => EmitAction("squad_order_formation"), false);
            AddCompactAction(bar, "SAVE/LOAD", () => EmitAction("save_and_reload"), false);
        }

        private void BuildDossierSkillsColumn(VBoxContainer right)
        {
            _skillsSummaryLbl = CT.MakeLabel("PASSIONS: ● 1.5x  ●● 2.25x XP", 10, CT.Muted); right.AddChild(_skillsSummaryLbl);
            var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, SizeFlagsVertical = SizeFlags.ExpandFill }; right.AddChild(scroll);
            var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; list.AddThemeConstantOverride("separation", 4); scroll.AddChild(list);

            var names = GodotSurvivorDraft.AllSkillNames;
            for (var i = 0; i < 15 && i < names.Length; i++)
            {
                var row = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill }; row.AddThemeConstantOverride("separation", 2);
                var top = new HBoxContainer(); top.AddThemeConstantOverride("separation", 4);
                var nm = CT.MakeLabel(names[i], 11, CT.Bone); nm.SizeFlagsHorizontal = SizeFlags.ExpandFill; top.AddChild(nm);
                _skillStarLbls[i] = CT.MakeLabel("", 10, CT.AmberWarn, HorizontalAlignment.Right); top.AddChild(_skillStarLbls[i]);
                _skillLvlLbls[i] = CT.MakeLabel("Lv 1", 11, CT.Bone, HorizontalAlignment.Right); _skillLvlLbls[i].CustomMinimumSize = new Vector2(88, 0); top.AddChild(_skillLvlLbls[i]);
                row.AddChild(top); _skillBars[i] = MakeMiniBar(100f, CT.Crimson, 5); row.AddChild(_skillBars[i]);
                list.AddChild(row);
            }
        }

        private void RefreshSquad(GameSimFrame frame, PlaytestStateSnapshot pt)
        {
            SeedAllHouseholdDraftSkills();
            for (var i = 0; i < 4; i++) RefreshRosterSlotButton(i);
            var d = GetDraft(_selSquad);
            if (_squadPort != null) _squadPort.Texture = ResolveDraftPortrait(_selSquad, d);
            RefreshDossierHeader(d, frame, pt);
            RefreshDossierVitalsAndLimbs(pt);
            RefreshDossierCombatAndJob(d, pt);
            RefreshDossierSkills(d, pt?.Combat);
        }

        private void RefreshRosterSlotButton(int i)
        {
            var btn = _squadBtns[i];
            if (btn == null) return;
            var d = GetDraft(i);
            var txt = $"{d.Name}\n{d.Role.ToUpperInvariant()}";
            if (btn.Text != txt) btn.Text = txt;
            var h = GodotCrimsonUiController.ComputeDraftAppearanceHash(d, i) ^ (_liveHost?.ArtAndPortraits != null ? 0x55AA : 0);
            if (_rosterPortHashes[i] == h && btn.Icon != null) return;
            var tex = ResolveDraftPortrait(i, d);
            if (tex != null) { btn.Icon = tex; btn.ExpandIcon = true; _rosterPortHashes[i] = h; }
        }

        private void RefreshDossierHeader(GodotSurvivorDraft d, GameSimFrame frame, PlaytestStateSnapshot pt)
        {
            if (_dosNameLbl == null) return;
            _dosNameLbl.Text = d.Name.ToUpperInvariant(); _dosRolePill.Text = d.Role.ToUpperInvariant();
            _dosSquadMetaLbl.Text = $"SQUAD ALPHA  ·  SLOT {_selSquad + 1:D2}/{Math.Max(frame?.Squad?.Count ?? 4, 1):D2}  ·  {(d.IsFemale ? "FEMALE" : "MALE")}";
            var hState = pt?.Health?.HealthState ?? "Healthy";
            var bleeding = (pt?.Health?.BleedRate ?? 0f) > 0.05f;
            var condText = bleeding ? "BLEEDING" : hState.ToUpperInvariant();
            var condCol = bleeding || condText.Contains("CRIT") || condText.Contains("INFECT") ? CT.Crimson : (condText.Contains("INJ") || condText.Contains("WOUND") ? CT.AmberWarn : CT.HpGood);
            _dosCondPill.Text = condText;
            _dosCondPill.AddThemeStyleboxOverride("normal", CT.MakeBox(condCol, condCol, 0, 2, 8, 2));
            _dosActivityLbl.Text = $"ACTIVITY: {(pt?.Needs?.Activity ?? "Idle").ToUpperInvariant()}";

            for (var i = 0; i < 6; i++)
            {
                var v = d.Attributes != null && i < d.Attributes.Length ? Math.Clamp(d.Attributes[i], 1, 10) : 5;
                if (_genBars[i] != null) _genBars[i].Value = v;
                if (_genVals[i] != null) _genVals[i].Text = $"{v}/10";
            }
        }

        private void RefreshDossierVitalsAndLimbs(PlaytestStateSnapshot pt)
        {
            if (_vitalBars[0] == null) return;
            var h = pt?.Health; var n = pt?.Needs; var c = pt?.Combat;
            var hp = h?.Hp ?? 100f; var maxHp = MathF.Max(1f, h?.MaxHp ?? 100f);
            var bloodPct = Math.Clamp(100f - (h?.BloodLost ?? 0f), 0f, 100f);
            var sta = Math.Clamp(c?.Stamina ?? 100f, 0f, 100f);
            var hyd = Math.Clamp((n?.Hydration ?? 0.92f) * 100f, 0f, 100f);
            var kcal = n?.FedKcal ?? 1600f; var bodyKg = n?.BodyKg ?? 75f;
            var fatPct = Math.Clamp((n?.Fatigue ?? 0.08f) * 100f, 0f, 100f);

            SetVital(0, (hp / maxHp) * 100f, $"{hp:F0} / {maxHp:F0} HP");
            SetVital(1, bloodPct, $"{bloodPct:F0}% · Bleed {h?.BleedRate ?? 0f:F2}/s");
            SetVital(2, sta, $"{sta:F0}%");
            SetVital(3, hyd, $"{hyd:F0}%");
            SetVital(4, Math.Clamp(kcal / 24f, 0f, 100f), $"{kcal:F0} kcal · {bodyKg:F1} kg ({ResolveRealisticWeightBand(bodyKg)})");
            SetVital(5, 100f - fatPct, $"{fatPct:F0}% Fatigue · {n?.Activity ?? "Idle"}");
            for (var i = 0; i < 6; i++) UpdateLimbZoneCard(i, h);
        }

        private void UpdateLimbZoneCard(int i, PlaytestHealthSnapshot h)
        {
            if (_limbCards[i] == null || _limbStateLbls[i] == null) return;
            var state = "INTACT"; var col = CT.HpGood;
            var keys = LimbLookupKeys[i];
            if (ContainsAnyKey(h?.CrippledLimbs, keys)) { state = "CRIPPLED"; col = CT.CrimsonBright; }
            else if (ContainsAnyKey(h?.SplintedLimbs, keys)) { state = "SPLINTED"; col = CT.StaminaCol; }
            else if (HasLimbWound(h?.LimbWounds, keys, out var dmg)) { state = $"WOUND {(dmg * 100f):F0}%"; col = CT.AmberWarn; }
            _limbStateLbls[i].Text = state;
            _limbStateLbls[i].AddThemeColorOverride("font_color", col);
            _limbCards[i].AddThemeStyleboxOverride("panel", CT.MakeBox(CT.Obsidian, col, 1, 2, 6, 4));
        }

        private void RefreshDossierCombatAndJob(GodotSurvivorDraft d, PlaytestStateSnapshot pt)
        {
            if (_wepNameLbl == null) return;
            var c = pt?.Combat; var h = pt?.Health; var inv = pt?.Inventory; var m = pt?.WorldMeta;
            _wepNameLbl.Text = (string.IsNullOrWhiteSpace(c?.EquippedWeaponName) ? "Unarmed" : c.EquippedWeaponName).ToUpperInvariant();
            _wepTypeLbl.Text = c != null && !c.IsMelee ? "FIREARM" : "MELEE";
            var ammo = c != null && !c.IsMelee ? $"MAG {c.MagRounds}/{c.MagCapacity} · RES {c.ReserveRounds}" : "MELEE READY";
            _wepAmmoLbl.Text = $"{ammo}  ·  STANCE: {(c?.Stance ?? "Upright").ToUpperInvariant()}";

            var used = inv?.UsedWeightKg ?? 0f; var lim = MathF.Max(1f, inv?.LimitWeightKg ?? 25f);
            _armorEncLbl.Text = $"{used:F1}/{lim:F0} kg ({inv?.CarryBand ?? "Light"}) · ARM {inv?.ArmorRating ?? 0f:F0}";
            _encBar.Value = Math.Clamp((used / lim) * 100f, 0f, 100f);

            _combatTileVals[0].Text = (c?.Kills ?? 0).ToString();
            _combatTileVals[1].Text = $"{ComputeCombatRating(d, inv?.ArmorRating ?? 0f)} / 100";
            _combatTileVals[2].Text = $"{h?.MoveMultiplier ?? 1f:F2}x";
            _combatTileVals[3].Text = $"{h?.ManipulationMultiplier ?? 1f:F2}x";
            _vehMountLbl.Text = m != null && m.InVehicle
                ? $"VEHICLE: {m.VehicleSummary} (HP {m.VehicleHp:F0}/{m.VehicleMaxHp:F0}, ARM Lv {m.VehicleArmourLevel})"
                : (m != null && m.MountedHorse ? $"MOUNT: {m.RidingSummary}" : $"VEHICLE / MOUNT: {(string.IsNullOrWhiteSpace(m?.VehicleSummary) ? "On Foot" : m.VehicleSummary)} · {(string.IsNullOrWhiteSpace(m?.RidingSummary) ? "No Mount" : m.RidingSummary)}");

            var jobs = _liveHost?.SquadJobs; var uid = $"squad_{Math.Clamp(_selSquad, 0, 3)}";
            var active = jobs?.GetActiveJob(uid); var prog = jobs != null ? jobs.GetActiveJobProgress01(uid) * 100f : 0f;
            string[] shiftNames = { "ANY", "WORK", "FREE", "SLEEP" };
            var shiftTag = shiftNames[Math.Clamp(_shifts[Math.Clamp(DateTime.Now.Hour, 0, 23)], 0, 3)];
            _activeJobLbl.Text = active.HasValue ? $"JOB: {active.Value.ToString().ToUpperInvariant()} ({prog:F0}%) · SHIFT: {shiftTag}" : $"JOB: STANDBY · SHIFT: {shiftTag}";
            _jobProgBar.Value = prog;
        }

        private void RefreshDossierSkills(GodotSurvivorDraft d, PlaytestCombatSnapshot c)
        {
            if (_skillLvlLbls[0] == null) return;
            var jobs = _liveHost?.SquadJobs; var uid = $"squad_{Math.Clamp(_selSquad, 0, 3)}";
            var totalLevels = 0;
            for (var i = 0; i < 15; i++)
            {
                int lvl; float xp; float prog; int insp;
                if (jobs != null) jobs.GetMemberSkillReadout(uid, i, out lvl, out xp, out prog, out insp);
                else
                {
                    lvl = d.SkillLevels != null && i < d.SkillLevels.Length ? Math.Clamp(d.SkillLevels[i], 1, 20) : 1;
                    insp = d.SkillInspirations != null && i < d.SkillInspirations.Length ? Math.Clamp(d.SkillInspirations[i], 0, 2) : 0;
                    xp = 0f; prog = 0f;
                }
                if (_selSquad == 0 && c?.SkillXp != null && c.SkillXp.TryGetValue(GodotSurvivorDraft.AllSkillNames[i], out var cXp) && cXp > 0.5f)
                {
                    xp += cXp; var tot = SquadJobsCatalog.CumulativeXpForLevel(lvl) + cXp;
                    lvl = SquadJobsCatalog.LevelForXp(tot);
                    var curF = SquadJobsCatalog.CumulativeXpForLevel(lvl); var nextF = SquadJobsCatalog.CumulativeXpForLevel(lvl + 1);
                    prog = nextF > curF ? Math.Clamp((tot - curF) / (nextF - curF), 0f, 1f) : 1f;
                }
                totalLevels += lvl;
                _skillLvlLbls[i].Text = xp >= 1f ? $"Lv {lvl} (+{xp:F0} XP)" : $"Lv {lvl}";
                _skillStarLbls[i].Text = insp >= 2 ? "●● 2.25x" : (insp == 1 ? "● 1.5x" : "");
                _skillStarLbls[i].AddThemeColorOverride("font_color", insp >= 2 ? CT.CrimsonBright : CT.AmberWarn);
                _skillBars[i].Value = Math.Clamp(prog * 100f + (lvl > 1 && prog < 0.01f ? 6f : 0f), 0f, 100f);
            }
            if (_skillsSummaryLbl != null) _skillsSummaryLbl.Text = $"TOTAL MASTERY: {totalLevels} LVLS  ·  ● 1.5x  ●● 2.25x XP";
        }

        private void SetVital(int i, float pct, string label) { _vitalBars[i].Value = Math.Clamp(pct, 0f, 100f); _vitalVals[i].Text = label; }

        private static string ResolveRealisticWeightBand(float kg) =>
            kg < 54f ? "Starving" : (kg < 62f ? "Underweight" : (kg < 66f ? "Thin" : (kg <= 84f ? "Normal" : (kg <= 96f ? "Overweight" : "Obese"))));

        private static int ComputeCombatRating(GodotSurvivorDraft d, float armor)
        {
            var fire = d.SkillLevels != null && d.SkillLevels.Length > 4 ? d.SkillLevels[4] : 2;
            var melee = d.SkillLevels != null && d.SkillLevels.Length > 5 ? d.SkillLevels[5] : 2;
            var str = d.Attributes != null && d.Attributes.Length > 0 ? d.Attributes[0] : 5;
            return Math.Clamp(fire * 7 + melee * 7 + str * 3 + (int)(armor * 0.6f), 10, 100);
        }

        private static bool ContainsAnyKey(List<string> list, string[] keys)
        {
            if (list == null || list.Count == 0) return false;
            for (var i = 0; i < list.Count; i++)
                for (var k = 0; k < keys.Length; k++)
                    if (list[i].Equals(keys[k], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool HasLimbWound(Dictionary<string, float> wounds, string[] keys, out float maxDmg)
        {
            maxDmg = 0f;
            if (wounds == null || wounds.Count == 0) return false;
            foreach (var kv in wounds)
                for (var k = 0; k < keys.Length; k++)
                    if (kv.Key.Equals(keys[k], StringComparison.OrdinalIgnoreCase) && kv.Value > maxDmg) maxDmg = kv.Value;
            return maxDmg > 0.01f;
        }

        private ProgressBar MakeMiniBar(float maxVal, Color fillCol, int heightPx)
        {
            var b = new ProgressBar { MinValue = 0f, MaxValue = maxVal, Value = 0f, ShowPercentage = false, CustomMinimumSize = new Vector2(0, heightPx) };
            b.AddThemeStyleboxOverride("background", _barTrackStyle); b.AddThemeStyleboxOverride("fill", CT.MakeBox(fillCol, fillCol, 0, 2, 0, 0));
            return b;
        }

        private static VBoxContainer MakeSubCard(HBoxContainer parent, string title)
        {
            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", CT.MakeBox(CT.PanelBg, CT.Hairline, 1, 2, 10, 8)); parent.AddChild(card);
            var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill, SizeFlagsVertical = SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 5); card.AddChild(col);
            col.AddChild(CT.MakeLabel(title, 11, CT.CrimsonBright)); col.AddChild(CT.MakeHairline());
            return col;
        }

        private static Label MakeBadgePill(string text, Color bg, Color fg)
        {
            var l = CT.MakeLabel(text, 10, fg, HorizontalAlignment.Center);
            l.AddThemeStyleboxOverride("normal", CT.MakeBox(bg, bg, 0, 2, 8, 2)); return l;
        }

        private static void AddCompactAction(HBoxContainer bar, string text, Action onClick, bool primary)
        {
            var b = CT.MakeCompactButton(text, primary, 10, 28);
            b.SizeFlagsHorizontal = SizeFlags.ExpandFill; b.ClipText = true; b.Pressed += onClick; bar.AddChild(b);
        }
    }
}
