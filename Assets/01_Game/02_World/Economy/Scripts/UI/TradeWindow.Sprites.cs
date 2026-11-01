// One sprite lookup for the whole window: serialized overrides first, the Resources catalog second,
// plain-colour fallback with a single warning. The catalog is loaded once; nothing is loaded per frame.
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Zombera.World.Economy.UI
{
    public sealed partial class TradeWindow
    {
        [SerializeField] private Sprite[] _spriteOverrides = null;
        private readonly Dictionary<string, Sprite> _spriteCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);
        private TradeWindowSpriteCatalog _spriteCatalog;
        private bool _catalogLoaded;
        private bool _missingSpriteLogged;

        /// <summary>Only the window/panel/header/divider/scrollbar art resizes; everything else is fixed-size.</summary>
        private static bool IsSlicedSprite(string spriteName)
        {
            switch (spriteName)
            {
                case "Trade_Window_Large":
                case "Trade_Window_Medium":
                case "Trade_Frame_Title_L":
                case "Trade_Bar_Header_A":
                case "Trade_Bar_Header_B":
                case "Trade_Divider_Long":
                case "Trade_Scrollbar_A":
                    return true;
                default:
                    return false;
            }
        }

        private Image MakeImage(string name, Transform parent, string spriteName, Color fallback)
        {
            var rect = MakeRect(name, parent);
            var image = rect.gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.type = IsSlicedSprite(spriteName) ? Image.Type.Sliced : Image.Type.Simple;
            var sprite = GetSprite(spriteName);
            if (sprite != null)
            {
                image.sprite = sprite;
                image.color = Color.white;
            }
            else
            {
                image.color = fallback;
            }

            return image;
        }

        private Sprite GetSprite(string spriteName)
        {
            if (string.IsNullOrEmpty(spriteName)) return null;
            if (_spriteCache.TryGetValue(spriteName, out var cached)) return cached;

            var sprite = FindOverride(spriteName);
            if (sprite == null) sprite = FindInCatalog(spriteName);
            _spriteCache[spriteName] = sprite;
            if (sprite == null) LogMissingOnce();
            return sprite;
        }

        private Sprite FindOverride(string spriteName)
        {
            if (_spriteOverrides == null) return null;
            for (var i = 0; i < _spriteOverrides.Length; i++)
            {
                var sprite = _spriteOverrides[i];
                if (sprite != null && string.Equals(sprite.name, spriteName, StringComparison.Ordinal)) return sprite;
            }

            return null;
        }

        private Sprite FindInCatalog(string spriteName)
        {
            if (!_catalogLoaded)
            {
                _catalogLoaded = true;
                _spriteCatalog = TradeWindowSpriteCatalog.Load();
            }

            return _spriteCatalog != null ? _spriteCatalog.Find(spriteName) : null;
        }

        private void SetButtonSprite(Image image, string spriteName, Color fallback)
        {
            if (image == null) return;

            var sprite = GetSprite(spriteName);
            if (sprite != null)
            {
                image.sprite = sprite;
                image.color = Color.white;
                return;
            }

            image.sprite = null;
            image.color = fallback;
        }

        private void SetImage(Image image, string spriteName, Color fallback)
        {
            if (image == null) return;

            var sprite = GetSprite(spriteName);
            image.sprite = sprite;
            image.color = sprite != null ? Color.white : fallback;
        }

        /// <summary>Sprite: white when enabled, grey when disabled. Fallback colour dims in place.</summary>
        private static Color Tinted(Image image, Color fallback, bool enabled)
        {
            if (image != null && image.sprite != null) return enabled ? Color.white : DisabledTint;
            if (enabled) return fallback;
            return new Color(fallback.r * 0.45f, fallback.g * 0.45f, fallback.b * 0.45f, fallback.a);
        }

        private void LogMissingOnce()
        {
            if (_missingSpriteLogged) return;
            _missingSpriteLogged = true;
            Debug.LogWarning("[Economy] TradeWindow could not resolve its HUD sprites through '"
                + TradeWindowSpriteCatalog.ResourcesPath + "'; drawing plain-colour fallbacks.");
        }
    }
}
