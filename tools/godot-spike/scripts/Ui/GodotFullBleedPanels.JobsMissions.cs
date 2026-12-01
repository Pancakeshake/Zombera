// GodotFullBleedPanels.JobsMissions.cs — Lane A7 live wiring for:
// (1) [F1] 3D SubViewport Portrait Studio integration,
// (2) [F4] 128x128 Fog-of-War toggle & exploration readout,
// (3) [F7] G45 SquadJobs priority sync + Kenshi Lv 1-100 progress bars & perk badges,
// (4) [F5] G46 Multi-stage Contracts tracker, G30 Waypoint plot & stealth takedown/pickpocket HUD.

using System;
using System.Text;
using Godot;
using Zombera.GodotSpike.Missions;
using ZomberaOrchHub.WorldSim;
using ZomberaOrchHub.WorldSim.Playtest;
using CT = Zombera.GodotSpike.GodotCrimsonTheme;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotFullBleedPanels
    {
        private static readonly SquadSkill[] FeaturedKenshiSkills =
        {
            SquadSkill.Athletics, SquadSkill.Firearms, SquadSkill.Medical, SquadSkill.Mechanics,
            SquadSkill.Farming, SquadSkill.Crafting, SquadSkill.Scavenging, SquadSkill.Stealth
        };

        private static readonly SquadJobType?[] JobColToG45 =
        {
            SquadJobType.GuardGate,       // 0 Guard
            SquadJobType.HealWounded,     // 1 Medic
            SquadJobType.ChopWood,        // 2 Build / Timber
            SquadJobType.CraftAmmo,       // 3 Craft
            SquadJobType.HaulLoot,        // 4 Loot
            SquadJobType.FarmCrops,       // 5 Farm
            SquadJobType.FarmCrops,       // 6 Cook
            SquadJobType.RefuelGenerator, // 7 Repair / Gen
            SquadJobType.HaulLoot,        // 8 Haul
            SquadJobType.GuardGate        // 9 Scout
        };

        private Button _fogToggleBtn;
        private Button _contractAcceptBtn, _contractPlotBtn;
        private ProgressBar _contractStageBar;
        private Label _stealthFeedbackLbl;

        private readonly ProgressBar[] _jobSkillBars = new ProgressBar[8];
        private readonly Label[] _jobSkillValLbls = new Label[8];
        private Label _jobPerksLbl, _jobActiveTaskLbl;
        private int _selJobMember;

        private void BuildFogOfWarToggle(HBoxContainer mapToolbar)
        {
            _fogToggleBtn = CT.MakeCompactButton("FOG OF WAR", false, 11, 26);
            _fogToggleBtn.Pressed += () =>
            {
                if (_seedMap == null) return;
                _seedMap.FogOfWarEnabled = !_seedMap.FogOfWarEnabled;
                CT.ApplyButtonTheme(_fogToggleBtn, _seedMap.FogOfWarEnabled, 11, 8, 2);
                StatusToastRequested?.Invoke($"[F4] Fog-of-War overlay {(_seedMap.FogOfWarEnabled ? "ON" : "OFF")}");
            };
            mapToolbar.AddChild(_fogToggleBtn);
        }

        private void AppendFogOfWarIntel(StringBuilder sb)
        {
            var fog = _liveHost?.FogOfWar;
            if (fog == null) return;
            var state = _seedMap is { FogOfWarEnabled: true } ? "ON" : "OFF";
            sb.AppendLine($"FOG-OF-WAR ({state}): {fog.DiscoveredPercent:F1}% explored ({fog.DiscoveredCells}/{fog.TotalCells} cells)");
        }

        private Texture2D ResolvePanelSquadPortrait(int slotIdx, GodotSurvivorDraft draft)
        {
            var art = _liveHost?.ArtAndPortraits;
            if (art != null)
            {
                var hash = GodotCrimsonUiController.ComputeDraftAppearanceHash(draft, slotIdx);
                var live3D = art.GetPortrait(_liveHost, $"squad_{slotIdx}", hash);
                if (live3D != null) return live3D;
            }
            return LoadPort(draft?.PortraitFile ?? $"portrait_0{Math.Clamp(slotIdx, 0, 3) + 1}.jpg");
        }

        // ---- [F7] Kenshi Lv 1-100 Skill Progress Bars, Perk Badges & G45 Live Priority Sync ----

        private void BuildJobsSkillsAndPerksStrip(VBoxContainer parent)
        {
            var panel = MakeCol(parent, 0, "KENSHI SKILLS (LV 1-100) & UNLOCKED PERKS");
            var topRow = new HBoxContainer();
            topRow.AddThemeConstantOverride("separation", 6);
            for (var i = 0; i < 4; i++)
            {
                var idx = i;
                var d = GetDraft(i);
                var b = CT.MakeCompactButton(d.Name, i == 0, 10, 24);
                b.Pressed += () => { _selJobMember = idx; RefreshJobsSkillsAndPerks(); };
                topRow.AddChild(b);
            }
            _jobActiveTaskLbl = CT.MakeLabel("ACTIVE JOB: Standby", 11, CT.CrimsonBright, HorizontalAlignment.Right);
            _jobActiveTaskLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            topRow.AddChild(_jobActiveTaskLbl);
            panel.AddChild(topRow);

            var grid = new GridContainer { Columns = 4 };
            grid.AddThemeConstantOverride("h_separation", 10);
            grid.AddThemeConstantOverride("v_separation", 4);
            panel.AddChild(grid);

            var trackBox = CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 2, 0, 0);
            var fillBox = CT.MakeBox(CT.Crimson, CT.CrimsonBright, 0, 2, 0, 0);
            for (var i = 0; i < FeaturedKenshiSkills.Length; i++)
            {
                var cell = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                cell.AddThemeConstantOverride("separation", 2);
                var lblRow = new HBoxContainer();
                lblRow.AddChild(CT.MakeLabel(FeaturedKenshiSkills[i].ToString().ToUpperInvariant(), 10, CT.Muted));
                var valLbl = CT.MakeLabel("Lv 1", 10, CT.Bone, HorizontalAlignment.Right);
                valLbl.SizeFlagsHorizontal = SizeFlags.ExpandFill;
                lblRow.AddChild(valLbl);
                cell.AddChild(lblRow);

                var bar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 10, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 8) };
                bar.AddThemeStyleboxOverride("background", trackBox);
                bar.AddThemeStyleboxOverride("fill", fillBox);
                cell.AddChild(bar);
                grid.AddChild(cell);
                _jobSkillBars[i] = bar;
                _jobSkillValLbls[i] = valLbl;
            }

            _jobPerksLbl = CT.MakeLabel("PERKS (Lv 20+): None unlocked yet", 11, CT.AmberWarn);
            panel.AddChild(_jobPerksLbl);
        }

        private void SyncJobPriorityToG45(int rowIdx, int colIdx, int priority)
        {
            var jobs = _liveHost?.SquadJobs;
            if (jobs == null || colIdx < 0 || colIdx >= JobColToG45.Length) return;
            var g45Job = JobColToG45[colIdx];
            if (!g45Job.HasValue) return;
            var unitId = $"squad_{Math.Clamp(rowIdx, 0, 3)}";
            jobs.AddMember(unitId);
            jobs.SetPriority(unitId, g45Job.Value, Math.Clamp(priority, 1, 4));
            RefreshJobsSkillsAndPerks();
        }

        private void RefreshJobsSkillsAndPerks()
        {
            var jobs = _liveHost?.SquadJobs;
            var unitId = $"squad_{Math.Clamp(_selJobMember, 0, 3)}";
            if (_jobActiveTaskLbl != null)
            {
                var active = jobs?.GetActiveJob(unitId);
                var pct = jobs != null ? Mathf.RoundToInt(jobs.GetActiveJobProgress01(unitId) * 100f) : 0;
                _jobActiveTaskLbl.Text = active.HasValue
                    ? $"ACTIVE: {active.Value.ToString().ToUpperInvariant()} ({pct}%) · COMPLETED {jobs.CompletedJobs}"
                    : $"ACTIVE: STANDBY · COMPLETED {jobs?.CompletedJobs ?? 0}";
            }

            for (var i = 0; i < FeaturedKenshiSkills.Length; i++)
            {
                var skill = FeaturedKenshiSkills[i];
                var lvl = jobs?.Level(unitId, skill) ?? 1;
                var prog = jobs?.GetSkillLevelProgress01(unitId, skill) ?? 0f;
                if (_jobSkillValLbls[i] != null) _jobSkillValLbls[i].Text = $"Lv {lvl}";
                if (_jobSkillBars[i] != null) _jobSkillBars[i].Value = prog * 100f;
            }

            if (_jobPerksLbl == null) return;
            var perks = jobs?.Perks(unitId);
            if (perks == null || perks.Count == 0)
            {
                _jobPerksLbl.Text = "PERK BADGES (Unlock @ Lv 20): [PARKOUR] [FIELD MEDIC] [MASTER MECHANIC] [DEADEYE] [GHOST]";
                return;
            }
            _sb.Clear();
            _sb.Append("UNLOCKED PERKS: ");
            foreach (var pk in perks) _sb.Append('[').Append(pk.ToString().ToUpperInvariant()).Append("] ");
            _jobPerksLbl.Text = _sb.ToString();
        }

        // ---- [F5] Multi-Stage Contracts Tracker + G30 Waypoint Sync & Stealth Feedback ----

        private void BuildContractsActionControls(VBoxContainer opCol)
        {
            var trackBox = CT.MakeBox(CT.Obsidian, CT.HairlineSoft, 1, 2, 0, 0);
            var fillBox = CT.MakeBox(CT.Crimson, CT.CrimsonBright, 0, 2, 0, 0);
            _contractStageBar = new ProgressBar { MinValue = 0, MaxValue = 100, Value = 0, ShowPercentage = false, CustomMinimumSize = new Vector2(0, 12) };
            _contractStageBar.AddThemeStyleboxOverride("background", trackBox);
            _contractStageBar.AddThemeStyleboxOverride("fill", fillBox);
            opCol.AddChild(_contractStageBar);

            var btnRow = new HBoxContainer();
            btnRow.AddThemeConstantOverride("separation", 6);
            _contractAcceptBtn = CT.MakeCompactButton("ACCEPT / TRACK CONTRACT", true, 11, 28);
            _contractAcceptBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _contractAcceptBtn.Pressed += OnAcceptSelectedContract;
            _contractPlotBtn = CT.MakeCompactButton("PLOT TO [F4] WAYPOINT", false, 11, 28);
            _contractPlotBtn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            _contractPlotBtn.Pressed += OnPlotSelectedContractWaypoint;
            btnRow.AddChild(_contractAcceptBtn);
            btnRow.AddChild(_contractPlotBtn);
            opCol.AddChild(btnRow);

            _stealthFeedbackLbl = CT.MakeLabel("STEALTH OPS: [Shift+T] Behind-Back Takedown  ·  [P] NPC Pickpocket", 11, CT.AmberWarn);
            _stealthFeedbackLbl.AutowrapMode = TextServer.AutowrapMode.WordSmart;
            opCol.AddChild(_stealthFeedbackLbl);
        }

        private void OnAcceptSelectedContract()
        {
            var sys = _liveHost?.MissionsSystem;
            if (sys == null || _selMission < 0 || _selMission >= sys.Contracts.Count) return;
            var c = sys.Contracts[_selMission];
            if (sys.AcceptContract(c.ContractId))
                StatusToastRequested?.Invoke($"Contract tracked: {c.Title} (GPS plotted)");
            RefreshLiveContractsPanel(_liveHost?.LastFrame, _lastPlaytest);
        }

        private void OnPlotSelectedContractWaypoint()
        {
            var sys = _liveHost?.MissionsSystem;
            if (sys == null || _selMission < 0 || _selMission >= sys.Contracts.Count) return;
            var c = sys.Contracts[_selMission];
            if (sys.PlotContractWaypoint(c.ContractId))
                StatusToastRequested?.Invoke($"[F4] GPS Waypoint plotted -> {c.Title}");
        }

        private void RefreshLiveContractsPanel(GameSimFrame frame, PlaytestStateSnapshot pt)
        {
            var sys = _liveHost?.MissionsSystem;
            var contracts = sys?.Contracts;
            if (contracts != null && contracts.Count > 0)
            {
                for (var i = 0; i < _missionBtns.Length; i++)
                {
                    if (_missionBtns[i] == null) continue;
                    var has = i < contracts.Count;
                    _missionBtns[i].Visible = has;
                    if (!has) continue;
                    var c = contracts[i];
                    var tag = c.State == MissionContractState.Active ? "[ACTIVE] "
                        : (c.State == MissionContractState.Completed ? "[DONE] " : "");
                    _missionBtns[i].Text = $"{tag}{c.Title}";
                }

                var sel = contracts[Math.Clamp(_selMission, 0, contracts.Count - 1)];
                var stage = sel.CurrentStage;
                var totalStages = Math.Max(1, sel.Stages.Count);
                var doneStages = sel.IsComplete ? totalStages : sel.CurrentStageIndex;
                if (_contractStageBar != null)
                    _contractStageBar.Value = ((doneStages + (stage?.Progress01 ?? 0f)) / totalStages) * 100f;
                if (_contractAcceptBtn != null)
                    _contractAcceptBtn.Disabled = sel.IsComplete || sel.State == MissionContractState.Active;

                if (_missionLbl != null)
                {
                    _sb.Clear();
                    _sb.AppendLine($"{sel.Title.ToUpperInvariant()}  [{sel.State.ToString().ToUpperInvariant()}]");
                    _sb.AppendLine($"Faction: {sel.FactionId} · Stage {Math.Min(sel.CurrentStageIndex + 1, totalStages)}/{totalStages} · Day {frame?.DayNumber ?? 1}");
                    _sb.AppendLine($"\n{sel.Briefing}");
                    if (stage != null)
                        _sb.AppendLine($"\nCURRENT STAGE: {stage.Title}\nObjective: {stage.ObjectiveText} ({stage.CurrentCount}/{stage.RequiredCount})");
                    _sb.AppendLine($"\nREWARD: +${sel.RewardCash} Cash · +{sel.RewardFactionRep} {sel.FactionId} Rep · {string.Join(", ", sel.RewardItems)}");
                    _missionLbl.Text = _sb.ToString();
                }

                if (_stealthFeedbackLbl != null)
                {
                    var p = frame?.Player;
                    var prompt = p != null ? sys.GetStealthContextPrompt(new Vector3(p.X, 0f, p.Z)) : "";
                    var hint = string.IsNullOrEmpty(prompt) ? "[Shift+T] Takedown · [P] Pickpocket" : $"READY -> {prompt}";
                    _stealthFeedbackLbl.Text = $"STEALTH OPS: Takedowns {sys.TotalTakedowns} · Pickpockets {sys.TotalPickpockets} | {hint} | {sys.LastStatusMessage}";
                }
            }
            else if (_missionLbl != null)
            {
                _sb.Clear();
                _sb.AppendLine($"{Missions[_selMission]}\nStage: {(frame?.OutbreakPhase ?? "incipient").ToUpperInvariant()} · Day {frame?.DayNumber ?? 1}\n\n{MissionBriefs[_selMission]}");
                _missionLbl.Text = _sb.ToString();
            }
            RefreshBaseSystemsReadout(pt);
        }
    }
}
