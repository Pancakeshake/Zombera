using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Zombera.UI.SettingsV2
{
    /// <summary>One read-only line on the Controls page: an action name and the keys it is bound to.</summary>
    public readonly struct GameplayBindingRow
    {
        public GameplayBindingRow(string actionName, string displayString)
        {
            ActionName = actionName;
            DisplayString = displayString;
        }

        public string ActionName { get; }
        public string DisplayString { get; }
    }

    /// <summary>
    ///     The one definition of the gameplay action map, plus the read-only projection the settings menu draws.
    /// </summary>
    /// <remarks>
    ///     WHY ONE CLASS FOR BOTH. The game used to build this map in <c>PlayerInputController</c>, while the
    ///     settings page had no access to it and said so. The map the player is actually using and the keys the
    ///     Controls page prints must come from one source, or the page becomes a typed-up key list that drifts the
    ///     first time a binding changes.
    ///     <para>
    ///         READING NEVER ENABLES INPUT. A menu-side map is created, the saved override JSON is applied to that
    ///         throwaway map, and only display strings are read from it. No action is enabled, so opening the page
    ///         cannot start consuming input while the game is paused.
    ///     </para>
    ///     <para>
    ///         The interaction/crouch/crawl keys stay explicit parameters because the controller exposes them as
    ///         serialized <see cref="Key" /> fields. The menu passes <see cref="Key.None" />, which selects the same
    ///         shipped fallbacks (E / C / Z) that the controller uses when those fields are unset.
    ///     </para>
    /// </remarks>
    public static class GameplayInputBindings
    {
        public const string DefaultMapName = "Gameplay";

        /// <summary>
        ///     Prefix of the PlayerPrefs key that holds the saved binding overrides. The map name is appended by
        ///     <see cref="BuildBindingOverridesPrefKey" />; callers must not rebuild this string themselves.
        /// </summary>
        private const string BindingOverridesPrefKey = "Zombera.Input.PlayerInputController.BindingOverrides";

        public const string PointerPosition = "PointerPosition";
        public const string LeftClick = "LeftClick";
        public const string RightClick = "RightClick";
        public const string Interact = "Interact";
        public const string Reload = "Reload";
        public const string SprintToggle = "SprintToggle";
        public const string CrouchToggle = "CrouchToggle";
        public const string CrawlToggle = "CrawlToggle";
        public const string WeightTraining = "WeightTraining";
        public const string SelectAll = "SelectAll";
        public const string AdditiveSelectionModifier = "AdditiveSelectionModifier";
        public const string SquadMoveCommand = "SquadMoveCommand";
        public const string SquadAttackCommand = "SquadAttackCommand";
        public const string SquadHoldCommand = "SquadHoldCommand";
        public const string SquadFollowCommand = "SquadFollowCommand";
        public const string SquadDefendCommand = "SquadDefendCommand";
        public const string BuildMenu = "BuildMenu";
        public const string BuildRotate = "BuildRotate";
        public const string RepairVehicle = "RepairVehicle";
        public const string FitArmour = "FitArmour";

        /// <summary>The PlayerPrefs key every binding override for this map is stored under.</summary>
        public static string BuildBindingOverridesPrefKey(string mapName)
        {
            return BindingOverridesPrefKey + "." + ResolveMapName(mapName);
        }

        /// <summary>
        ///     Builds (or fills an existing) gameplay map. This is the only place the default actions are defined;
        ///     both the live controller and the settings page call it.
        /// </summary>
        public static InputActionMap CreateGameplayMap(InputActionAsset asset, string mapName,
            Key interactKey, Key crouchKey, Key crawlKey)
        {
            var map = ResolveMap(asset, ResolveMapName(mapName));
            AddDefaultActions(map, interactKey, crouchKey, crawlKey);
            if (asset == null) StampStableBindingIds(map);
            return map;
        }

        /// <summary>Rows for the Controls page, in map order and with saved overrides applied.</summary>
        public static IReadOnlyList<GameplayBindingRow> ReadBindingRows()
        {
            return ReadBindingRows(Key.None, Key.None, Key.None);
        }

        /// <summary>Rows for the Controls page, with the controller's serialized keys supplying the defaults.</summary>
        public static IReadOnlyList<GameplayBindingRow> ReadBindingRows(Key interactKey, Key crouchKey, Key crawlKey)
        {
            var map = CreateGameplayMap(null, DefaultMapName, interactKey, crouchKey, crawlKey);
            ApplySavedOverrides(map);
            return BuildRows(map);
        }

        private static string ResolveMapName(string mapName)
        {
            return string.IsNullOrWhiteSpace(mapName) ? DefaultMapName : mapName.Trim();
        }

        private static InputActionMap ResolveMap(InputActionAsset asset, string mapName)
        {
            if (asset == null) return new InputActionMap(mapName);

            var existing = asset.FindActionMap(mapName, false);
            if (existing != null) return existing;

            var created = new InputActionMap(mapName);
            asset.AddActionMap(created);
            return created;
        }

        // Overrides load by binding id only, and a runtime map otherwise gets fresh random ids on every build.
        private static void StampStableBindingIds(InputActionMap map)
        {
            if (map == null) return;

            var actions = map.actions;
            for (var actionIndex = 0; actionIndex < actions.Count; actionIndex++)
            {
                var action = actions[actionIndex];
                if (action == null) continue;

                var bindings = action.bindings;
                for (var bindingIndex = 0; bindingIndex < bindings.Count; bindingIndex++)
                {
                    var binding = bindings[bindingIndex];
                    binding.id = StableBindingId(map.name, action.name, bindingIndex);
                    action.ChangeBinding(bindingIndex).To(binding);
                }
            }
        }

        private static Guid StableBindingId(string mapName, string actionName, int bindingIndex)
        {
            var key = mapName + "/" + actionName + "/" +
                      bindingIndex.ToString(CultureInfo.InvariantCulture);
            using (var md5 = MD5.Create())
            {
                return new Guid(md5.ComputeHash(Encoding.UTF8.GetBytes(key)));
            }
        }

        private static void AddDefaultActions(InputActionMap map, Key interactKey, Key crouchKey, Key crawlKey)
        {
            if (map == null) return;

            AddValueAction(map, PointerPosition, "Vector2", "<Mouse>/position");
            AddButtonAction(map, LeftClick, "<Mouse>/leftButton");
            AddButtonAction(map, RightClick, "<Mouse>/rightButton");
            AddButtonAction(map, Interact, ResolveKeyboardPathFromKey(interactKey, "<Keyboard>/e"));
            AddButtonAction(map, Reload, "<Keyboard>/r");
            AddButtonAction(map, SprintToggle, "<Keyboard>/leftShift", "<Keyboard>/rightShift");
            AddButtonAction(map, CrouchToggle, ResolveKeyboardPathFromKey(crouchKey, "<Keyboard>/c"));
            AddButtonAction(map, CrawlToggle, ResolveKeyboardPathFromKey(crawlKey, "<Keyboard>/z"));
            AddButtonAction(map, WeightTraining, "<Keyboard>/t");
            AddButtonAction(map, AdditiveSelectionModifier,
                "<Keyboard>/leftShift",
                "<Keyboard>/rightShift",
                "<Keyboard>/leftCtrl",
                "<Keyboard>/rightCtrl");

            AddButtonAction(map, SquadMoveCommand, "<Keyboard>/1");
            AddButtonAction(map, SquadAttackCommand, "<Keyboard>/2");
            AddButtonAction(map, SquadHoldCommand, "<Keyboard>/3");
            AddButtonAction(map, SquadFollowCommand, "<Keyboard>/4");
            AddButtonAction(map, SquadDefendCommand, "<Keyboard>/5");

            // Base building (PLAN §5.5). B was also read raw by the legacy Easy Build radial bridge and R by
            // Reload; both new actions are additive, and the placement host that reads them is OFF by
            // default until B3. R matches the legacy rotate key; Reload also reads raw R (CombatTargeting),
            // so enabling the host must gate Reload while build mode is active (PLAN §5.5, B3) - rebinding
            // BuildRotate alone cannot stop that read.
            AddButtonAction(map, BuildMenu, "<Keyboard>/b");
            AddButtonAction(map, BuildRotate, "<Keyboard>/r");

            // Vehicles: hold G to repair a damaged running car in direct control; hold J to fit an armour plate
            // to a nearby car (J because H is the horn).
            AddButtonAction(map, RepairVehicle, "<Keyboard>/g");
            AddButtonAction(map, FitArmour, "<Keyboard>/j");

            var selectAllAction = map.FindAction(SelectAll, false) ??
                                  map.AddAction(SelectAll, InputActionType.Button);

            if (selectAllAction.bindings.Count == 0)
            {
                selectAllAction.AddCompositeBinding("ButtonWithOneModifier")
                    .With("modifier", "<Keyboard>/leftCtrl")
                    .With("button", "<Keyboard>/a");
                selectAllAction.AddCompositeBinding("ButtonWithOneModifier")
                    .With("modifier", "<Keyboard>/rightCtrl")
                    .With("button", "<Keyboard>/a");
            }
        }

        private static bool HasBinding(InputAction action, string bindingPath)
        {
            if (action == null || string.IsNullOrWhiteSpace(bindingPath)) return false;

            var bindings = action.bindings;
            for (var i = 0; i < bindings.Count; i++)
            {
                if (string.Equals(bindings[i].path, bindingPath, StringComparison.OrdinalIgnoreCase)) return true;
            }

            return false;
        }

        private static InputAction AddButtonAction(InputActionMap map, string actionName, params string[] bindings)
        {
            var action = map.FindAction(actionName, false) ?? map.AddAction(actionName, InputActionType.Button);
            AddBindings(action, bindings);
            return action;
        }

        private static InputAction AddValueAction(InputActionMap map, string actionName, string expectedControlType,
            params string[] bindings)
        {
            var action = map.FindAction(actionName, false) ??
                         map.AddAction(actionName, InputActionType.Value, expectedControlType);
            AddBindings(action, bindings);
            return action;
        }

        private static void AddBindings(InputAction action, string[] bindings)
        {
            if (bindings == null) return;

            for (var i = 0; i < bindings.Length; i++)
            {
                var bindingPath = bindings[i];
                if (string.IsNullOrWhiteSpace(bindingPath)) continue;
                if (HasBinding(action, bindingPath)) continue;
                action.AddBinding(bindingPath);
            }
        }

        private static string ResolveKeyboardPathFromKey(Key key, string fallbackPath)
        {
            if (key == Key.None) return fallbackPath;

            if (key >= Key.A && key <= Key.Z)
            {
                var letter = key - Key.A;
                return "<Keyboard>/" + (char)('a' + letter);
            }

            if (key >= Key.Digit0 && key <= Key.Digit9)
            {
                var number = key - Key.Digit0;
                return "<Keyboard>/" + number;
            }

            switch (key)
            {
                case Key.LeftShift:
                    return "<Keyboard>/leftShift";
                case Key.RightShift:
                    return "<Keyboard>/rightShift";
                case Key.LeftCtrl:
                    return "<Keyboard>/leftCtrl";
                case Key.RightCtrl:
                    return "<Keyboard>/rightCtrl";
                case Key.Space:
                    return "<Keyboard>/space";
                case Key.Tab:
                    return "<Keyboard>/tab";
                case Key.Enter:
                    return "<Keyboard>/enter";
                case Key.Escape:
                    return "<Keyboard>/escape";
                default:
                    return fallbackPath;
            }
        }

        private static void ApplySavedOverrides(InputActionMap map)
        {
            var key = BuildBindingOverridesPrefKey(DefaultMapName);
            if (!PlayerPrefs.HasKey(key)) return;

            var overridesJson = PlayerPrefs.GetString(key, string.Empty);
            if (string.IsNullOrWhiteSpace(overridesJson)) return;

            try
            {
                map.LoadBindingOverridesFromJson(overridesJson);
            }
            catch (Exception exception)
            {
                // A corrupt preference must not take the settings page down with it.
                Debug.LogWarning("[GameplayInputBindings] Ignoring unreadable saved binding overrides: " +
                                 exception.Message);
            }
        }

        private static IReadOnlyList<GameplayBindingRow> BuildRows(InputActionMap map)
        {
            var rows = new List<GameplayBindingRow>(map.actions.Count);
            var actions = map.actions;

            for (var i = 0; i < actions.Count; i++)
            {
                var action = actions[i];
                if (action == null || string.IsNullOrWhiteSpace(action.name)) continue;
                if (action.name == PointerPosition) continue;

                var display = BuildDisplayString(action);
                rows.Add(new GameplayBindingRow(action.name, display.Length == 0 ? "Unbound" : display));
            }

            return rows;
        }

        /// <summary>
        ///     Composite-aware display text: one entry per top-level binding, including composites as one string,
        ///     with duplicate composite results collapsed.
        /// </summary>
        private static string BuildDisplayString(InputAction action)
        {
            var bindings = action.bindings;
            var parts = new List<string>(bindings.Count);

            for (var i = 0; i < bindings.Count; i++)
            {
                if (bindings[i].isPartOfComposite) continue;
                if (!bindings[i].isComposite && string.IsNullOrEmpty(bindings[i].path)) continue;

                var part = action.GetBindingDisplayString(i,
                    InputBinding.DisplayStringOptions.DontUseShortDisplayNames);
                if (string.IsNullOrEmpty(part) || parts.Contains(part)) continue;
                parts.Add(part);
            }

            return string.Join(" / ", parts);
        }
    }
}
