// Data, DNA weight and save hookup for SquadBodyService: everything that needs an asset or a component.
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters.Modular;
using Zombera.Needs;
using Zombera.Social;
using Zombera.Systems;

namespace Zombera.Characters
{
    public sealed partial class SquadBodyService
    {
        private const string BodyResourcePath = "Farming/body";
        private const string FoodsResourcePath = "Farming/foods";

        /// <summary>
        ///     Optional source for a recruit's dialogue hunger, set by the World session host — the
        ///     profile registry lives in Zombera.World, which this assembly cannot reference. Returns
        ///     null when the NPC has no profile.
        /// </summary>
        public static Func<Unit, int?> DialogueHungerProvider { get; set; }

        /// <summary>Replaces a unit's body from save data. An absent body takes the old-save default.</summary>
        public void RestoreUnit(Unit unit, BodySaveData data)
        {
            if (unit == null || !IsSquadUnit(unit))
            {
                return;
            }

            // Off keeps saved body data verbatim for the next save, but never applies it to readers
            // and never invents a body for an old save that had none.
            if (!NeedsSwitch.Enabled)
            {
                RestoreBodyWithoutNeeds(unit, data);
                return;
            }

            EnsureData();
            var body = BodySaveData.FromSave(data, ResolveHealthyKg(unit), _tuning);
            _bodies[unit] = body;
            ApplyEffects(unit, body);
        }

        private void RestoreBodyWithoutNeeds(Unit unit, BodySaveData data)
        {
            if (data == null || !data.hasBody)
            {
                _bodies.Remove(unit);
                return;
            }

            EnsureData();
            _bodies[unit] = BodySaveData.FromSave(data, data.healthyKg, _tuning);
        }

        /// <summary>Save hookup: false when this unit has no body state to write.</summary>
        public bool TryGetBody(Unit unit, out BodyState body)
        {
            if (unit == null)
            {
                body = null;
                return false;
            }

            return _bodies.TryGetValue(unit, out body);
        }

        private void EnsureData()
        {
            if (_tuning != null)
            {
                return;
            }

            var errors = new List<string>();
            _tuning = BodyTuning.Parse(LoadJson(BodyResourcePath, "{}"), errors);
            _foods = FoodTable.Parse(LoadJson(FoodsResourcePath, "[]"), errors);

            for (var i = 0; i < errors.Count; i++)
            {
                Debug.LogWarning("[SquadBodyService] " + errors[i]);
            }
        }

        private static string LoadJson(string resourcePath, string fallback)
        {
            var asset = Resources.Load<TextAsset>(resourcePath);
            return asset != null ? asset.text : fallback;
        }

        private BodyState CreateBody(Unit unit)
        {
            var healthyKg = ResolveHealthyKg(unit);
            if (TryGetDialogueHunger(unit, out var hunger))
            {
                return DerivedBody.ForRecruit(healthyKg, hunger, _tuning);
            }

            // A new member starts from the same default an old save loads with: healthy weight, a
            // half-full food buffer and hydration 75, so nobody arrives starving.
            return BodySaveData.FromSave(null, healthyKg, _tuning);
        }

        private static float ResolveHealthyKg(Unit unit)
        {
            var hasDna = TryReadDna(unit, out var height01, out var upperWeight01, out var lowerWeight01);
            return DerivedBody.HealthyKg(hasDna, height01, upperWeight01, lowerWeight01);
        }

        private static bool TryReadDna(
            Unit unit,
            out float height01,
            out float upperWeight01,
            out float lowerWeight01)
        {
            height01 = DerivedBody.DefaultDnaValue;
            upperWeight01 = DerivedBody.DefaultDnaValue;
            lowerWeight01 = DerivedBody.DefaultDnaValue;

            var rig = unit.GetComponentInChildren<ModularCharacterRig>(true);
            if (rig == null)
                return false;

            height01 = rig.GetHeightDna01();
            upperWeight01 = Mathf.Max(rig.GetMorphDna01("belly"), rig.GetMorphDna01("upperMuscle"));
            lowerWeight01 = Mathf.Max(rig.GetMorphDna01("hipWidth"), rig.GetMorphDna01("lowerMuscle"));
            return true;
        }

        private static bool TryGetDialogueHunger(Unit unit, out int hunger)
        {
            hunger = 0;
            if (DialogueHungerProvider != null)
            {
                var supplied = DialogueHungerProvider(unit);
                if (supplied.HasValue)
                {
                    hunger = supplied.Value;
                    return true;
                }
            }

            // Authored NPCs carry their profile on the talkable, which this assembly can read. A
            // generated profile needs the provider above.
            var talkable = unit.GetComponent<NpcTalkable>();
            var authored = talkable != null ? talkable.AuthoredProfile : null;
            if (authored == null)
            {
                return false;
            }

            hunger = SocialTuning.HungerAtDay(authored.ToProfile().BaseStats.Hunger, DaysSinceOutbreak());
            return true;
        }

        private static int DaysSinceOutbreak()
        {
            var days = OutbreakGate.CurrentDay - OutbreakGate.OutbreakStartDay + 1;
            return days < 0 ? 0 : days;
        }
    }
}
