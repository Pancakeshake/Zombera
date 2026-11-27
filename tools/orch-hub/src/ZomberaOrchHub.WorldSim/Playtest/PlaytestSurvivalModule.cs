// PlaytestSurvivalModule.cs — Hosts Zombera's exact Health (VitalsState, HealthRules, FirstAidRules,
// LimbEffects), Needs (BodyState, BodyModel, FoodTable), and Crafting (RecipeCatalog, RepairRules) systems.

using System;
using System.Collections.Generic;
using System.Linq;
using Zombera.Crafting;
using Zombera.Health;
using Zombera.Inventory;
using Zombera.Needs;

namespace ZomberaOrchHub.WorldSim.Playtest
{
    public sealed class PlaytestSurvivalModule
    {
        private readonly UnityLoadedCatalog _catalog;
        private readonly PlaytestInventoryModule _inv;
        private readonly PlaytestCombatModule _combat;
        private readonly VitalsState _vitals;
        private readonly BodyState _body;
        private readonly BodyTuning _bodyTuning = new();
        private BodyActivity _activity = BodyActivity.Rest;
        private RationPolicy _ration = RationPolicy.Normal;
        private string _activeStation = "workbench";
        private float _fatigue = 0.08f;
        private int _craftedCount;
        private string _lastCraftSummary = "Ready to craft";
        private uint _healthRng = 0x9E3779B9u;

        public PlaytestSurvivalModule(UnityLoadedCatalog catalog, PlaytestInventoryModule inv, PlaytestCombatModule combat)
        {
            _catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            _inv = inv ?? throw new ArgumentNullException(nameof(inv));
            _combat = combat ?? throw new ArgumentNullException(nameof(combat));
            _vitals = new VitalsState(100f, 0.35f);
            _body = new BodyState(75f, 75f, 1600f, 92f, 2400f);
        }

        public VitalsState Vitals => _vitals;
        public BodyState Body => _body;

        public void Tick(float dtSeconds, float dtGameHours, bool moving)
        {
            _activity = moving ? BodyActivity.Average : BodyActivity.Rest;
            HealthRules.Tick(_vitals, dtSeconds, dtGameHours);
            if (dtGameHours > 0f)
            {
                var step = BodyModel.Advance(_body, dtGameHours, _activity, _ration, _bodyTuning);
                if (step.HealthDrainFraction > 0f)
                    _vitals.BloodLost = MathF.Min(_vitals.MaxHp, _vitals.BloodLost + step.HealthDrainFraction * _vitals.MaxHp);
                _fatigue = Math.Clamp(_fatigue + dtGameHours * (moving ? 0.05f : 0.02f), 0f, 1f);
            }
        }

        public (bool Ok, string Summary, object Detail) ApplyTestDamage(float damage, string partName, string woundKindName)
        {
            Enum.TryParse<BodyPart>(partName, true, out var part);
            if (!Enum.TryParse<WoundKind>(woundKindName, true, out var kind)) kind = WoundKind.ZombieBite;
            var armor = _inv.GetTotalArmorRating();
            var effDmg = MathF.Max(1f, damage * MathF.Max(0.25f, 1f - armor * 0.015f));
            var hit = new HitInput
            {
                Damage = effDmg,
                Kind = kind,
                BleedMultiplier = kind == WoundKind.Blade || kind == WoundKind.ZombieBite || kind == WoundKind.Bullet ? 1.25f : 0.6f,
                Part = part,
                Style = kind == WoundKind.ZombieBite ? HitStyle.ZombieBite : HitStyle.Horizontal,
                AttackerSkill01 = 0.35f
            };
            var outcome = HealthRules.ResolveHit(_vitals, in hit, ref _healthRng);
            var state = HealthStateClassifier.Classify(_vitals);
            var summary = $"Hit {part} ({kind}, {effDmg:F1} dmg after {armor:F0} armor) -> state={state}, bleed={_vitals.BleedRate:F2}/s, KO={_vitals.IsOut}";
            return (true, summary, new { part = part.ToString(), kind = kind.ToString(), effectiveDamage = MathF.Round(effDmg, 1), state = state.ToString(), outcome.KnockedOut });
        }

