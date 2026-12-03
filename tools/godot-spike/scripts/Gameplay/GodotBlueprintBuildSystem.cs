// GodotBlueprintBuildSystem.cs — P7 RimWorld-style Blueprint -> Material Hauling -> Worker Construction
// -> Skill-Driven Quality & Failure Roll system for Build Mode [B].
// Places translucent cyan wireframe blueprints with live floating 3D Label3D checklists, hauls supplies
// from camp stockpile / player pack, advances skill-scaled construction, and promotes completed pieces.

using System;
using System.Collections.Generic;
using System.Text;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotBlueprintBuildSystem
    {
        private const int ConstructionSkillIdx = 9; // GodotSurvivorDraft.AllSkillNames[9] = "Construction"
        private const float HaulTripSec = 0.70f;
        private const int MaxUnitsPerHaulTrip = 2;
        private const float PlayerAssistRadiusM = 6.5f;
        private const float FailureWasteFraction = 0.40f;
        private const float FlashDurationCompleteSec = 0.55f;
        private const float FlashDurationFailSec = 0.85f;
        private const float XpPerSkillLevel = 100f;

        private sealed class BlueprintEntry
        {
            public ActiveBuildBlueprint Model;
            public Node3D Root;
            public MeshInstance3D FillMesh, WireMesh;
            public Label3D Label;
            public float HaulAccum, FlashRemaining;
            public string LastLabelText = "";
            public BlueprintState LastVisualState = (BlueprintState)(-1);
        }

        private readonly List<BlueprintEntry> _entries = new(32);
        private readonly List<ActiveBuildBlueprint> _activeModels = new(32);
        private readonly Dictionary<string, int> _stockpile = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, float> _workerXp = new(StringComparer.OrdinalIgnoreCase);
        private readonly Random _rng = new(4217);

        private Node3D _root;
        private Func<float, float, float> _sampleGroundY;
        private Action<string> _onToast;
        private Action<ActiveBuildBlueprint> _onBlueprintCompleted;
        private Func<string, int, int> _takeFromPlayerPack;
        private StandardMaterial3D _matAwait, _matHaul, _matBuild, _matDone, _matFail;
        private StandardMaterial3D _wireAwait, _wireAmber, _wireDone, _wireFail;

        private int _nextId = 1;
        private double? _forcedFailRoll, _forcedQualityRoll;

        public int ActiveCount { get; private set; }
        public int CompletedCount { get; private set; }
        public int FailedCount { get; private set; }
        public IReadOnlyList<ActiveBuildBlueprint> ActiveBlueprints => _activeModels;

        public void Initialize(
            Node3D parent, Func<float, float, float> sampleGroundY,
            Action<string> onToast, Action<ActiveBuildBlueprint> onBlueprintCompleted)
        {
            _sampleGroundY = sampleGroundY;
            _onToast = onToast;
            _onBlueprintCompleted = onBlueprintCompleted;
            SeedDefaultStockpile();
            if (parent == null || _root != null) return;
            _root = new Node3D { Name = "BlueprintBuildSystem" };
            parent.AddChild(_root);
            InitSharedMaterials();
        }

        public void BindPlayerPackConsumer(Func<string, int, int> takeFromPlayerPack) =>
            _takeFromPlayerPack = takeFromPlayerPack;

        public int GetStockpileCount(string materialId) =>
            !string.IsNullOrEmpty(materialId) && _stockpile.TryGetValue(materialId, out var c) ? c : 0;

        public void AddStockpile(string materialId, int amount)
        {
            var key = GodotBlueprintCatalog.NormalizeMaterialId(materialId);
            if (string.IsNullOrEmpty(key) || amount <= 0) return;
            _stockpile[key] = GetStockpileCount(key) + amount;
        }

        public void SyncFromPlayerPack(IReadOnlyDictionary<string, int> packItems)
        {
            if (packItems == null) return;
            foreach (var kv in packItems)
            {
                var key = GodotBlueprintCatalog.NormalizeMaterialId(kv.Key);
                if (kv.Value > 0 && _stockpile.ContainsKey(key))
                    _stockpile[key] = Math.Max(_stockpile[key], kv.Value);
            }
        }

        public ActiveBuildBlueprint PlaceBlueprint(string pieceId, Vector3 pos, float yawDeg, GodotNewWorldConfig cfg = null)
        {
            var recipe = GodotBlueprintCatalog.GetRecipe(pieceId);
            var groundY = _sampleGroundY != null ? _sampleGroundY(pos.X, pos.Z) : pos.Y;
            ResolveBuilder(cfg, out var workerName, out var skillLevel, out _);

            var model = new ActiveBuildBlueprint
            {
                Id = _nextId++, PieceId = recipe.PieceId, Recipe = recipe,
                Position = new Vector3(pos.X, groundY, pos.Z), YawDeg = yawDeg,
                State = BlueprintState.AwaitingMaterials, AssignedWorkerName = workerName,
                AssignedWorkerSkill = skillLevel, EffectiveHp = recipe.BaseHp
            };
            for (var i = 0; i < recipe.Ingredients.Length; i++)
                model.Delivered[recipe.Ingredients[i].MaterialId] = 0;

            var entry = new BlueprintEntry { Model = model };
            if (_root != null) BuildBlueprintVisual(entry);
            _entries.Add(entry);
            _activeModels.Add(model);
            ActiveCount++;
            _onToast?.Invoke($"Blueprint placed: {recipe.DisplayName} ({GodotBlueprintCatalog.FormatIngredients(recipe.PieceId)})");
            return model;
        }

        public void Tick(float dt, Vector3 playerPos, GodotNewWorldConfig cfg = null)
        {
            if (!float.IsFinite(dt) || dt <= 0f) return;
            var stepDt = Math.Min(dt, 0.25f);
            for (var i = _entries.Count - 1; i >= 0; i--)
            {
                var entry = _entries[i];
                var m = entry.Model;
                if (m.State == BlueprintState.Completed || m.State == BlueprintState.Failed)
                {
                    if (TickResultFlash(entry, stepDt)) RemoveEntryAt(i);
                    continue;
                }

                var nearPlayer = playerPos.DistanceSquaredTo(m.Position) <= PlayerAssistRadiusM * PlayerAssistRadiusM;
                ResolveBuilder(cfg, out var workerName, out var skillLevel, out var xpMult);
                m.AssignedWorkerName = workerName;
                m.AssignedWorkerSkill = skillLevel;

                if (!m.AreMaterialsComplete()) StepHauling(entry, stepDt, nearPlayer);
                else StepConstruction(entry, stepDt, nearPlayer, cfg, xpMult, playerPos);
                SyncVisual(entry);
            }
            _workEffects?.Tick(dt);
        }

        public string FormatSelectedPieceIngredients(string pieceId)
        {
            var r = GodotBlueprintCatalog.GetRecipe(pieceId);
            var sb = new StringBuilder(112);
            sb.Append(r.DisplayName).Append(" · ");
            for (var i = 0; i < r.Ingredients.Length; i++)
            {
                if (i > 0) sb.Append(" · ");
                var ing = r.Ingredients[i];
                sb.Append(ing.DisplayName).Append(' ').Append(ing.RequiredCount)
                  .Append(" (have ").Append(GetStockpileCount(ing.MaterialId)).Append(')');
            }
            return sb.ToString();
        }

        public string FormatActiveBlueprintsHud()
        {
            if (ActiveCount <= 0) return "";
            var sb = new StringBuilder(160);
            var shown = 0;
            for (var i = 0; i < _entries.Count && shown < 3; i++)
            {
                var m = _entries[i].Model;
                if (m.State == BlueprintState.Completed || m.State == BlueprintState.Failed) continue;
                if (shown > 0) sb.Append(" | ");
                sb.Append(m.Recipe.DisplayName).Append(' ');
                if (m.State == BlueprintState.Constructing)
                    sb.Append((int)MathF.Round(m.WorkProgress * 100f)).Append("% (").Append(m.AssignedWorkerName).Append(')');
                else sb.Append(FormatShortProgress(m));
                shown++;
            }
            if (ActiveCount > shown) sb.Append(" +").Append(ActiveCount - shown).Append(" more");
            return sb.ToString();
        }

        public bool CancelNearestBlueprint(Vector3 pos, out string message)
        {
            var bestIdx = FindNearestActiveIndex(pos, 18f);
            if (bestIdx < 0) { message = "No active blueprint nearby to cancel"; return false; }

            var m = _entries[bestIdx].Model;
            var refunded = RefundDelivered(m, 1.0f);
            RemoveEntryAt(bestIdx);
            ActiveCount = Math.Max(0, ActiveCount - 1);
            message = refunded > 0
                ? $"Cancelled {m.Recipe.DisplayName} blueprint (refunded {refunded} supplies)"
                : $"Cancelled {m.Recipe.DisplayName} blueprint";
            _onToast?.Invoke(message);
            return true;
        }

        public BlueprintBuildSelfTest RunHeadlessSelfTest()
        {
            var sim = new GodotBlueprintBuildSystem();
            var completed = new List<ActiveBuildBlueprint>(2);
            sim.Initialize(null, (_, _) => 0f, _ => { }, bp => completed.Add(bp));

            var cfg = new GodotNewWorldConfig();
            cfg.Household[0].Name = "Elena";
            cfg.Household[0].SkillLevels[ConstructionSkillIdx] = 6;

            // 1. Placement -> Hauling -> Construction -> deterministic Quality roll
            sim._forcedFailRoll = 0.99;
            sim._forcedQualityRoll = 0.72;
            var bp1 = sim.PlaceBlueprint("wall", new Vector3(4f, 0f, 4f), 90f, cfg);
            for (var s = 0; s < 20 && !bp1.AreMaterialsComplete(); s++) sim.Tick(0.25f, bp1.Position, cfg);
            var haulOk = bp1.AreMaterialsComplete();
            for (var s = 0; s < 40 && bp1.State != BlueprintState.Completed; s++) sim.Tick(0.25f, bp1.Position, cfg);
            var constructOk = bp1.State == BlueprintState.Completed && completed.Count == 1;
            var qualityOk = bp1.ResultQuality >= BuildQuality.Good && bp1.EffectiveHp > bp1.Recipe.BaseHp;

            // 2. Deterministic Failure roll (Lv 1) -> wastes ~40%, refunds ~60%
            cfg.Household[0].Name = "Marcus";
            cfg.Household[0].SkillLevels[ConstructionSkillIdx] = 1;
            var woodBefore = sim.GetStockpileCount(GodotBlueprintCatalog.MatWoodPlanks);
            sim._forcedFailRoll = 0.01;
            var bp2 = sim.PlaceBlueprint("wall", new Vector3(10f, 0f, 4f), 0f, cfg);
            for (var s = 0; s < 60 && bp2.State != BlueprintState.Failed; s++) sim.Tick(0.25f, bp2.Position, cfg);
            var woodAfter = sim.GetStockpileCount(GodotBlueprintCatalog.MatWoodPlanks);
            var failOk = bp2.State == BlueprintState.Failed && woodAfter > woodBefore - 4 && woodAfter < woodBefore;

            // 3. Cancel active blueprint with full refund
            sim.PlaceBlueprint("barricade", new Vector3(18f, 0f, 4f), 0f, cfg);
            var cancelOk = sim.CancelNearestBlueprint(new Vector3(18f, 0f, 4f), out _);

            var ok = haulOk && constructOk && qualityOk && failOk && cancelOk;
            return new BlueprintBuildSelfTest(ok, 3, haulOk, constructOk, qualityOk, failOk, cancelOk,
                ok ? $"bp1={bp1.ResultQuality}({bp1.EffectiveHp:F0}hp) bp2=Failed(wood {woodBefore}->{woodAfter})" : "check failed");
        }

        private void SeedDefaultStockpile()
        {
            if (_stockpile.Count > 0) return;
            _stockpile[GodotBlueprintCatalog.MatWoodPlanks] = 36;
            _stockpile[GodotBlueprintCatalog.MatNails] = 32;
            _stockpile[GodotBlueprintCatalog.MatScrapMetal] = 16;
        }

        private void StepHauling(BlueprintEntry entry, float dt, bool nearPlayer)
        {
            var m = entry.Model;
            if (!HasAnyNeededMaterialInStock(m)) { m.State = BlueprintState.AwaitingMaterials; return; }

            m.State = BlueprintState.Hauling;
            entry.HaulAccum += dt * (nearPlayer ? 1.35f : 1.0f);
            if (entry.HaulAccum < HaulTripSec) return;
            entry.HaulAccum -= HaulTripSec;

            var remainingTrip = MaxUnitsPerHaulTrip;
            for (var i = 0; i < m.Recipe.Ingredients.Length && remainingTrip > 0; i++)
            {
                var ing = m.Recipe.Ingredients[i];
                var have = m.Delivered.TryGetValue(ing.MaterialId, out var d) ? d : 0;
                var need = ing.RequiredCount - have;
                if (need <= 0) continue;
                var take = DrawMaterial(ing.MaterialId, Math.Min(remainingTrip, need));
                if (take <= 0) continue;
                m.Delivered[ing.MaterialId] = have + take;
                remainingTrip -= take;
            }
            if (m.AreMaterialsComplete()) m.State = BlueprintState.Constructing;
        }

        private int DrawMaterial(string matId, int wanted)
        {
            var taken = 0;
            if (_takeFromPlayerPack != null) taken += Math.Clamp(_takeFromPlayerPack(matId, wanted), 0, wanted);
            var stillNeed = wanted - taken;
            if (stillNeed <= 0) return taken;
            var avail = GetStockpileCount(matId);
            var fromCamp = Math.Min(stillNeed, avail);
            if (fromCamp > 0) { _stockpile[matId] = avail - fromCamp; taken += fromCamp; }
            return taken;
        }

        private void StepConstruction(BlueprintEntry entry, float dt, bool nearPlayer, GodotNewWorldConfig cfg, float xpMult, Vector3 playerPos)
        {
            var m = entry.Model;
            m.State = BlueprintState.Constructing;
            var skillSpeed = 0.75f + m.AssignedWorkerSkill * 0.14f + (nearPlayer ? 0.20f : 0f);
            float previous = m.WorkProgress;
            m.WorkProgress = Math.Clamp(m.WorkProgress + (dt * skillSpeed) / MathF.Max(1.0f, m.Recipe.WorkSeconds), 0f, 1f);
            if (m.WorkProgress >= 1f) ResolveConstructionOutcome(entry, cfg, xpMult, playerPos);
            else ShowProgressStrike(m, previous, playerPos);
        }

        private void ResolveConstructionOutcome(BlueprintEntry entry, GodotNewWorldConfig cfg, float xpMult, Vector3 playerPos)
        {
            var m = entry.Model;
            var failChance = BuildQualityInfo.ComputeFailureChance(m.AssignedWorkerSkill);
            var failRoll = _forcedFailRoll ?? _rng.NextDouble();
            _forcedFailRoll = null;

            ActiveCount = Math.Max(0, ActiveCount - 1);
            _activeModels.Remove(m);
            if (failRoll < failChance)
            {
                m.State = BlueprintState.Failed;
                FailedCount++;
                var lostDesc = ApplyFailureWasteAndRefund(m);
                entry.FlashRemaining = FlashDurationFailSec;
                _onToast?.Invoke($"{m.AssignedWorkerName} botched {m.Recipe.DisplayName} construction! Lost {lostDesc} (Construction Lv {m.AssignedWorkerSkill})");
                return;
            }

            var qRoll = _forcedQualityRoll ?? _rng.NextDouble();
            _forcedQualityRoll = null;
            m.ResultQuality = BuildQualityInfo.RollQuality(m.AssignedWorkerSkill, qRoll);
            m.EffectiveHp = m.Recipe.BaseHp * BuildQualityInfo.HpMultiplier(m.ResultQuality);
            m.State = BlueprintState.Completed;
            CompletedCount++;
            entry.FlashRemaining = FlashDurationCompleteSec;

            AwardConstructionXp(cfg, m.AssignedWorkerName, (18f + m.Recipe.WorkSeconds * 4f) * xpMult);
            var hpPct = (int)MathF.Round(BuildQualityInfo.HpMultiplier(m.ResultQuality) * 100f);
            _onBlueprintCompleted?.Invoke(m);
            ShowWorkEffect(m, playerPos, 0);
            _onToast?.Invoke($"{m.AssignedWorkerName} built {m.Recipe.DisplayName} [{BuildQualityInfo.BadgeLabel(m.ResultQuality)} · {hpPct}% HP]!");
        }

        private string ApplyFailureWasteAndRefund(ActiveBuildBlueprint m)
        {
            var sb = new StringBuilder(64);
            for (var i = 0; i < m.Recipe.Ingredients.Length; i++)
            {
                var ing = m.Recipe.Ingredients[i];
                if (!m.Delivered.TryGetValue(ing.MaterialId, out var have) || have <= 0) continue;
                var lost = Math.Clamp((int)MathF.Round(have * FailureWasteFraction), 1, have);
                var refund = have - lost;
                if (refund > 0) AddStockpile(ing.MaterialId, refund);
                m.Delivered[ing.MaterialId] = 0;
                if (sb.Length > 0) sb.Append(", ");
                sb.Append(lost).Append("x ").Append(ing.DisplayName);
            }
            return sb.Length > 0 ? sb.ToString() : "supplies";
        }

        private int RefundDelivered(ActiveBuildBlueprint m, float fraction)
        {
            var total = 0;
            for (var i = 0; i < m.Recipe.Ingredients.Length; i++)
            {
                var ing = m.Recipe.Ingredients[i];
                if (!m.Delivered.TryGetValue(ing.MaterialId, out var have) || have <= 0) continue;
                var back = Math.Clamp((int)MathF.Round(have * fraction), 0, have);
                if (back > 0) { AddStockpile(ing.MaterialId, back); total += back; }
                m.Delivered[ing.MaterialId] = 0;
            }
            return total;
        }

        private bool HasAnyNeededMaterialInStock(ActiveBuildBlueprint m)
        {
            for (var i = 0; i < m.Recipe.Ingredients.Length; i++)
            {
                var ing = m.Recipe.Ingredients[i];
                var have = m.Delivered.TryGetValue(ing.MaterialId, out var d) ? d : 0;
                if (have < ing.RequiredCount && GetStockpileCount(ing.MaterialId) > 0) return true;
            }
            return false;
        }

        private void ResolveBuilder(GodotNewWorldConfig cfg, out string name, out int skill, out float xpMult)
        {
            name = "Alex Mercer"; skill = 3; xpMult = 1.5f;
            if (cfg?.Household == null || cfg.Household.Count == 0) return;
            GodotSurvivorDraft best = null;
            var bestSkill = -1;
            for (var i = 0; i < cfg.Household.Count; i++)
            {
                var d = cfg.Household[i];
                if (d == null) continue;
                var s = d.SkillLevels != null && d.SkillLevels.Length > ConstructionSkillIdx ? d.SkillLevels[ConstructionSkillIdx] : 1;
                if (s > bestSkill) { bestSkill = s; best = d; }
            }
            if (best == null) return;
            name = string.IsNullOrWhiteSpace(best.Name) ? "Survivor" : best.Name.Trim();
            skill = Math.Clamp(bestSkill, 0, 20);
            var insp = best.SkillInspirations != null && best.SkillInspirations.Length > ConstructionSkillIdx ? best.SkillInspirations[ConstructionSkillIdx] : 0;
            xpMult = insp >= 2 ? 2.25f : insp == 1 ? 1.5f : 1.0f;
        }

        private void AwardConstructionXp(GodotNewWorldConfig cfg, string workerName, float xp)
        {
            if (string.IsNullOrEmpty(workerName) || xp <= 0f) return;
            _workerXp.TryGetValue(workerName, out var acc);
            acc += xp;
            if (acc >= XpPerSkillLevel && cfg?.Household != null)
            {
                acc -= XpPerSkillLevel;
                for (var i = 0; i < cfg.Household.Count; i++)
                {
                    var d = cfg.Household[i];
                    if (d != null && string.Equals(d.Name, workerName, StringComparison.OrdinalIgnoreCase) &&
                        d.SkillLevels != null && d.SkillLevels.Length > ConstructionSkillIdx && d.SkillLevels[ConstructionSkillIdx] < 20)
                    { d.SkillLevels[ConstructionSkillIdx]++; break; }
                }
            }
            _workerXp[workerName] = acc;
        }

        private int FindNearestActiveIndex(Vector3 pos, float maxRadius)
        {
            var best = -1; var bestD2 = maxRadius * maxRadius;
            for (var i = 0; i < _entries.Count; i++)
            {
                var m = _entries[i].Model;
                if (m.State == BlueprintState.Completed || m.State == BlueprintState.Failed) continue;
                var d2 = pos.DistanceSquaredTo(m.Position);
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private static string FormatShortProgress(ActiveBuildBlueprint m)
        {
            var have = 0; var req = 0;
            for (var i = 0; i < m.Recipe.Ingredients.Length; i++)
            {
                var ing = m.Recipe.Ingredients[i];
                req += ing.RequiredCount;
                have += m.Delivered.TryGetValue(ing.MaterialId, out var d) ? Math.Min(d, ing.RequiredCount) : 0;
            }
            return $"[{have}/{req} mats]";
        }

        private void InitSharedMaterials()
        {
            _matAwait = GodotBlueprintCatalog.MakeBlueprintFillMat(new Color(0.14f, 0.74f, 0.96f, 0.28f));
            _matHaul = GodotBlueprintCatalog.MakeBlueprintFillMat(new Color(0.95f, 0.72f, 0.20f, 0.32f));
            _matBuild = GodotBlueprintCatalog.MakeBlueprintFillMat(new Color(0.96f, 0.62f, 0.16f, 0.44f));
            _matDone = GodotBlueprintCatalog.MakeBlueprintFillMat(new Color(0.20f, 0.92f, 0.44f, 0.54f));
            _matFail = GodotBlueprintCatalog.MakeBlueprintFillMat(new Color(0.94f, 0.18f, 0.18f, 0.56f));
            _wireAwait = GodotBlueprintCatalog.MakeBlueprintWireMat(new Color(0.32f, 0.88f, 1.00f));
            _wireAmber = GodotBlueprintCatalog.MakeBlueprintWireMat(new Color(1.00f, 0.78f, 0.26f));
            _wireDone = GodotBlueprintCatalog.MakeBlueprintWireMat(new Color(0.34f, 1.00f, 0.56f));
            _wireFail = GodotBlueprintCatalog.MakeBlueprintWireMat(new Color(1.00f, 0.28f, 0.28f));
        }

        private void BuildBlueprintVisual(BlueprintEntry entry)
        {
            var m = entry.Model; var sz = m.Recipe.Size;
            entry.Root = new Node3D { Name = $"Blueprint_{m.Id}_{m.PieceId}", Position = m.Position, Rotation = new Vector3(0f, Mathf.DegToRad(m.YawDeg), 0f) };
            entry.FillMesh = new MeshInstance3D { Name = "Fill", Mesh = new BoxMesh { Size = sz }, MaterialOverride = _matAwait, Position = new Vector3(0f, sz.Y * 0.5f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            entry.WireMesh = new MeshInstance3D { Name = "Wireframe", Mesh = GodotBlueprintCatalog.BuildBoxWireframeMesh(sz), MaterialOverride = _wireAwait, Position = new Vector3(0f, sz.Y * 0.5f, 0f), CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            entry.Label = new Label3D
            {
                Name = "ChecklistLabel", Text = m.FormatChecklistText(), Position = new Vector3(0f, sz.Y + 0.58f, 0f),
                Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true, FontSize = 26, OutlineSize = 6,
                Modulate = new Color(0.76f, 0.94f, 1.0f), OutlineModulate = new Color(0.04f, 0.05f, 0.07f, 0.95f)
            };
            entry.Root.AddChild(entry.FillMesh);
            entry.Root.AddChild(entry.WireMesh);
            entry.Root.AddChild(entry.Label);
            _root.AddChild(entry.Root);
        }

        private bool TickResultFlash(BlueprintEntry entry, float dt)
        {
            entry.FlashRemaining -= dt;
            SyncVisual(entry);
            return entry.FlashRemaining <= 0f;
        }

        private void SyncVisual(BlueprintEntry entry)
        {
            if (entry.Root == null) return;
            var m = entry.Model;
            if (entry.LastVisualState != m.State)
            {
                entry.LastVisualState = m.State;
                entry.FillMesh.MaterialOverride = m.State switch { BlueprintState.Hauling => _matHaul, BlueprintState.Constructing => _matBuild, BlueprintState.Completed => _matDone, BlueprintState.Failed => _matFail, _ => _matAwait };
                entry.WireMesh.MaterialOverride = m.State switch { BlueprintState.Hauling or BlueprintState.Constructing => _wireAmber, BlueprintState.Completed => _wireDone, BlueprintState.Failed => _wireFail, _ => _wireAwait };
                entry.Label.Modulate = m.State switch { BlueprintState.Completed => BuildQualityInfo.BadgeColor(m.ResultQuality), BlueprintState.Failed => new Color(1.0f, 0.36f, 0.34f), BlueprintState.Hauling or BlueprintState.Constructing => new Color(1.0f, 0.86f, 0.42f), _ => new Color(0.76f, 0.94f, 1.0f) };
            }
            var fillFrac = m.State == BlueprintState.Constructing ? 0.18f + 0.82f * m.WorkProgress : 1f;
            entry.FillMesh.Scale = new Vector3(1f, fillFrac, 1f);
            entry.FillMesh.Position = new Vector3(0f, m.Recipe.Size.Y * 0.5f * fillFrac, 0f);
            var txt = m.FormatChecklistText();
            if (!string.Equals(txt, entry.LastLabelText, StringComparison.Ordinal)) { entry.LastLabelText = txt; entry.Label.Text = txt; }
        }

        private void RemoveEntryAt(int idx)
        {
            var entry = _entries[idx];
            _activeModels.Remove(entry.Model);
            if (entry.Root != null && GodotObject.IsInstanceValid(entry.Root)) entry.Root.QueueFree();
            _entries.RemoveAt(idx);
        }
    }
}
