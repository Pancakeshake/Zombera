#if UNITY_EDITOR
// WorldHudV3Skin.Spec.cs
//
// The JsonUtility shape of tools/icon-sheet/hud_layout.json, and the context every mapping helper writes
// through. Nothing here touches Unity's scene graph.

using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Zombera.Editor.HudPreview
{
    [Serializable]
    public sealed class WorldHudV3Design
    {
        public int width;
        public int height;
    }

    [Serializable]
    public sealed class WorldHudV3Element
    {
        public string name;
        public string sprite;
        public float x;
        public float y;
        public float w;
        public float h;
        public float rot;
        public int order;
        public string group;
        public bool button;
        public string color;
        public string text;
        public float fontSize;
        public string align;
        public bool bold;
        public string anchor;
    }

    [Serializable]
    public sealed class WorldHudV3Layout
    {
        public WorldHudV3Design design;
        public WorldHudV3Element[] elements;

        public static WorldHudV3Layout Load(string fullPath)
        {
            if (!File.Exists(fullPath)) return null;
            var spec = JsonUtility.FromJson<WorldHudV3Layout>(File.ReadAllText(fullPath));
            return spec == null || spec.elements == null || spec.elements.Length == 0 ? null : spec;
        }

        /// <summary>
        ///     The anchor rule from the brief, used only when the parallel job has not written one.
        /// </summary>
        public static string AnchorOf(WorldHudV3Element element)
        {
            if (element == null) return "BL";
            if (!string.IsNullOrEmpty(element.anchor)) return element.anchor;

            var name = element.name ?? string.Empty;
            if (name.StartsWith("Tab_", StringComparison.Ordinal)) return "TL";
            if (name == "Pause" || name.StartsWith("Speed", StringComparison.Ordinal)) return "TR";
            if (name == "Clock") return "BR";
            if (name.StartsWith("Card", StringComparison.Ordinal)) return "B";
            if (name == "Backplate_Top") return "TS";
            if (name == "Backplate_Bottom" || name == "DecorativePlate") return "BS";
            if (name == "Backdrop_World") return "FILL";
            return "BL";
        }
    }

    /// <summary>One run's write-through state: the report, the cache, and the sprite lookups.</summary>
    internal sealed class PatchContext
    {
        public readonly GameObject Root;
        public readonly WorldHudV3Layout Spec;
        public readonly Dictionary<string, WorldHudV3Element> Elements = new(StringComparer.Ordinal);
        public readonly List<string> Changes = new(256);
        public readonly List<string> Errors = new(32);
        public readonly List<string> Notes = new(32);
        public readonly HashSet<string> Mapped = new(StringComparer.Ordinal);
        public readonly HashSet<string> Created = new(StringComparer.Ordinal);
        public readonly float ScaleX;
        public readonly float ScaleY;

        private readonly Dictionary<string, Sprite> _sprites = new(StringComparer.Ordinal);
        private readonly HashSet<string> _missingSprites = new(StringComparer.Ordinal);

        public PatchContext(GameObject root, WorldHudV3Layout spec)
        {
            Root = root;
            Spec = spec;
            ScaleX = 1920f / spec.design.width;
            ScaleY = 1080f / spec.design.height;

            foreach (var element in spec.elements)
                if (element != null && !string.IsNullOrEmpty(element.name))
                    Elements[element.name] = element;
        }

        public Transform Find(string path)
        {
            return Root.transform.Find(path);
        }

        public WorldHudV3Element Element(string name)
        {
            if (Elements.TryGetValue(name, out var element)) return element;
            Error("missing v3 element: " + name);
            return null;
        }

        public Sprite Sprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            var sprite = TrySprite(name);
            if (sprite != null) return sprite;

            Error("missing sprite: " + WorldHudV3Skin.SpriteFolder + "/" + name + ".png");
            return null;
        }

        /// <summary>Looks a sprite up WITHOUT recording an error; used for an optional state variant.</summary>
        public Sprite TrySprite(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            if (_sprites.TryGetValue(name, out var cached)) return cached;
            if (_missingSprites.Contains(name)) return null;

            var path = WorldHudV3Skin.SpriteFolder + "/" + name + ".png";
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite != null)
            {
                _sprites[name] = sprite;
                return sprite;
            }

            _missingSprites.Add(name);
            return null;
        }

        public void Error(string message)
        {
            if (!Errors.Contains(message)) Errors.Add(message);
        }

        /// <summary>An open item or limitation that must NOT block Apply.</summary>
        public void Note(string message)
        {
            if (!Notes.Contains(message)) Notes.Add(message);
        }

        public void Change(string path, string field, string before, string after)
        {
            if (string.Equals(before, after, StringComparison.Ordinal)) return;
            Changes.Add(Display(path) + " | " + field + " | " + before + " -> " + after);
            Mapped.Add(path);
        }

        public void Create(string path, string kind, string after)
        {
            Changes.Add(Display(path) + " | CREATE " + kind + " | (absent) -> " + after);
            Created.Add(path);
            Mapped.Add(path);
        }

        public string Display(string path)
        {
            return string.IsNullOrEmpty(path) ? "WorldHUDCanvas" : "WorldHUDCanvas/" + path;
        }
    }
}
#endif
