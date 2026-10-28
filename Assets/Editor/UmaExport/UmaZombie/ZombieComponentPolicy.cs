// Pure policy for the UMA zombie prefab assembler (design §3.3): the copy allow-list, the
// capsule maths and the one-line validation report. Editor-side only in the sense that the
// assembler calls it, but it has no UnityEditor reference and no native Unity API, so the
// offline NUnit harness compiles and tests it directly.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Stateless rules shared by <see cref="UmaZombiePrefabAssembler" /> and its tests: which template
    ///     components may be copied, how the root capsule is sized, and how a bake report line is laid out.
    /// </summary>
    public static class ZombieComponentPolicy
    {
        /// <summary>Lower clamp for the baked body's capsule height, in metres.</summary>
        public const float DefaultMinHeight = 1.2f;

        /// <summary>Upper clamp for the baked body's capsule height, in metres.</summary>
        public const float DefaultMaxHeight = 2.4f;

        /// <summary>Fixed capsule radius, in metres (matches the retopo prefabs' 0.3).</summary>
        public const float DefaultRadius = 0.3f;

        /// <summary>
        ///     The complete set copied from the zombie template's root. An explicit allow-list, never "copy
        ///     everything": <c>ZombieAppearance</c>, LODGroups and renderers must never come across.
        /// </summary>
        public static readonly string[] DefaultCopyTypeNames =
        {
            "Zombera.Characters.UnitController",
            "Zombera.Characters.UnitHealth",
            "Zombera.Characters.UnitCombat",
            "Zombera.Characters.UnitStats",
            "Zombera.Characters.Unit",
            "UnityEngine.AI.NavMeshAgent",
            "Zombera.AI.ZombieStateMachine",
            "Zombera.AI.ZombieAI",
            "Zombera.AI.ZombieAnimationController"
        };

        /// <summary>
        ///     True only for one of <see cref="DefaultCopyTypeNames" /> or an explicitly supplied extra full
        ///     type name. Comparison is ordinal (assembly-qualified and partial names do not match).
        /// </summary>
        public static bool ShouldCopy(string fullTypeName, IReadOnlyList<string> extraTypeNames)
        {
            if (string.IsNullOrEmpty(fullTypeName)) return false;
            if (Contains(DefaultCopyTypeNames, fullTypeName)) return true;
            return extraTypeNames != null && Contains(extraTypeNames, fullTypeName);
        }

        /// <summary>
        ///     Clamps the baked renderer height into the zombie range and derives the root capsule: height is
        ///     the clamped bounds height, centre is half that height (the body stands on the prefab origin)
        ///     and the radius is fixed at <see cref="DefaultRadius" />.
        /// </summary>
        public static void CapsuleFromBounds(
            float boundsHeight,
            float minHeight,
            float maxHeight,
            out float height,
            out float centreY,
            out float radius)
        {
            if (minHeight > maxHeight)
            {
                var swap = minHeight;
                minHeight = maxHeight;
                maxHeight = swap;
            }

            if (float.IsNaN(boundsHeight)) boundsHeight = minHeight;

            height = Mathf.Clamp(boundsHeight, minHeight, maxHeight);
            centreY = height * 0.5f;
            radius = DefaultRadius;
        }

        /// <summary>Clamps to the default 1.2–2.4 m range.</summary>
        public static void CapsuleFromBounds(
            float boundsHeight, out float height, out float centreY, out float radius)
        {
            CapsuleFromBounds(boundsHeight, DefaultMinHeight, DefaultMaxHeight, out height, out centreY, out radius);
        }

        /// <summary>
        ///     Formats the bake report's single validation line: required components present and missing,
        ///     the animator controller GUID, the bake's avatar state, the unique material count and the
        ///     triangle count per LOD level.
        /// </summary>
        public static string ValidationLine(
            IReadOnlyList<string> presentTypeNames,
            IReadOnlyList<string> missingTypeNames,
            string controllerGuid,
            bool avatarValid,
            bool avatarHumanoid,
            int materialCount,
            IReadOnlyList<int> trianglesPerLod)
        {
            var presentCount = presentTypeNames != null ? presentTypeNames.Count : 0;
            var missingCount = missingTypeNames != null ? missingTypeNames.Count : 0;

            var builder = new StringBuilder(220);
            builder.Append("components ")
                .Append(presentCount.ToString(CultureInfo.InvariantCulture))
                .Append('/')
                .Append((presentCount + missingCount).ToString(CultureInfo.InvariantCulture));
            builder.Append(" present=[");
            AppendNames(builder, presentTypeNames);
            builder.Append("] missing=[");
            AppendNames(builder, missingTypeNames);
            builder.Append("] controller=");
            builder.Append(string.IsNullOrEmpty(controllerGuid) ? "none" : controllerGuid);
            builder.Append(" avatar=").Append(AvatarState(avatarValid, avatarHumanoid));
            builder.Append(" materials=")
                .Append((materialCount < 0 ? 0 : materialCount).ToString(CultureInfo.InvariantCulture));
            builder.Append(" tris=[");
            AppendTriangles(builder, trianglesPerLod);
            builder.Append(']');
            return builder.ToString();
        }

        private static bool Contains(IReadOnlyList<string> names, string fullTypeName)
        {
            for (var i = 0; i < names.Count; i++)
            {
                if (string.Equals(names[i], fullTypeName, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        private static string AvatarState(bool avatarValid, bool avatarHumanoid)
        {
            if (!avatarValid) return "invalid";
            return avatarHumanoid ? "valid+Humanoid" : "valid+not-Humanoid";
        }

        private static void AppendNames(StringBuilder builder, IReadOnlyList<string> names)
        {
            if (names == null)
            {
                builder.Append("none");
                return;
            }

            var written = 0;
            for (var i = 0; i < names.Count; i++)
            {
                var name = names[i];
                if (string.IsNullOrEmpty(name)) continue;
                if (written > 0) builder.Append(',');
                builder.Append(name);
                written++;
            }

            if (written == 0) builder.Append("none");
        }

        private static void AppendTriangles(StringBuilder builder, IReadOnlyList<int> trianglesPerLod)
        {
            if (trianglesPerLod == null || trianglesPerLod.Count == 0)
            {
                builder.Append("none");
                return;
            }

            for (var i = 0; i < trianglesPerLod.Count; i++)
            {
                if (i > 0) builder.Append(',');
                builder.Append(trianglesPerLod[i].ToString(CultureInfo.InvariantCulture));
            }
        }
    }
}
