using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Zombera.UI.SettingsV2;
using Zombera.Systems;
using Zombera.UI.Menus;

namespace Zombera.Tests.Menus
{
    /// <summary>
    ///     The Controls page must be a projection of the gameplay action map, not a typed-up key list. These tests
    ///     pin the shared builder, the saved-override read path, the catalogue, and the one-prefab rule.
    /// </summary>
    public sealed class SettingsControlsTests
    {
        private const string PausePrefabPath =
            "Assets/02_Shared/Prefabs/Systems/UI/Menus/PauseMenuPanel.prefab";
        private const string MainMenuPrefabPath =
            "Assets/02_Shared/Prefabs/Systems/UI/Menus/MainMenu.prefab";
        private const string ModernPrefabPath =
            "Assets/01_Game/08_UI/Prefabs/SettingsPanel_Modern.prefab";

        private bool _hadOverrides;
        private string _savedOverrides;

        [SetUp]
        public void SetUp()
        {
            var key = GameplayInputBindings.BuildBindingOverridesPrefKey(GameplayInputBindings.DefaultMapName);
            _hadOverrides = PlayerPrefs.HasKey(key);
            _savedOverrides = _hadOverrides ? PlayerPrefs.GetString(key, string.Empty) : string.Empty;
            PlayerPrefs.DeleteKey(key);
        }

        [TearDown]
        public void TearDown()
        {
            var key = GameplayInputBindings.BuildBindingOverridesPrefKey(GameplayInputBindings.DefaultMapName);
            if (_hadOverrides)
                PlayerPrefs.SetString(key, _savedOverrides);
            else
                PlayerPrefs.DeleteKey(key);
        }

        [Test]
        public void SharedMapContainsEveryPlayerActionName_AndInteractDefaultsToE()
        {
            var map = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.None, Key.None, Key.None);
            try
            {
                var names = PlayerActionNames();
                Assert.Greater(names.Count, 10, "the constant list should describe the whole map");

                for (var i = 0; i < names.Count; i++)
                {
                    Assert.IsNotNull(map.FindAction(names[i], false),
                        "shared map is missing action '" + names[i] + "'");
                }

                var rows = GameplayInputBindings.ReadBindingRows();
                var interact = rows.First(row => row.ActionName == GameplayInputBindings.Interact);
                Assert.AreEqual("E", interact.DisplayString);
            }
            finally
            {
                map.Disable();
            }
        }