        public (bool Ok, string Summary, object Detail) ApplyFirstAid(string aidKind, string limbName)
        {
            var med01 = Math.Clamp(_combat.GetSkillLevel("Medical") / 100f, 0.05f, 1f);
            if (string.Equals(aidKind, "splint", StringComparison.OrdinalIgnoreCase))
            {
                Enum.TryParse<BodyPart>(limbName, true, out var limb);
                var ok = FirstAidRules.ApplySplint(_vitals, limb);
                if (ok) _inv.RemoveItem("med_splint", 1, out _);
                return (ok, ok ? $"Splinted {limb} (Medical {(med01 * 100):F0})" : $"Limb {limb} does not need a splint", null);
            }
            if (string.Equals(aidKind, "full_heal", StringComparison.OrdinalIgnoreCase))
            {
                Array.Clear(_vitals.Wound, 0, _vitals.Wound.Length);
                Array.Clear(_vitals.Stun, 0, _vitals.Stun.Length);
                _vitals.BloodLost = 0f; _vitals.BleedRate = 0f; _vitals.CrippledMask = 0; _vitals.SplintedMask = 0; _vitals.IsOut = false;
                return (true, "Full medical recovery applied (sandbox reset)", null);
            }

            var before = _vitals.BleedRate;
            FirstAidRules.ApplyBandage(_vitals, med01);
            _inv.RemoveItem("med_bandage", 1, out _);
            _combat.AddSkillXp("Medical", 4f);
            var treatSec = FirstAidRules.TreatSeconds(med01);
            return (true, $"Bandaged: bleed {before:F2} -> {_vitals.BleedRate:F2}/s (treat time {treatSec:F1}s)", new { beforeBleed = before, afterBleed = _vitals.BleedRate, treatSec });
        }

        public (bool Ok, string Summary, object Detail) ConsumeItem(string itemId)
        {
            if (string.IsNullOrWhiteSpace(itemId)) return (false, "Item id required", null);
            if (string.Equals(itemId, "med_bandage", StringComparison.OrdinalIgnoreCase)) return ApplyFirstAid("bandage", "Torso");
            if (string.Equals(itemId, "med_splint", StringComparison.OrdinalIgnoreCase)) return ApplyFirstAid("splint", "LeftLeg");

            FoodValue food;
            if (!_catalog.Foods.TryGet(itemId, out food))
            {
                if (_catalog.ItemCatalog.TryGet(itemId, out var def) && def.Category == ItemCategory.Food)
                    food = new FoodValue(itemId, 320f, 0.15f, false);
                else
                    return (false, $"'{itemId}' is not consumable food/drink", null);
            }
            if (!_inv.RemoveItem(itemId, 1, out var remErr)) return (false, remErr, null);
            BodyModel.Eat(_body, in food, _bodyTuning);
            return (true, $"Consumed {itemId} (+{food.Kcal:F0} kcal, +{food.WaterL:F2}L water) -> Fed {_body.FedKcal:F0} kcal, Hydr {_body.Hydration:P0}", new { food.Kcal, food.WaterL, _body.FedKcal, _body.Hydration });
        }

        public (bool Ok, string Summary, object Detail) FastForwardNeeds(float hours, string activityName)
        {
            var hrs = Math.Clamp(hours <= 0f ? 6f : hours, 0.5f, 168f);
            if (!string.IsNullOrWhiteSpace(activityName) && Enum.TryParse<BodyActivity>(activityName, true, out var act))
                _activity = act;
            var drain = BodyModel.AdvanceMany(_body, hrs, _activity, _ration, _bodyTuning);
            if (drain > 0f) _vitals.BloodLost = MathF.Min(_vitals.MaxHp, _vitals.BloodLost + drain * _vitals.MaxHp);
            _fatigue = Math.Clamp(_fatigue + hrs * (_activity == BodyActivity.Rest ? -0.10f : 0.04f), 0f, 1f);
            return (true, $"Fast-forwarded {hrs:F1}h ({_activity}): Weight {_body.BodyKg:F1}kg, Fed {_body.FedKcal:F0}kcal, Hydr {_body.Hydration:F0}%, Drain {drain:P1}", new { hrs, _body.BodyKg, _body.FedKcal, _body.Hydration, drain });
        }

