// HubTestActionRules.cs
// Pure rules behind the Development Hub "Play-mode test actions" buttons.
//
// NO UnityEngine and NO UnityEditor references live here on purpose: the gate message, the ring
// scatter, the deterministic gun pick, the reserve floor and the result formatting are exercised
// by EditMode NUnit tests and by the standalone rules-tests/RulesTests.csproj offline project,
// which compiles this file without a Unity installation.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Zombera.Editor
{
    /// <summary>
    ///     Unity-free rules for the hub's play-mode test actions. Keep every member deterministic
    ///     and free of engine types so the offline dotnet test can compile this file alone.
    /// </summary>
    public static class HubTestActionRules
    {
        public const string LogPrefix = "[HubTestActions]";
        public const string FailureMarker = "FAIL";
        public const string PlayingStateName = "Playing";
        public const int DefaultGunCap = 4;
        public const int DefaultReserveFloor = 120;
        public const int SpawnCandidateCount = 60;

        private static readonly float[] SpawnCandidateRadii = { 6f, 10f, 14f, 18f, 24f };

        /// <summary>
        ///     Why the play-mode actions are unavailable, or null when every gate is satisfied.
        /// </summary>
        public static string GateReason(bool isPlaying, bool hasGameManager, string stateName)
        {
            if (!isPlaying)
                return "Enter Play mode";

            if (!hasGameManager)
                return "GameManager missing";

            if (string.IsNullOrWhiteSpace(stateName))
                return "World state is unknown — wait for Playing";

            if (!string.Equals(stateName, PlayingStateName, StringComparison.Ordinal))
                return "World state is " + stateName + " — wait for Playing";

            return null;
        }

        /// <summary>
        ///     Deterministic scatter offset for <paramref name="index" /> of <paramref name="count" />:
        ///     the angle is <c>2π·index/count</c> and the radius alternates min, max, min, max…
        ///     Count 1 therefore lands at angle 0 on the inner radius.
        /// </summary>
        public static (float x, float z) RingOffset(int index, int count, float minRadius, float maxRadius)
        {
            if (count <= 0)
                return (0f, 0f);

            var safeIndex = index < 0 ? 0 : index % count;
            var inner = Math.Max(0f, Math.Min(minRadius, maxRadius));
            var outer = Math.Max(0f, Math.Max(minRadius, maxRadius));
            var angle = 2.0 * Math.PI * safeIndex / count;
            var radius = safeIndex % 2 == 0 ? inner : outer;

            return ((float)(Math.Cos(angle) * radius), (float)(Math.Sin(angle) * radius));
        }

        /// <summary>
        ///     Deterministic spawn candidate <paramref name="attempt" />: five rings at 6, 10, 14,
        ///     18 and 24 m, twelve angles per ring. Odd rings are rotated by half an angle step.
        ///     Attempts below 0 use attempt 0; attempts at or beyond 60 clamp to candidate 59.
        /// </summary>
        public static (float x, float z) SpawnCandidate(int attempt)
        {
            var safeAttempt = attempt < 0 ? 0 : attempt;
            if (safeAttempt >= SpawnCandidateCount)
                safeAttempt = SpawnCandidateCount - 1;

            const int anglesPerRing = 12;
            var ring = safeAttempt / anglesPerRing;
            var angleIndex = safeAttempt % anglesPerRing;
            var angle = 2.0 * Math.PI * angleIndex / anglesPerRing;
            if ((ring & 1) == 1)
                angle += Math.PI / anglesPerRing;

            var radius = SpawnCandidateRadii[ring];
            return ((float)(Math.Cos(angle) * radius), (float)(Math.Sin(angle) * radius));
        }

        /// <summary>
        ///     Distinct, non-empty firearm ids in ordinal order, capped at <paramref name="cap" />.
        /// </summary>
        public static IReadOnlyList<string> PickGunIds(IEnumerable<string> firearmItemIds, int cap)
        {
            var result = new List<string>();
            if (firearmItemIds == null || cap <= 0)
                return result;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in firearmItemIds)
            {
                if (string.IsNullOrWhiteSpace(id) || !seen.Add(id))
                    continue;

                result.Add(id);
            }

            result.Sort(StringComparer.Ordinal);
            if (result.Count > cap)
                result.RemoveRange(cap, result.Count - cap);

            return result;
        }

        /// <summary>The reserve floor rule: never lower a larger reserve, never return a negative one.</summary>
        public static int TargetReserve(int current, int floor)
        {
            return Math.Max(0, Math.Max(current, floor));
        }

        /// <summary>
        ///     Adds game hours across midnight. The day advances/retreats with the roll-over and is
        ///     clamped to 1, matching DayNightController.SetDayNumber's own minimum.
        /// </summary>
        public static (int day, float hour) AddHours(int day, float hour, float deltaHours)
        {
            var total = (double)hour + deltaHours;
            var dayShift = (int)Math.Floor(total / 24.0);
            var rolledHour = (float)(total - dayShift * 24.0);
            var rolledDay = day + dayShift;

            if (rolledHour >= 24f)
            {
                rolledHour -= 24f;
                rolledDay++;
            }

            if (rolledDay < 1)
                rolledDay = 1;

            return (rolledDay, Math.Max(0f, rolledHour));
        }

        /// <summary>Wanted stars after a delta, clamped to [0, max]. Long math avoids overflow.</summary>
        public static int ClampWantedStars(int current, int delta, int max)
        {
            var safeMax = Math.Max(0, max);
            var target = (long)current + delta;
            if (target < 0L) return 0;
            if (target > safeMax) return safeMax;
            return (int)target;
        }

        /// <summary>
        ///     Index of the smallest non-negative squared distance at or below the limit, or -1 when
        ///     none qualifies. Ties keep the first index.
        /// </summary>
        public static int NearestIndex(IReadOnlyList<float> squaredDistances, float maxSquaredDistance)
        {
            if (squaredDistances == null || squaredDistances.Count == 0)
                return -1;

            var bestIndex = -1;
            var bestDistance = maxSquaredDistance;

            for (var i = 0; i < squaredDistances.Count; i++)
            {
                var distance = squaredDistances[i];
                if (distance < 0f || distance > bestDistance)
                    continue;

                bestDistance = distance;
                bestIndex = i;
            }

            return bestIndex;
        }

        /// <summary>
        ///     Builds one <c>[HubTestActions] action key=value …</c> line. Values with whitespace or
        ///     quotes are quoted; null/empty becomes <c>none</c>.
        /// </summary>
        public static string FormatResult(string action, params (string Key, string Value)[] fields)
        {
            var builder = new StringBuilder(LogPrefix);
            builder.Append(' ').Append(action);

            if (fields == null)
                return builder.ToString();

            for (var i = 0; i < fields.Length; i++)
                builder.Append(' ').Append(fields[i].Key).Append('=').Append(Quote(fields[i].Value));

            return builder.ToString();
        }

        public static string Quote(string value)
        {
            if (string.IsNullOrEmpty(value))
                return "none";

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                if (c == ' ' || c == '\t' || c == '"')
                    return "\"" + value.Replace("\"", "'") + "\"";
            }

            return value;
        }

        public static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }

        public static string Bool(bool value)
        {
            return value ? "yes" : "no";
        }
    }
}
