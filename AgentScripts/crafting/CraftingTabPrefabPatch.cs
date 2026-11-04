// C5 prefab patch for the Unity slot. Run through:
//   unity command run_script --file AgentScripts/crafting/CraftingTabPrefabPatch.cs --entry Report
//   unity command run_script --file AgentScripts/crafting/CraftingTabPrefabPatch.cs --entry Run
// Only CraftingTab.prefab is edited (LoadPrefabContents / SaveAsPrefabAsset); no scene, no SaveAssets.
// Idempotent by object name, and every field assignment is reported so a dry run lists the work.
using System;
using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI.SquadManagement;

namespace Zombera.AgentScripts
{
    public static class CraftingTabPrefabPatch
    {
        private const string PrefabPath = "Assets/01_Game/08_UI/Prefabs/CraftingTab.prefab";
        private const string SpriteFolder = "Assets/02_Shared/Art/UI/HudPreview/Sprites";
        private const string FontPath =
            "Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset";
        private const string BarName = "C5_CraftingBar";

        private static readonly Color PanelColour = new Color(0.07f, 0.08f, 0.10f, 0.94f);
        private static readonly Color PlateColour = new Color(0.16f, 0.17f, 0.20f, 1f);
        private static readonly Color TextColour = new Color(0.94f, 0.92f, 0.90f, 1f);
        private static readonly Color MutedColour = new Color(0.72f, 0.70f, 0.69f, 1f);

        public static string Run()
        {
            return Execute(false);
        }

        /// <summary>Dry run: builds the same objects in memory and lists every change, then discards them.</summary>
        public static string Report()
        {
            return Execute(true);
        }

        private static string Execute(bool dryRun)
        {
            if (!System.IO.File.Exists(PrefabPath))
            {
                return "RESULT: FAIL prefab not found: " + PrefabPath;
            }

            var changes = new List<string>();
            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            try
            {
                var controller = root.GetComponent<CraftingTabController>();
                if (controller == null)
                {
                    return "RESULT: FAIL " + PrefabPath + " has no CraftingTabController";
                }

                var bar = EnsureBar(root.transform, changes);
                var widgets = EnsureWidgets(bar, changes);
                var so = new SerializedObject(controller);
                Assign(so, "craftModeButton", widgets.CraftButton, changes);
                Assign(so, "salvageModeButton", widgets.SalvageButton, changes);
                Assign(so, "repairModeButton", widgets.RepairButton, changes);
                Assign(so, "subModeIcon", widgets.SubModeIcon, changes);
                Assign(so, "subModeStatusText", widgets.SubModeStatus, changes);
                Assign(so, "detailWorkText", widgets.DetailWork, changes);
                Assign(so, "qualityPreviewText", widgets.QualityPreview, changes);
                Assign(so, "stationPickerContent", widgets.StationContent, changes);
                Assign(so, "stationOptionPrefab", widgets.StationOptionButton, changes);
                Assign(so, "stationPickerHintText", widgets.StationHint, changes);
                Assign(so, "billListContent", widgets.BillContent, changes);
                Assign(so, "billRowPrefab", widgets.BillRow, changes);
                Assign(so, "billEmptyText", widgets.BillEmpty, changes);
                Assign(so, "billRepeatIcon", widgets.BillRepeatIcon, changes);
                so.ApplyModifiedPropertiesWithoutUndo();

                if (!dryRun)
                {
                    PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                    changes.Add("saved " + PrefabPath + " (SaveAsPrefabAsset, no SaveAssets)");
                }
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }

            var mode = dryRun ? "REPORT (dry run, nothing saved)" : "RUN";
            var builder = new System.Text.StringBuilder();
            builder.Append("CraftingTabPrefabPatch ").Append(mode).AppendLine(":");
            for (var i = 0; i < changes.Count; i++)
            {
                builder.Append("- ").AppendLine(changes[i]);
            }

            var failed = changes.Exists(change =>
                change.StartsWith("MISSING field", StringComparison.Ordinal) ||
                change.EndsWith("is not an object reference", StringComparison.Ordinal));
            builder.Append(failed ? "RESULT: FAIL" : "RESULT: PASS");
            return builder.ToString();
        }

        private sealed class Widgets
        {
            public Button CraftButton;
            public Button SalvageButton;
            public Button RepairButton;
            public Image SubModeIcon;
            public TMP_Text SubModeStatus;
            public TMP_Text DetailWork;
            public TMP_Text QualityPreview;
            public RectTransform StationContent;
            public Button StationOptionButton;
            public TMP_Text StationHint;
            public RectTransform BillContent;
            public CraftingBillRow BillRow;
            public TMP_Text BillEmpty;
            public Image BillRepeatIcon;
        }