        public (bool Ok, string Summary, object Detail) SetStation(string station)
        {
            _activeStation = string.IsNullOrWhiteSpace(station) ? "none" : station.Trim().ToLowerInvariant();
            return (true, $"Active crafting station: {_activeStation}", null);
        }

        public (bool Ok, string Summary, object Detail) CraftRecipe(string recipeId, bool autoGrantIngredients)
        {
            if (!_catalog.Recipes.TryGet(recipeId, out var r))
                return (false, $"Recipe '{recipeId}' not found in recipes.json", null);

            if (autoGrantIngredients)
            {
                foreach (var inp in r.Inputs)
                {
                    if (!inp.UsesTag && !string.IsNullOrEmpty(inp.DefId))
                    {
                        var have = _inv.PlayerBag.Count(inp.DefId);
                        if (have < inp.Qty) _inv.GiveItem(inp.DefId, inp.Qty - have, false);
                    }
                    else if (inp.UsesTag)
                    {
                        var have = _inv.PlayerBag.CountTag(inp.Tag);
                        var tagged = _catalog.ItemCatalog.ByTag(inp.Tag);
                        if (have < inp.Qty && tagged.Count > 0)
                        {
                            var lightest = tagged.OrderBy(d => d.WeightKg).First();
                            _inv.GiveItem(lightest.Id, inp.Qty - have, false);
                        }
                    }
                }
            }

            if (!HasIngredients(r, out var missing))
                return (false, $"Cannot craft {r.DisplayName}: {missing}", null);

            foreach (var inp in r.Inputs)
            {
                var taken = new List<ItemInstance>();
                if (inp.UsesTag) _inv.PlayerBag.TryRemoveTag(inp.Tag, inp.Qty, taken);
                else _inv.PlayerBag.TryRemove(inp.DefId, inp.Qty, taken);
            }
            var outs = new List<string>();
            foreach (var o in r.Outputs)
            {
                _inv.GiveItem(o.DefId, o.Qty, false);
                outs.Add($"{o.Qty}x {o.DefId}");
            }
            _craftedCount++;
            _combat.AddSkillXp("Crafting", MathF.Max(2f, r.XpBase));
            _lastCraftSummary = $"Crafted {r.DisplayName} -> {string.Join(", ", outs)}";
            return (true, _lastCraftSummary, new { recipe = r.Id, outputs = outs });
        }

