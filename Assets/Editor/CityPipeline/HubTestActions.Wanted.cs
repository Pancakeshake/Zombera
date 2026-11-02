// HubTestActions.Wanted.cs
// Wanted +1 / -1 through the service's own in-memory snapshot round trip. WantedService.WriteSave
// captures the live system into a plain WantedSaveData object; only that object is edited and fed
// back to ImportSave. Nothing here touches SaveManager, a save slot or a Saves folder.
#if UNITY_EDITOR
using System;
using UnityEngine;
using Zombera.Characters;
using Zombera.Social;
using Zombera.Wanted;
using Zombera.Wanted.Host;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        public static string AdjustWanted(int delta)
        {
            try
            {
                return AdjustWantedCore(delta);
            }
            catch (Exception exception)
            {
                return Failure(ActionWanted,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        /// <summary>Read-only label for the Tests tab; never logs and never mutates wanted state.</summary>
        public static string GetWantedLevelText()
        {
            try
            {
                var gateReason = ResolveGateReason(out _);
                if (gateReason != null)
                    return "Wanted: —";

                var player = ResolvePlayer();
                var service = WantedService.Instance;
                if (player == null || service == null)
                    return "Wanted: —";

                return "Wanted: " + service.StarsFor(player) + " / " + SocialTuning.MaxWantedStars;
            }
            catch (Exception)
            {
                return "Wanted: —";
            }
        }

        private static string AdjustWantedCore(int delta)
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionWanted, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionWanted, "no player unit");

            var service = WantedService.Instance;
            if (service == null)
                return Failure(ActionWanted, "WantedService missing");

            var current = service.StarsFor(player);
            var max = SocialTuning.MaxWantedStars;
            var target = HubTestActionRules.ClampWantedStars(current, delta, max);
            var action = ActionWanted + (delta >= 0 ? "+" + delta : delta.ToString());

            if (target == current)
            {
                return HubTestActionRules.FormatResult(
                    action,
                    ("from", HubTestActionRules.Number(current)),
                    ("to", HubTestActionRules.Number(current)),
                    ("max", HubTestActionRules.Number(max)),
                    ("changed", "no"));
            }

            var data = new WantedSaveData();
            service.WriteSave(data);
            if (!ApplyWantedRow(data, target, player))
                return Failure(action, "could not write the in-memory wanted row");

            service.ImportSave(data);
            var after = service.StarsFor(player);

            return HubTestActionRules.FormatResult(
                action,
                ("from", HubTestActionRules.Number(current)),
                ("to", HubTestActionRules.Number(after)),
                ("requested", HubTestActionRules.Number(target)),
                ("max", HubTestActionRules.Number(max)),
                ("route", "memory-snapshot"));
        }

        /// <summary>
        ///     Edits only the player's row. A positive target gets the exact state AfterReportHeat
        ///     leaves a fresh report in (Reported, no timers, no package); zero gets the same cleared
        ///     state ClearWithoutMemory writes. A missing row is appended for a positive target.
        /// </summary>
        private static bool ApplyWantedRow(WantedSaveData data, int target, Unit player)
        {
            if (data == null)
                return false;

            var index = FindPlayerRow(data);
            if (index < 0)
            {
                if (target <= 0)
                    return true;

                index = AppendPlayerRow(data);
                if (index < 0)
                    return false;
            }

            var perp = data.perpetrators[index];
            perp.Key = WantedKeys.PlayerUnit;
            perp.Stars = target;
            perp.Heat = StarThresholds.ThresholdFor(target, WantedTuning.CreateDefault());
            ClearResponse(ref perp);

            if (target > 0)
            {
                perp.Phase = WantedPhase.Reported;
                perp.HasKnown = true;
                perp.KnownX = player.transform.position.x;
                perp.KnownZ = player.transform.position.z;
            }
            else
            {
                perp.Phase = WantedPhase.Clean;
                perp.HasKnown = false;
                perp.KnownX = 0f;
                perp.KnownZ = 0f;
            }

            data.perpetrators[index] = perp;
            return true;
        }

        private static int FindPlayerRow(WantedSaveData data)
        {
            if (data.perpetrators == null)
                return -1;

            var count = Mathf.Min(data.perpCount, data.perpetrators.Length);
            for (var i = 0; i < count; i++)
            {
                if (data.perpetrators[i].Key == WantedKeys.PlayerUnit)
                    return i;
            }

            return -1;
        }

        private static int AppendPlayerRow(WantedSaveData data)
        {
            var count = Mathf.Max(0, data.perpCount);
            if (count >= WantedTuning.CreateDefault().MaxPerpetrators)
                return -1;

            var index = count;
            Array.Resize(ref data.perpetrators, count + 1);
            Array.Resize(ref data.perpKeyLow, count + 1);
            Array.Resize(ref data.perpKeyHigh, count + 1);

            data.perpCount = count + 1;
            data.perpKeyLow[index] = unchecked((int)WantedKeys.PlayerUnit);
            data.perpKeyHigh[index] = unchecked((int)(WantedKeys.PlayerUnit >> 32));
            data.perpetrators[index] = default(WantedPerpSnapshot);
            return index;
        }

        private static void ClearResponse(ref WantedPerpSnapshot perp)
        {
            perp.ArrivalAt = 0f;
            perp.PackageStars = 0;
            perp.Cars = 0;
            perp.Officers = 0;
            perp.ArmedResponse = false;
            perp.Presence = 0;
            perp.SearchStart = 0f;
            perp.SearchUntil = 0f;
            perp.CooldownAt = 0f;
            perp.CooldownEntryStars = 0;
            perp.WaveAt = 0f;
            perp.MemoryStars = 0;
            perp.MemoryExpiry = 0f;
        }
    }
}
#endif
