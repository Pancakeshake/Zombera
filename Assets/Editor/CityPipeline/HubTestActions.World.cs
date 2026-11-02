// HubTestActions.World.cs
// World actions: jump the day/night clock and recruit the nearest survivor. Time goes through
// DayNightController.SetHour / SetDayNumber (which push to Enviro when it is present); recruitment
// goes through RecruitService.TryRecruit on the UnitManager registry, never by spawning.
#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Characters;
using Zombera.Environment;
using Zombera.Social;
using Zombera.Systems;

namespace Zombera.Editor
{
    public static partial class HubTestActions
    {
        private const float RecruitRadius = 30f;

        public static string SetTimeOfDay(float hour)
        {
            try
            {
                return SetTimeOfDayCore(hour);
            }
            catch (Exception exception)
            {
                return Failure(ActionSetTime,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        public static string SkipThreeHours()
        {
            try
            {
                return SkipHoursCore(3f);
            }
            catch (Exception exception)
            {
                return Failure(ActionSkipHours,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        public static string RecruitNearestSurvivor()
        {
            try
            {
                return RecruitNearestSurvivorCore();
            }
            catch (Exception exception)
            {
                return Failure(ActionRecruit,
                    exception.GetType().Name + ": " + exception.Message);
            }
        }

        private static string SetTimeOfDayCore(float hour)
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionSetTime, gateReason);

            var controller = DayNightController.Instance;
            if (controller == null)
                return Failure(ActionSetTime, "DayNightController missing");

            var fromHour = controller.CurrentHour;
            controller.SetHour(hour);

            return HubTestActionRules.FormatResult(
                ActionSetTime,
                ("requested", FormatFloat(hour)),
                ("from", FormatFloat(fromHour)),
                ("hour", FormatFloat(controller.CurrentHour)),
                ("day", HubTestActionRules.Number(controller.DayNumber)),
                ("enviro", HubTestActionRules.Bool(controller.IsDrivingEnviro)));
        }

        private static string SkipHoursCore(float deltaHours)
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionSkipHours, gateReason);

            var controller = DayNightController.Instance;
            if (controller == null)
                return Failure(ActionSkipHours, "DayNightController missing");

            var fromDay = controller.DayNumber;
            var fromHour = controller.CurrentHour;
            var rolled = HubTestActionRules.AddHours(fromDay, fromHour, deltaHours);

            if (rolled.day != fromDay)
                controller.SetDayNumber(rolled.day);
            controller.SetHour(rolled.hour);

            return HubTestActionRules.FormatResult(
                ActionSkipHours,
                ("delta", FormatFloat(deltaHours)),
                ("fromDay", HubTestActionRules.Number(fromDay)),
                ("fromHour", FormatFloat(fromHour)),
                ("day", HubTestActionRules.Number(controller.DayNumber)),
                ("hour", FormatFloat(controller.CurrentHour)),
                ("enviro", HubTestActionRules.Bool(controller.IsDrivingEnviro)));
        }

        private static string RecruitNearestSurvivorCore()
        {
            var gateReason = ResolveGateReason(out _);
            if (gateReason != null)
                return Failure(ActionRecruit, gateReason);

            var player = ResolvePlayer();
            if (player == null)
                return Failure(ActionRecruit, "no player unit");

            if (!UnitManager.HasInstance)
                return Failure(ActionRecruit, "UnitManager missing");

            var units = UnitManager.Instance.GetAllActiveUnits();
            var candidates = new List<Unit>(units.Count);
            var distances = new List<float>(units.Count);
            var playerPosition = player.transform.position;

            for (var i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (unit == null || ReferenceEquals(unit, player) || !unit.IsAlive)
                    continue;

                if (unit.Role is UnitRole.Player or UnitRole.SquadMember)
                    continue;

                if (unit.GetComponent<SurvivorController>() == null)
                    continue;

                candidates.Add(unit);
                distances.Add((unit.transform.position - playerPosition).sqrMagnitude);
            }

            var nearest = HubTestActionRules.NearestIndex(
                distances,
                RecruitRadius * RecruitRadius);
            if (nearest < 0)
                return Failure(ActionRecruit, "no survivor within 30 m");

            var npc = candidates[nearest];
            var recruited = RecruitService.TryRecruit(npc, out var reason);
            if (!recruited)
                return Failure(ActionRecruit,
                    (reason ?? "recruit refused") + " (nearest=" + npc.name + ")");

            return HubTestActionRules.FormatResult(
                ActionRecruit,
                ("recruited", "yes"),
                ("unit", npc.name),
                ("distance", FormatFloat(Mathf.Sqrt(distances[nearest]))));
        }
    }
}
#endif