        [Test]
        public void SavedOverrideChangesTheDisplayedInteractBinding()
        {
            var map = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.None, Key.None, Key.None);
            try
            {
                var interact = map.FindAction(GameplayInputBindings.Interact, false);
                Assert.IsNotNull(interact);

                interact.ApplyBindingOverride(0, "<Keyboard>/t");
                var json = map.SaveBindingOverridesAsJson();
                Assert.IsFalse(string.IsNullOrWhiteSpace(json));

                PlayerPrefs.SetString(
                    GameplayInputBindings.BuildBindingOverridesPrefKey(GameplayInputBindings.DefaultMapName), json);

                var rows = GameplayInputBindings.ReadBindingRows();
                var row = rows.First(item => item.ActionName == GameplayInputBindings.Interact);
                Assert.AreEqual("T", row.DisplayString,
                    "the menu must read the saved overrides, not a typed-up default");
            }
            finally
            {
                map.Disable();
            }
        }

        [Test]
        public void CreateGameplayMapStampsTheSameBindingIdsOnEveryBuild()
        {
            var first = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.None, Key.None, Key.None);
            var second = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.None, Key.None, Key.None);
            try
            {
                var firstIds = BindingIds(first);
                var secondIds = BindingIds(second);

                CollectionAssert.AreEqual(firstIds, secondIds,
                    "a rebuilt runtime map must reuse the same binding ids");
                Assert.AreEqual(BindingCount(first), firstIds.Count,
                    "the id list must include composite heads and their parts");
            }
            finally
            {
                first.Disable();
                second.Disable();
            }
        }

        [Test]
        public void CreateGameplayMapStampsUniqueNonEmptyBindingIds()
        {
            var map = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.None, Key.None, Key.None);
            try
            {
                var ids = BindingIds(map);
                Assert.IsFalse(ids.Any(id => id == Guid.Empty), "no stamped binding id may be Guid.Empty");
                Assert.AreEqual(ids.Count, ids.Distinct().Count(), "binding ids within one map must be unique");
            }
            finally
            {
                map.Disable();
            }
        }

        [Test]
        public void InteractKeyChangeLeavesEveryBindingIdUnchanged()
        {
            var defaultMap = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.None, Key.None, Key.None);
            var remappedMap = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.T, Key.None, Key.None);
            try
            {
                CollectionAssert.AreEqual(BindingIds(defaultMap), BindingIds(remappedMap),
                    "binding ids must not depend on the serialized interact key");

                var interact = remappedMap.FindAction(GameplayInputBindings.Interact, false);
                Assert.IsNotNull(interact);
                Assert.AreEqual("<Keyboard>/t", interact.bindings[0].path);
            }
            finally
            {
                defaultMap.Disable();
                remappedMap.Disable();
            }
        }

        [Test]
        public void SelectAllCompositeStructureSurvivesStableIdStamping()
        {
            var map = GameplayInputBindings.CreateGameplayMap(null, GameplayInputBindings.DefaultMapName,
                Key.None, Key.None, Key.None);
            try
            {
                var selectAll = map.FindAction(GameplayInputBindings.SelectAll, false);
                Assert.IsNotNull(selectAll);
                var bindings = selectAll.bindings;
                Assert.AreEqual(6, bindings.Count, "SelectAll should have two composite heads with two parts each");

                for (var compositeIndex = 0; compositeIndex < 2; compositeIndex++)
                {
                    var start = compositeIndex * 3;
                    Assert.IsTrue(bindings[start].isComposite);
                    Assert.IsFalse(bindings[start].isPartOfComposite);
                    Assert.AreEqual("ButtonWithOneModifier", bindings[start].name);

                    Assert.IsTrue(bindings[start + 1].isPartOfComposite);
                    Assert.AreEqual("modifier", bindings[start + 1].name);
                    Assert.AreEqual(compositeIndex == 0 ? "<Keyboard>/leftCtrl" : "<Keyboard>/rightCtrl",
                        bindings[start + 1].path);

                    Assert.IsTrue(bindings[start + 2].isPartOfComposite);
                    Assert.AreEqual("button", bindings[start + 2].name);
                    Assert.AreEqual("<Keyboard>/a", bindings[start + 2].path);
                }
            }
            finally
            {
                map.Disable();
            }
        }

        [Test]
        public void CatalogControlsRowsMatchTheSharedMapOneForOne_MinusPointerPosition()
        {
            var catalog = BuildCatalog();
            var controls = catalog
                .Where(item => item.Category == SettingCategory.Controls && !string.IsNullOrEmpty(item.ActionName))
                .ToList();
            var mapRows = GameplayInputBindings.ReadBindingRows();

            Assert.AreEqual(mapRows.Count, controls.Count);
            Assert.IsFalse(controls.Any(item => item.ActionName == GameplayInputBindings.PointerPosition));

            for (var i = 0; i < mapRows.Count; i++)
            {
                Assert.AreEqual(mapRows[i].ActionName, controls[i].ActionName);
                Assert.AreEqual(mapRows[i].DisplayString, controls[i].ValueText);
                Assert.AreEqual(SettingType.ReadOnly, controls[i].Type);
                Assert.AreEqual(SettingId.Controls, controls[i].Key);
            }

            var interact = controls.First(item => item.ActionName == GameplayInputBindings.Interact);
            StringAssert.Contains("Talk to People", interact.Title);
        }

        [Test]
        public void PauseAndMainMenuSettingsControllersComeFromTheSameSourcePrefab()
        {
            var pause = AssetDatabase.LoadAssetAtPath<GameObject>(PausePrefabPath);
            var mainMenu = AssetDatabase.LoadAssetAtPath<GameObject>(MainMenuPrefabPath);
            Assert.IsNotNull(pause);
            Assert.IsNotNull(mainMenu);

            var pauseController = pause.GetComponentInChildren<SettingsPageController>(true);
            var mainController = mainMenu.GetComponentInChildren<SettingsPageController>(true);
            Assert.IsNotNull(pauseController);
            Assert.IsNotNull(mainController);

            var pauseSource = PrefabUtility.GetCorrespondingObjectFromSource(pauseController);
            var mainSource = PrefabUtility.GetCorrespondingObjectFromSource(mainController);

            Assert.IsNotNull(pauseSource,
                "PauseMenuPanel still owns a local SettingsPanel; run PauseSettingsUnify.Apply() first.");
            Assert.IsNotNull(mainSource);
            Assert.AreEqual(mainSource, pauseSource);
            Assert.AreEqual(ModernPrefabPath, AssetDatabase.GetAssetPath(pauseSource));
        }

        [Test]
        public void PauseMenuControllersSettingsPanelIsSerializedInTheSavedPrefab()
        {
            var pause = AssetDatabase.LoadAssetAtPath<GameObject>(PausePrefabPath);
            Assert.IsNotNull(pause);

            var controller = pause.GetComponentInChildren<PauseMenuController>(true);
            Assert.IsNotNull(controller);

            var serialized = new SerializedObject(controller);
            var field = serialized.FindProperty("settingsPanel");
            Assert.IsNotNull(field);
            Assert.IsNotNull(field.objectReferenceValue,
                "PauseMenuController.settingsPanel must point at the nested settings page");
            Assert.IsInstanceOf<SettingsPageController>(field.objectReferenceValue);
        }

        [Test]
        public void ReadOnlySegmentedValueIsNeutralAndNotClickable()
        {
            var root = new GameObject("SettingsSegmentedControlTest", typeof(RectTransform));
            try
            {
                var textType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
                Assert.IsNotNull(textType, "Unity.TextMeshPro must be loaded for this test");

                var container = new GameObject("Segments", typeof(RectTransform));
                container.transform.SetParent(root.transform, false);

                var template = new GameObject("SegmentTemplate", typeof(RectTransform), typeof(Button), typeof(Image));
                template.transform.SetParent(container.transform, false);

                var templateLabel = new GameObject("Label", typeof(RectTransform));
                templateLabel.transform.SetParent(template.transform, false);
                templateLabel.AddComponent(textType);

                var control = root.AddComponent<SettingsSegmentedControl>();
                var serialized = new SerializedObject(control);
                var containerField = serialized.FindProperty("_container");
                var templateField = serialized.FindProperty("_segmentTemplate");
                Assert.IsNotNull(containerField);
                Assert.IsNotNull(templateField);

                containerField.objectReferenceValue = container.GetComponent<RectTransform>();
                templateField.objectReferenceValue = template.GetComponent<Button>();
                serialized.ApplyModifiedPropertiesWithoutUndo();

                // ConfigureReadOnly rebuilds once; a second Configure call would defer-destroy this segment.
                control.ConfigureReadOnly("E");

                var segment = container.transform.Find("Segment0");
                Assert.IsNotNull(segment, "ConfigureReadOnly should create one visible segment");

                var button = segment.GetComponent<Button>();
                var image = segment.GetComponent<Image>();
                var label = segment.GetComponentInChildren(textType, true);
                Assert.IsNotNull(button);
                Assert.IsNotNull(image);
                Assert.IsNotNull(label);

                var textProperty = textType.GetProperty("text", BindingFlags.Public | BindingFlags.Instance);
                Assert.IsNotNull(textProperty, "TextMeshProUGUI.text was not found");
                var selectedFill = serialized.FindProperty("_selectedFill").colorValue;

                Assert.AreEqual("E", (string)textProperty.GetValue(label));
                Assert.IsFalse(button.enabled, "a read-only value must take no click or hover");
                Assert.AreNotEqual(selectedFill, image.color,
                    "a read-only value must not wear the selected-choice fill");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static List<Guid> BindingIds(InputActionMap map)
        {
            var ids = new List<Guid>();
            var actions = map.actions;
            for (var actionIndex = 0; actionIndex < actions.Count; actionIndex++)
            {
                var bindings = actions[actionIndex].bindings;
                for (var bindingIndex = 0; bindingIndex < bindings.Count; bindingIndex++)
                {
                    ids.Add(bindings[bindingIndex].id);
                }
            }

            return ids;
        }

        private static int BindingCount(InputActionMap map)
        {
            var count = 0;
            var actions = map.actions;
            for (var actionIndex = 0; actionIndex < actions.Count; actionIndex++)
            {
                count += actions[actionIndex].bindings.Count;
            }

            return count;
        }

        [Test]
        public void ResetButtonIsWiredAndSaysItResetsSettings()
        {
            var modern = AssetDatabase.LoadAssetAtPath<GameObject>(ModernPrefabPath);
            Assert.IsNotNull(modern);

            var page = modern.GetComponentInChildren<SettingsPageController>(true);
            Assert.IsNotNull(page);

            var button = new SerializedObject(page).FindProperty("_resetButton").objectReferenceValue as Button;
            Assert.IsNotNull(button, "SettingsPageController._resetButton must point at the Reset button");
            Assert.AreEqual("ResetButton", button.gameObject.name);

            // It resets GameSettings only, not saved key overrides, so the label must not promise more.
            var textType = Type.GetType("TMPro.TextMeshProUGUI, Unity.TextMeshPro");
            Assert.IsNotNull(textType, "Unity.TextMeshPro must be loaded for this test");
            var label = button.GetComponentInChildren(textType, true);
            Assert.IsNotNull(label);
            Assert.AreEqual("RESET SETTINGS",
                (string)textType.GetProperty("text", BindingFlags.Public | BindingFlags.Instance).GetValue(label));
        }

        private static List<string> PlayerActionNames()
        {
            var names = new List<string>(20);
            var fields = typeof(PlayerInputController).GetFields(BindingFlags.Public | BindingFlags.Static);
            for (var i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (!field.IsLiteral || field.IsInitOnly) continue;
                if (field.FieldType != typeof(string)) continue;
                if (!field.Name.StartsWith("InputActionName", StringComparison.Ordinal)) continue;
                names.Add((string)field.GetRawConstantValue());
            }

            return names;
        }

        private static List<SettingItemData> BuildCatalog()
        {
            var method = typeof(SettingsPageController).GetMethod("BuildSettingsCatalog",
                BindingFlags.NonPublic | BindingFlags.Static);
            Assert.IsNotNull(method, "SettingsPageController.BuildSettingsCatalog was not found");
            return (List<SettingItemData>)method.Invoke(null, null);
        }
    }
}