        private static GameObject EnsureBar(Transform parent, List<string> changes)
        {
            var existing = FindChild(parent, BarName);
            if (existing != null)
            {
                changes.Add("reuse " + BarName);
                return existing;
            }

            var bar = CreateRect(parent, BarName, 0f, 0f, 1200f, 244f, false);
            bar.GetComponent<RectTransform>().anchorMin = new Vector2(0f, 0f);
            bar.GetComponent<RectTransform>().anchorMax = new Vector2(1f, 0f);
            bar.GetComponent<RectTransform>().pivot = new Vector2(0.5f, 0f);
            bar.GetComponent<RectTransform>().anchoredPosition = new Vector2(0f, 8f);
            bar.GetComponent<RectTransform>().sizeDelta = new Vector2(-24f, 244f);
            var image = bar.AddComponent<Image>();
            image.sprite = LoadSprite("Bar_Panel_Wide");
            image.type = Image.Type.Sliced;
            image.color = PanelColour;
            image.raycastTarget = false;
            changes.Add("create " + BarName + " (bottom strip, Bar_Panel_Wide)");
            return bar;
        }

        private static Widgets EnsureWidgets(GameObject bar, List<string> changes)
        {
            var widgets = new Widgets();
            widgets.CraftButton = EnsureButton(
                bar.transform, "C5_ModeCraft", 24f, 10f, 170f, 36f, "CRAFT", "IconBtn_Book", "IconBtn_Bookmark", changes);
            widgets.SalvageButton = EnsureButton(
                bar.transform, "C5_ModeSalvage", 202f, 10f, 170f, 36f, "SALVAGE", "IconBtn_Salvage", "IconBtn_Trash", changes);
            widgets.RepairButton = EnsureButton(
                bar.transform, "C5_ModeRepair", 380f, 10f, 170f, 36f, "REPAIR", "IconBtn_Repair", "IconBtn_Settings", changes);
            widgets.SubModeIcon = EnsureImage(
                bar.transform, "C5_SubModeIcon", 568f, 14f, 28f, 28f, "IconBtn_Bookmark", changes);
            widgets.SubModeStatus = EnsureText(
                bar.transform, "C5_SubModeStatus", 606f, 10f, 546f, 36f, 16, TextColour, changes);
            widgets.DetailWork = EnsureText(
                bar.transform, "C5_DetailWork", 24f, 54f, 360f, 24f, 15, MutedColour, changes);
            widgets.QualityPreview = EnsureText(
                bar.transform, "C5_QualityPreview", 912f, 54f, 240f, 24f, 15, TextColour, changes);

            EnsureText(bar.transform, "C5_StationLabel", 912f, 86f, 80f, 22f, 13, MutedColour, changes).text = "STATION";
            widgets.StationContent = EnsureRect(
                bar.transform, "C5_StationPicker", 912f, 110f, 240f, 116f, changes).GetComponent<RectTransform>();
            widgets.StationHint = EnsureText(
                bar.transform, "C5_StationHint", 992f, 86f, 160f, 22f, 14, MutedColour, changes);
            widgets.StationOptionButton = EnsureButton(
                bar.transform, "C5_StationOptionTemplate", 912f, 110f, 240f, 34f, "workbench I", null, null, changes);
            widgets.StationOptionButton.gameObject.SetActive(false);

            EnsureText(bar.transform, "C5_BillsLabel", 380f, 86f, 116f, 22f, 13, MutedColour, changes).text = "BILLS";
            widgets.BillContent = EnsureRect(
                bar.transform, "C5_BillList", 380f, 110f, 520f, 116f, changes).GetComponent<RectTransform>();
            widgets.BillEmpty = EnsureText(
                bar.transform, "C5_BillEmpty", 380f, 110f, 520f, 24f, 14, MutedColour, changes);
            widgets.BillEmpty.text = "No open bills.";
            widgets.BillRepeatIcon = EnsureImage(
                bar.transform, "C5_BillRepeatIcon", 1124f, 12f, 28f, 28f, "IconBtn_Refresh", changes);
            // Template lives under the bar, never under BillList: the runtime clears BillList on refresh.
            widgets.BillRow = EnsureBillRow(bar.transform, changes);
            return widgets;
        }

        private static CraftingBillRow EnsureBillRow(Transform parent, List<string> changes)
        {
            var existing = FindChild(parent, "C5_BillRowTemplate");
            var root = existing ?? CreateRect(parent, "C5_BillRowTemplate", 0f, 0f, 520f, 34f, true);
            if (existing == null)
            {
                changes.Add("create C5_BillRowTemplate");
            }
            else
            {
                changes.Add("reuse C5_BillRowTemplate");
            }

            var row = root.GetComponent<CraftingBillRow>();
            if (row == null)
            {
                row = root.AddComponent<CraftingBillRow>();
                changes.Add("add CraftingBillRow to template");
            }

            var name = EnsureText(root.transform, "Name", 0f, 0f, 140f, 32f, 14, TextColour, changes);
            var mode = EnsureText(root.transform, "Mode", 144f, 0f, 62f, 32f, 13, MutedColour, changes);
            var progress = EnsureText(root.transform, "Progress", 210f, 0f, 72f, 32f, 13, TextColour, changes);
            var station = EnsureText(root.transform, "Station", 286f, 0f, 132f, 32f, 13, MutedColour, changes);
            var repeat = EnsureImage(root.transform, "Repeat", 424f, 5f, 24f, 24f, "IconBtn_Refresh", changes);
            var cancel = EnsureButton(
                root.transform, "Cancel", 452f, 3f, 56f, 28f, "X", null, "IconBtn_Close_Red", changes);
            row.Configure(name, mode, progress, station, repeat, cancel);
            root.SetActive(false);
            return row;
        }

