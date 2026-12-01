// GodotKeybindRemappingService.cs — G57 customizable keybind registry covering 24 Zombera
// gameplay actions with conflict detection + automatic swap, ResetToDefaults(), and atomic JSON
// persistence under A:\ZomberaTemp\worldsim-cache\keybinds-v1.json. Zero GPU, headless-safe.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed class GodotKeybindRemappingService
    {
        public const string DefaultSavePath = @"A:\ZomberaTemp\worldsim-cache\keybinds-v1.json";

        private sealed class KeybindFileDto
        {
            public int Version { get; set; } = 1;
            public List<KeybindOverrideDto> Bindings { get; set; } = new();
        }

        private sealed class KeybindOverrideDto
        {
            public string ActionId { get; set; } = string.Empty;
            public long BoundKey { get; set; }
            public long Modifiers { get; set; }
        }

        private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        private readonly Dictionary<string, KeybindActionEntry> _entries = new(StringComparer.Ordinal);
        private readonly List<KeybindActionEntry> _ordered = new(24);
        private readonly string _savePath;

        public int Count => _ordered.Count;
        public IReadOnlyList<KeybindActionEntry> AllBindings => _ordered;
        public string SavePath => _savePath;

        public GodotKeybindRemappingService(string savePathOverride = null)
        {
            _savePath = string.IsNullOrWhiteSpace(savePathOverride) ? DefaultSavePath : savePathOverride;
            RegisterDefaultActions();
        }

        private void RegisterDefaultActions()
        {
            _entries.Clear();
            _ordered.Clear();

            Add("MoveForward", Key.W);
            Add("MoveBack", Key.S);
            Add("MoveLeft", Key.A);
            Add("MoveRight", Key.D);
            Add("Interact", Key.F);
            Add("Loot", Key.E);
            Add("BuildMode", Key.B);
            Add("Demolish", Key.X);
            Add("Reload", Key.R);
            Add("Crouch", Key.C);
            Add("Vault", Key.Space);
            Add("MountHorse", Key.H);
            Add("K9Order", Key.J);
            Add("BoardBoat", Key.U);
            Add("RedPen", Key.F9);
            Add("WorldMap", Key.M);
            Add("SquadPanel", Key.F1);
            Add("Inventory", Key.I);
            Add("Craft", Key.K);
            Add("Missions", Key.F6);
            Add("Jobs", Key.F7);
            Add("Factions", Key.F8);
            Add("Takedown", Key.V);
            Add("Pickpocket", Key.T);
            Add("Pause", Key.Escape);
        }

        private void Add(string actionId, Key defaultKey, KeyModifierMask modifiers = 0)
        {
            var entry = new KeybindActionEntry(actionId, defaultKey, modifiers);
            _entries[actionId] = entry;
            _ordered.Add(entry);
        }

        public bool TryGetBinding(string actionId, out KeybindActionEntry entry) =>
            _entries.TryGetValue(actionId ?? string.Empty, out entry);

        public Key GetBoundKey(string actionId) =>
            _entries.TryGetValue(actionId ?? string.Empty, out var entry) ? entry.BoundKey : Key.None;

        public string FindConflict(string excludeActionId, Key key, KeyModifierMask modifiers = 0)
        {
            if (key == Key.None) return null;
            for (int i = 0; i < _ordered.Count; i++)
            {
                var e = _ordered[i];
                if (e.ActionId == excludeActionId) continue;
                if (e.BoundKey == key && e.Modifiers == modifiers) return e.ActionId;
            }
            return null;
        }

        /// <summary>Remaps actionId to newKey; if another action uses that chord, swaps them atomically.</summary>
        public bool RemapAction(
            string actionId, Key newKey, out string swappedWithActionId, KeyModifierMask modifiers = 0)
        {
            swappedWithActionId = null;
            if (newKey == Key.None || !_entries.TryGetValue(actionId ?? string.Empty, out var target))
                return false;

            Key prevKey = target.BoundKey;
            KeyModifierMask prevMods = target.Modifiers;
            if (prevKey == newKey && prevMods == modifiers) return true;

            string conflictId = FindConflict(actionId, newKey, modifiers);
            if (conflictId != null && _entries.TryGetValue(conflictId, out var conflictEntry))
            {
                conflictEntry.BoundKey = prevKey;
                conflictEntry.Modifiers = prevMods;
                swappedWithActionId = conflictId;
            }

            target.BoundKey = newKey;
            target.Modifiers = modifiers;
            return true;
        }

        public bool MatchesEvent(string actionId, InputEventKey keyEvent)
        {
            if (keyEvent == null || !_entries.TryGetValue(actionId ?? string.Empty, out var entry))
                return false;
            if (keyEvent.Keycode != entry.BoundKey) return false;
            KeyModifierMask activeMods = ExtractModifiers(keyEvent);
            return activeMods == entry.Modifiers;
        }

        private static KeyModifierMask ExtractModifiers(InputEventKey e)
        {
            KeyModifierMask mask = 0;
            if (e.CtrlPressed) mask |= KeyModifierMask.MaskCtrl;
            if (e.ShiftPressed) mask |= KeyModifierMask.MaskShift;
            if (e.AltPressed) mask |= KeyModifierMask.MaskAlt;
            return mask;
        }

        public void ResetToDefaults()
        {
            for (int i = 0; i < _ordered.Count; i++)
            {
                _ordered[i].BoundKey = _ordered[i].DefaultKey;
                _ordered[i].Modifiers = 0;
            }
        }

        public bool SaveToDisk(string pathOverride = null)
        {
            string targetPath = string.IsNullOrWhiteSpace(pathOverride) ? _savePath : pathOverride;
            try
            {
                string dir = Path.GetDirectoryName(targetPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                var dto = new KeybindFileDto();
                for (int i = 0; i < _ordered.Count; i++)
                {
                    var e = _ordered[i];
                    dto.Bindings.Add(new KeybindOverrideDto
                    {
                        ActionId = e.ActionId,
                        BoundKey = (long)e.BoundKey,
                        Modifiers = (long)e.Modifiers
                    });
                }

                string json = JsonSerializer.Serialize(dto, JsonOptions);
                string tmpPath = targetPath + ".tmp";
                File.WriteAllText(tmpPath, json);
                File.Move(tmpPath, targetPath, overwrite: true);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public bool LoadFromDisk(string pathOverride = null)
        {
            string targetPath = string.IsNullOrWhiteSpace(pathOverride) ? _savePath : pathOverride;
            if (!File.Exists(targetPath)) return false;

            try
            {
                string json = File.ReadAllText(targetPath);
                var dto = JsonSerializer.Deserialize<KeybindFileDto>(json);
                if (dto?.Bindings == null) return false;

                ResetToDefaults();
                for (int i = 0; i < dto.Bindings.Count; i++)
                {
                    var b = dto.Bindings[i];
                    if (string.IsNullOrEmpty(b.ActionId) || !_entries.TryGetValue(b.ActionId, out var entry))
                        continue;
                    var key = (Key)b.BoundKey;
                    if (key == Key.None) continue;
                    entry.BoundKey = key;
                    entry.Modifiers = (KeyModifierMask)b.Modifiers;
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