        public PlaytestProbeResult RunSurvivalProbe(PlaytestProbeRequest req)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var hours = Math.Clamp(req.Hours <= 0 ? 24f : req.Hours, 1f, 336f);
            var sim = new BodyState(75f, 75f, 1600f, 95f, 2400f);
            var drain = BodyModel.AdvanceMany(sim, hours, BodyActivity.Work, RationPolicy.Normal, _bodyTuning);
            sw.Stop();
            return new PlaytestProbeResult
            {
                Ok = true, Probe = "survival_24h", ElapsedMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2),
                Summary = $"{hours:F0}h active work fast-forward: {sim.BodyKg:F2} kg, Fed {sim.FedKcal:F0} kcal, Hydr {sim.Hydration:F0}%, HealthDrain {drain:P1}",
                Metrics = new Dictionary<string, object>
                {
                    ["hours"] = hours, ["endWeightKg"] = MathF.Round(sim.BodyKg, 2),
                    ["endFedKcal"] = MathF.Round(sim.FedKcal, 0), ["endHydration"] = MathF.Round(sim.Hydration, 1),
                    ["healthDrainFraction"] = MathF.Round(drain, 3)
                }
            };
        }

        public PlaytestHealthSnapshot BuildHealthSnapshot()
        {
            var limbFx = LimbEffects.Compute(_vitals);
            var wounds = new Dictionary<string, float>();
            var crippled = new List<string>();
            var splinted = new List<string>();
            var totalWound = 0f;
            for (var i = 0; i < BodyPartTable.Count; i++)
            {
                var bp = (BodyPart)i;
                var w = _vitals.Wound[i];
                wounds[bp.ToString()] = MathF.Round(w, 1);
                totalWound += w;
                if ((_vitals.CrippledMask & (1 << i)) != 0) crippled.Add(bp.ToString());
                if ((_vitals.SplintedMask & (1 << i)) != 0) splinted.Add(bp.ToString());
            }
            var hp = MathF.Max(0f, _vitals.MaxHp - _vitals.BloodLost - totalWound * 0.45f);
            return new PlaytestHealthSnapshot
            {
                Hp = MathF.Round(hp, 1),
                MaxHp = _vitals.MaxHp,
                HealthState = HealthStateClassifier.Classify(_vitals).ToString(),
                BloodLost = MathF.Round(_vitals.BloodLost, 1),
                BleedRate = MathF.Round(_vitals.BleedRate, 2),
                IsKnockedOut = _vitals.IsOut,
                MoveMultiplier = MathF.Round(limbFx.MoveMultiplier, 2),
                ManipulationMultiplier = MathF.Round(limbFx.AttackSpeedMultiplier, 2),
                LimbWounds = wounds,
                CrippledLimbs = crippled,
                SplintedLimbs = splinted
            };
        }

        public PlaytestNeedsSnapshot BuildNeedsSnapshot()
        {
            var pct = BodyModel.PercentOfHealthy(_body);
            var band = pct < 0.72f ? WeightBand.Critical : pct < 0.80f ? WeightBand.Starving : pct < 0.88f ? WeightBand.Underweight
                : pct < 0.94f ? WeightBand.Thin : pct <= 1.10f ? WeightBand.Healthy : pct <= 1.25f ? WeightBand.Overweight : WeightBand.Obese;
            return new PlaytestNeedsSnapshot
            {
                BodyKg = MathF.Round(_body.BodyKg, 2),
                HealthyKg = _body.HealthyKg,
                FedKcal = MathF.Round(_body.FedKcal, 0),
                Hydration = MathF.Round(_body.Hydration / BodyModel.HydrationMax, 3),
                WeightBand = band.ToString(),
                Activity = _activity.ToString(),
                RationPolicy = _ration.ToString(),
                Fatigue = MathF.Round(_fatigue, 2)
            };
        }

        public PlaytestCraftingSnapshot BuildCraftingSnapshot()
        {
            var featured = new List<PlaytestRecipeStateDto>();
            foreach (var r in _catalog.Recipes.All.Take(24))
            {
                var ok = HasIngredients(r, out var missing);
                featured.Add(new PlaytestRecipeStateDto
                {
                    RecipeId = r.Id,
                    DisplayName = r.DisplayName,
                    Category = r.Category.ToString(),
                    Station = r.Station.TypeId ?? "none",
                    CanCraft = ok,
                    MissingReason = missing,
                    IngredientsText = string.Join(", ", r.Inputs.Select(i => $"{i.Qty}x {(i.UsesTag ? "#" + i.Tag : i.DefId)}")),
                    OutputsText = string.Join(", ", r.Outputs.Select(o => $"{o.Qty}x {o.DefId}"))
                });
            }
            return new PlaytestCraftingSnapshot
            {
                ActiveStation = _activeStation,
                TotalRecipes = _catalog.Recipes.Count,
                CraftedCount = _craftedCount,
                LastCraftSummary = _lastCraftSummary,
                FeaturedRecipes = featured
            };
        }

        private bool HasIngredients(RecipeDef r, out string missing)
        {
            foreach (var inp in r.Inputs)
            {
                var have = inp.UsesTag ? _inv.PlayerBag.CountTag(inp.Tag) : _inv.PlayerBag.Count(inp.DefId);
                if (have < inp.Qty)
                {
                    missing = $"Need {inp.Qty}x {(inp.UsesTag ? "#" + inp.Tag : inp.DefId)} (have {have})";
                    return false;
                }
            }
            missing = "";
            return true;
        }
    }
}