        private static Button EnsureButton(
            Transform parent,
            string name,
            float x,
            float y,
            float width,
            float height,
            string label,
            string plannedIcon,
            string standInIcon,
            List<string> changes)
        {
            var root = FindChild(parent, name);
            if (root == null)
            {
                root = CreateRect(parent, name, x, y, width, height, true);
                changes.Add("create " + name);
            }

            var image = root.GetComponent<Image>();
            if (image == null)
            {
                image = root.AddComponent<Image>();
                image.color = PlateColour;
                changes.Add("add Image to " + name);
            }

            var button = root.GetComponent<Button>();
            if (button == null)
            {
                button = root.AddComponent<Button>();
                button.targetGraphic = image;
                changes.Add("add Button to " + name);
            }

            if (standInIcon != null)
            {
                EnsureImage(root.transform, "Icon", 6f, 5f, 26f, 26f, standInIcon, changes);
                var iconTransform = root.transform.Find("Icon");
                var icon = iconTransform != null ? iconTransform.GetComponent<Image>() : null;
                var resolved = ResolveIcon(plannedIcon, standInIcon);
                if (resolved != null && icon != null)
                {
                    icon.sprite = resolved;
                }
            }

            var text = EnsureText(root.transform, "Label", 36f, 0f, width - 42f, height, 15, TextColour, changes);
            text.text = label;
            text.alignment = TextAlignmentOptions.Left;
            return button;
        }

        private static TMP_Text EnsureText(
            Transform parent,
            string name,
            float x,
            float y,
            float width,
            float height,
            float fontSize,
            Color colour,
            List<string> changes)
        {
            var root = FindChild(parent, name);
            if (root == null)
            {
                root = CreateRect(parent, name, x, y, width, height, false);
                changes.Add("create " + name);
            }

            var text = root.GetComponent<TextMeshProUGUI>();
            if (text == null)
            {
                text = root.AddComponent<TextMeshProUGUI>();
                text.font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
                text.fontSize = fontSize;
                text.color = colour;
                text.text = name;
                text.alignment = TextAlignmentOptions.Left;
                text.raycastTarget = false;
                changes.Add("add TextMeshProUGUI to " + name);
            }

            return text;
        }

        private static Image EnsureImage(
            Transform parent,
            string name,
            float x,
            float y,
            float width,
            float height,
            string spriteName,
            List<string> changes)
        {
            var root = FindChild(parent, name);
            if (root == null)
            {
                root = CreateRect(parent, name, x, y, width, height, false);
                changes.Add("create " + name);
            }

            var image = root.GetComponent<Image>();
            if (image == null)
            {
                image = root.AddComponent<Image>();
                image.raycastTarget = false;
                changes.Add("add Image to " + name);
            }

            image.sprite = LoadSprite(spriteName);
            return image;
        }

        private static GameObject EnsureRect(
            Transform parent,
            string name,
            float x,
            float y,
            float width,
            float height,
            List<string> changes)
        {
            var existing = FindChild(parent, name);
            if (existing != null)
            {
                return existing;
            }

            var created = CreateRect(parent, name, x, y, width, height, false);
            changes.Add("create " + name);
            return created;
        }

        private static GameObject CreateRect(
            Transform parent,
            string name,
            float x,
            float y,
            float width,
            float height,
            bool raycast)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rect = go.GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(width, height);
            rect.localScale = Vector3.one;
            if (raycast)
            {
                var image = go.AddComponent<Image>();
                image.color = PlateColour;
            }

            return go;
        }

        private static void Assign(
            SerializedObject so,
            string field,
            UnityEngine.Object value,
            List<string> changes)
        {
            var property = so.FindProperty(field);
            if (property == null)
            {
                changes.Add("MISSING field " + field + " on CraftingTabController");
                return;
            }

            if (property.propertyType != SerializedPropertyType.ObjectReference)
            {
                changes.Add("field " + field + " is not an object reference");
                return;
            }

            property.objectReferenceValue = value;
            changes.Add("assign " + field + " -> " + (value != null ? value.name : "null"));
        }

        private static Sprite ResolveIcon(string plannedName, string standInName)
        {
            if (!string.IsNullOrEmpty(plannedName))
            {
                var planned = LoadSprite(plannedName);
                if (planned != null)
                {
                    return planned;
                }
            }

            return LoadSprite(standInName);
        }

        private static Sprite LoadSprite(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return null;
            }

            return AssetDatabase.LoadAssetAtPath<Sprite>(SpriteFolder + "/" + name + ".png");
        }

        private static GameObject FindChild(Transform parent, string name)
        {
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (string.Equals(child.name, name, StringComparison.Ordinal))
                {
                    return child.gameObject;
                }
            }

            return null;
        }
    }
}
