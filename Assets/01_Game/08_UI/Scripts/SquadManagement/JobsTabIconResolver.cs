// One-time name -> Sprite lookup for the Jobs tab. The HUD wears serialized sprite references (the
// same route JobsTabController's _columnGlyphSprites/_chipSprite already use), so that list is tried
// first. In the editor the HUD preview folder is a named-art fallback, which is how WorldHudV3Skin
// resolves the same names. Every hit and every miss is cached, so Build() does the work and refresh
// only reads fields.
using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.UI.SquadManagement
{
    /// <summary>Caches a name lookup over the tab's serialized sprites and warns once per missing name.</summary>
    internal sealed class JobsTabIconResolver
    {
        private readonly Sprite[] _serialized;
        private readonly Dictionary<string, Sprite> _resolved = new(StringComparer.Ordinal);
        private readonly HashSet<string> _missing = new(StringComparer.Ordinal);

        public JobsTabIconResolver(Sprite[] serialized)
        {
            _serialized = serialized;
        }

        public Sprite Resolve(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            if (_resolved.TryGetValue(name, out var cached))
            {
                return cached;
            }

            if (_missing.Contains(name))
            {
                return null;
            }

            var sprite = FindSerialized(name) ?? LoadFromProject(name);
            if (sprite != null)
            {
                _resolved[name] = sprite;
                return sprite;
            }

            _missing.Add(name);
            Debug.LogWarning("[JobsTabController] HUD icon sprite '" + name +
                             "' was not found; falling back to the existing text.");
            return null;
        }

        private Sprite FindSerialized(string name)
        {
            if (_serialized == null)
            {
                return null;
            }

            for (var i = 0; i < _serialized.Length; i++)
            {
                var sprite = _serialized[i];
                if (sprite != null && string.Equals(sprite.name, name, StringComparison.Ordinal))
                {
                    return sprite;
                }
            }

            return null;
        }

        private static Sprite LoadFromProject(string name)
        {
#if UNITY_EDITOR
            return AssetDatabase.LoadAssetAtPath<Sprite>(JobsTabIconNames.SpriteFolder + "/" + name + ".png");
#else
            return null;
#endif
        }
    }
}
