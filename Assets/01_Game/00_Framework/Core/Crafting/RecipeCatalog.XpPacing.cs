// Per-skill XP pacing: top-level "xpPacing" block, resolved onto every RecipeDef at load.
// Absent block means 1 (legacy pace); an invalid value is a catalog error and keeps the fallback.
using System;
using System.Collections.Generic;

namespace Zombera.Crafting
{
    public sealed partial class RecipeCatalog
    {
        private const float LegacyXpPacing = 1f;

        /// <summary>Reads xpPacing["default"] plus one override per skill key; never throws.</summary>
        private static Dictionary<string, float> ReadXpPacing(
            Dictionary<string, object> root,
            List<string> errors)
        {
            var pacing = new Dictionary<string, float>(StringComparer.Ordinal);
            object raw;
            if (!root.TryGetValue("xpPacing", out raw) || raw == null)
            {
                return pacing;
            }

            var obj = raw as Dictionary<string, object>;
            if (obj == null)
            {
                errors.Add("catalog: field 'xpPacing' must be an object");
                return pacing;
            }

            foreach (var pair in obj)
            {
                if (!(pair.Value is double))
                {
                    errors.Add("catalog: xpPacing['" + pair.Key + "'] must be a number");
                    continue;
                }

                var value = (double)pair.Value;
                var single = (float)value;
                if (double.IsNaN(value) || double.IsInfinity(value) || value <= 0d ||
                    float.IsNaN(single) || float.IsInfinity(single) || single <= 0f)
                {
                    errors.Add("catalog: xpPacing['" + pair.Key + "'] must be > 0 and finite");
                    continue;
                }

                pacing[pair.Key] = single;
            }

            return pacing;
        }

        /// <summary>Skill-key override wins; otherwise the block's "default"; otherwise 1.</summary>
        private static float ResolveXpPacing(Dictionary<string, float> pacing, string skillKey)
        {
            float value;
            if (!string.IsNullOrEmpty(skillKey) && pacing.TryGetValue(skillKey, out value))
            {
                return value;
            }

            return pacing.TryGetValue("default", out value) ? value : LegacyXpPacing;
        }

        /// <summary>
        /// Reads "trivialFalloff":{"enabled":bool}. Absent block or absent key means enabled
        /// (legacy data). A present but non-boolean value is a catalog error and keeps enabled.
        /// </summary>
        private static bool ReadTrivialFalloffEnabled(
            Dictionary<string, object> root,
            List<string> errors)
        {
            object raw;
            if (!root.TryGetValue("trivialFalloff", out raw) || raw == null)
            {
                return true;
            }

            var obj = raw as Dictionary<string, object>;
            if (obj == null)
            {
                errors.Add("catalog: field 'trivialFalloff' must be an object");
                return true;
            }

            object enabled;
            if (!obj.TryGetValue("enabled", out enabled) || enabled == null)
            {
                return true;
            }

            if (!(enabled is bool))
            {
                errors.Add("catalog: trivialFalloff['enabled'] must be a boolean");
                return true;
            }

            return (bool)enabled;
        }
    }
}
