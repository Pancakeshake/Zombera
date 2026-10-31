#if UNITY_EDITOR
// WorldHudV3Skin.Wanted.cs
//
// Adds ONLY the wanted group to WorldHUDCanvas.prefab. The group is a direct root child immediately after
// TopBar, carries the five stars, the bell, the blank timer plate and a TMP timer over it, and wears the
// WantedHudView. Like the rest of the skin it is find-or-create and writes only what differs.
//
// Its reports, backup and files are deliberately independent of ArtifactFolder: this pass must not disturb
// the v3 skin's own artifacts or its whole-prefab backup.

using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.UI;

namespace Zombera.Editor.HudPreview
{
    public static partial class WorldHudV3Skin
    {
        public const string WantedDryRunFile = "artifacts/wanted/hud/dryrun_wanted.txt";
        public const string WantedApplyFile = "artifacts/wanted/hud/apply_wanted.txt";
        public const string WantedBackupFile = "artifacts/wanted/hud/WorldHUDCanvas.prefab.bak";

        private const string WantedGroupName = "WantedGroup";
        private const string WantedTopBar = "TopBar";
        private const string WantedTimerTextName = "Wanted_TimerText";
        private const string WantedClockLabel = "BottomBar/DayTimeBottomRight";

        private static readonly string[] WantedImageElements =
        {
            "Wanted_Star_1", "Wanted_Star_2", "Wanted_Star_3", "Wanted_Star_4", "Wanted_Star_5",
            "Wanted_Bell", "Wanted_TimerPlate"
        };

        private static readonly string[] WantedChildren =
        {
            "Wanted_Star_1", "Wanted_Star_2", "Wanted_Star_3", "Wanted_Star_4", "Wanted_Star_5",
            "Wanted_Bell", "Wanted_TimerPlate", "Wanted_TimerText"
        };

        /// <summary>Computes and reports the wanted group without saving anything.</summary>
        public static string DryRunWanted()
        {
            return RunWanted(save: false);
        }

        /// <summary>Applies the wanted group, backing up the prefab text first.</summary>
        public static string ApplyWanted()
        {
            return RunWanted(save: true);
        }

        private static string RunWanted(bool save)
        {
            var spec = WorldHudV3Layout.Load(Full(LayoutPath));
            if (spec == null)
                return FailWanted("could not read the v3 spec at " + LayoutPath, save);

            var root = PrefabUtility.LoadPrefabContents(PrefabPath);
            if (root == null)
                return FailWanted("could not load prefab at " + PrefabPath, save);

            try
            {
                var context = new PatchContext(root, spec);
                MapWanted(context);

                var report = (save ? "MODE: APPLY\n" : "MODE: DRY RUN (not saved)\n") + BuildReport(context);
                if (!save)
                {
                    Write(WantedDryRunFile, report);
                    return report;
                }

                if (context.Errors.Count > 0)
                {
                    report += "\nREFUSED TO SAVE: " + context.Errors.Count + " error(s) listed above.\n";
                    Write(WantedApplyFile, report);
                    return report;
                }

                if (context.Changes.Count == 0)
                {
                    report += "\nNo changes: the wanted group already matches, so it was not rewritten.\n";
                    Write(WantedApplyFile, report);
                    return report;
                }

                Write(WantedBackupFile, File.ReadAllText(Full(PrefabPath)));
                PrefabUtility.SaveAsPrefabAsset(root, PrefabPath, out var saved);
                if (!saved)
                {
                    report += "\nERROR: PrefabUtility.SaveAsPrefabAsset reported failure.\n";
                    Write(WantedApplyFile, report);
                    return report;
                }

                report += "\n" + VerifySavedWanted() + "\n";
                Write(WantedApplyFile, report);
                return report;
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static string FailWanted(string message, bool save)
        {
            var text = "WorldHudV3Skin.Wanted — FAILED\n" + message + "\n";
            Write(save ? WantedApplyFile : WantedDryRunFile, text);
            return text;
        }

        private static void MapWanted(PatchContext context)
        {
            var group = EnsureWantedGroup(context);
            if (group == null) return;

            PlaceWantedGroup(context, group);
            MapWantedImages(context);
            MapWantedTimer(context);
            AttachWantedView(context, group);
        }

        /// <summary>
        ///     Finds the group by name or creates it under the root. It is a bare stretched RectTransform: no
        ///     Graphic, so it neither draws nor catches a ray.
        /// </summary>
        private static RectTransform EnsureWantedGroup(PatchContext context)
        {
            var existing = context.Find(WantedGroupName) as RectTransform;
            if (existing != null)
            {
                SetStretchRect(context, WantedGroupName, Vector2.zero, Vector2.one,
                    new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, 0f);
                return existing;
            }

            var created = new GameObject(WantedGroupName, typeof(RectTransform));
            var rect = (RectTransform)created.transform;
            rect.SetParent(context.Root.transform, false);

            // Set the final rect before reporting the CREATE, so the first run records one line, not two.
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
            context.Create(WantedGroupName, "RectTransform",
                "stretched to the canvas, anchors (0,0)-(1,1), zero offsets, no Graphic");
            return rect;
        }

        /// <summary>Immediately after TopBar, never index 0 and never the last child.</summary>
        private static void PlaceWantedGroup(PatchContext context, RectTransform group)
        {
            var topBar = context.Find(WantedTopBar);
            if (topBar == null)
            {
                context.Error("missing root child TopBar: WantedGroup must follow it");
                return;
            }

            var desired = topBar.GetSiblingIndex() + 1;
            var count = context.Root.transform.childCount;
            if (desired >= count - 1)
            {
                context.Error("TopBar has no root sibling after it: WantedGroup would be last");
                return;
            }

            if (group.GetSiblingIndex() == desired) return;
            var before = group.GetSiblingIndex().ToString();
            group.SetSiblingIndex(desired);
            context.Change(WantedGroupName, "siblingIndex", before, desired.ToString());
        }

        private static void MapWantedImages(PatchContext context)
        {
            foreach (var name in WantedImageElements)
            {
                var element = context.Element(name);
                if (element == null) continue;

                // The 7 image children are created in spec order, so the plate precedes the timer text.
                var rect = EnsureImage(context, WantedGroupName, name);
                if (rect == null) continue;

                var path = WantedGroupName + "/" + name;
                SetImage(context, path, context.Sprite(element.sprite), element.sprite, false);
                SetWantedCornerRect(context, path, element);
            }
        }

        private static void MapWantedTimer(PatchContext context)
        {
            var element = context.Element(WantedTimerTextName);
            if (element == null) return;

            var font = ResolveWantedFont(context);
            if (font == null) return;

            var rect = EnsureWantedText(context);
            if (rect == null) return;

            var path = WantedGroupName + "/" + WantedTimerTextName;
            var label = rect.GetComponent<TextMeshProUGUI>();
            if (label == null)
            {
                context.Error("node has no TMP label: " + path);
                return;
            }

            if (label.font != font)
            {
                var before = label.font != null ? label.font.name : "(none)";
                label.font = font;
                context.Change(path, "TMP.font", before, font.name);
            }

            if (label.raycastTarget)
            {
                label.raycastTarget = false;
                context.Change(path, "TMP.raycastTarget", "True", "False");
            }

            SetWantedCornerRect(context, path, element);
            SetTmp(context, path, string.Empty, element.fontSize * context.ScaleY, ParseColor(element.color),
                TextAlignmentOptions.Center, FontStyles.Bold);
        }

        /// <summary>
        ///     The live clock label, named by MapClock, is the font donor: its TMP already draws the HUD's
        ///     lettering, so the timer matches it without inventing a font reference.
        /// </summary>
        private static TMP_FontAsset ResolveWantedFont(PatchContext context)
        {
            var donor = context.Find(WantedClockLabel);
            var label = donor != null ? donor.GetComponent<TextMeshProUGUI>() : null;
            if (label == null || label.font == null)
            {
                context.Error("missing TextMeshProUGUI clock label or its font at " + WantedClockLabel);
                return null;
            }

            return label.font;
        }

        private static RectTransform EnsureWantedText(PatchContext context)
        {
            var parent = context.Find(WantedGroupName);
            if (parent == null)
            {
                context.Error("missing parent node: " + WantedGroupName);
                return null;
            }

            if (parent.Find(WantedTimerTextName) is RectTransform existing)
            {
                if (existing.GetComponent<TextMeshProUGUI>() != null) return existing;

                existing.gameObject.AddComponent<TextMeshProUGUI>().raycastTarget = false;
                context.Create(WantedGroupName + "/" + WantedTimerTextName, "TextMeshProUGUI",
                    "added to the existing node, raycastTarget=false");
                return existing;
            }

            var created = new GameObject(WantedTimerTextName, typeof(RectTransform),
                typeof(TextMeshProUGUI));
            var rect = (RectTransform)created.transform;
            rect.SetParent(parent, false);
            created.GetComponent<TextMeshProUGUI>().raycastTarget = false;
            context.Create(WantedGroupName + "/" + WantedTimerTextName, "TextMeshProUGUI",
                "created active, raycastTarget=false");
            return rect;
        }

        private static void AttachWantedView(PatchContext context, RectTransform group)
        {
            var view = group.GetComponent<WantedHudView>();
            if (view == null)
            {
                view = group.gameObject.AddComponent<WantedHudView>();
                context.Create(WantedGroupName, "WantedHudView", "added with _star and _starRed bound");
            }

            SetSpriteField(context, view, WantedGroupName, "_star", context.Sprite("IconBtn_Star"),
                "IconBtn_Star");
            SetSpriteField(context, view, WantedGroupName, "_starRed", context.Sprite("IconBtn_Star_Red"),
                "IconBtn_Star_Red");
        }

        /// <summary>
        ///     The group's top-right rect rule, shared by the images and the text. The position is the pivot's
        ///     offset from the canvas top-right, so x*ScaleX-1920 is NEGATIVE for every wanted element.
        /// </summary>
        private static void SetWantedCornerRect(PatchContext context, string path, WorldHudV3Element element)
        {
            SetCornerRect(context, path, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(0f, 1f),
                new Vector2(element.x * context.ScaleX - 1920f, -element.y * context.ScaleY),
                new Vector2(element.w * context.ScaleX, element.h * context.ScaleY), 0f);
        }

        /// <summary>Re-reads the SAVED prefab and proves the group, its order and the view fields landed.</summary>
        private static string VerifySavedWanted()
        {
            var saved = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (saved == null) return "--- saved verification ---\nERROR: could not re-read " + PrefabPath;

            var problems = new List<string>(16);
            var group = saved.transform.Find(WantedGroupName);
            if (group == null)
            {
                problems.Add(WantedGroupName + ": missing after save");
            }
            else
            {
                VerifyWantedOrder(saved, group, problems);
                VerifyWantedChildren(group, problems);
                ExpectWantedView(group.GetComponent<WantedHudView>(), problems);
            }

            var builder = new StringBuilder(512);
            builder.AppendLine("--- saved verification ---");
            builder.AppendLine("verified saved prefab: " + problems.Count + " problem(s)");
            if (problems.Count == 0) builder.AppendLine("group, order, children and view fields all passed");
            foreach (var problem in problems) builder.AppendLine("  " + problem);
            return builder.ToString().TrimEnd();
        }

        private static void VerifyWantedOrder(GameObject saved, Transform group, List<string> problems)
        {
            var topBar = saved.transform.Find(WantedTopBar);
            if (topBar == null)
            {
                problems.Add(WantedTopBar + ": missing after save");
                return;
            }

            if (group.GetSiblingIndex() != topBar.GetSiblingIndex() + 1)
                problems.Add(WantedGroupName + ": sibling index " + group.GetSiblingIndex()
                            + ", expected " + (topBar.GetSiblingIndex() + 1) + " (immediately after TopBar)");
        }

        private static void VerifyWantedChildren(Transform group, List<string> problems)
        {
            VerifyWantedChildOrder(group, problems);
            foreach (var name in WantedImageElements) ExpectWantedImage(group, name, problems);
            ExpectWantedTimer(group, problems);
        }

        private static void VerifyWantedChildOrder(Transform group, List<string> problems)
        {
            if (group.childCount != WantedChildren.Length)
                problems.Add(WantedGroupName + ": " + group.childCount + " children, expected "
                            + WantedChildren.Length);

            for (var i = 0; i < WantedChildren.Length && i < group.childCount; i++)
                if (group.GetChild(i).name != WantedChildren[i])
                    problems.Add(WantedGroupName + "[" + i + "]: '" + group.GetChild(i).name + "', expected '"
                                + WantedChildren[i] + "'");
        }

        private static void ExpectWantedImage(Transform group, string name, List<string> problems)
        {
            var child = group.Find(name);
            var image = child != null ? child.GetComponent<Image>() : null;
            if (image == null)
            {
                problems.Add(WantedGroupName + "/" + name + ": no Image");
                return;
            }

            if (image.raycastTarget) problems.Add(WantedGroupName + "/" + name + ": Image raycasts");
            if (image.color != Color.white)
                problems.Add(WantedGroupName + "/" + name + ": colour " + ColorText(image.color)
                            + ", expected white");
        }

        private static void ExpectWantedTimer(Transform group, List<string> problems)
        {
            var text = group.Find(WantedTimerTextName);
            var label = text != null ? text.GetComponent<TextMeshProUGUI>() : null;
            if (label == null)
            {
                problems.Add(WantedGroupName + "/" + WantedTimerTextName + ": no TMP label");
                return;
            }

            if (label.raycastTarget)
                problems.Add(WantedGroupName + "/" + WantedTimerTextName + ": TMP raycasts");
            if (label.font == null)
                problems.Add(WantedGroupName + "/" + WantedTimerTextName + ": no font");
        }

        private static void ExpectWantedView(WantedHudView view, List<string> problems)
        {
            if (view == null)
            {
                problems.Add(WantedGroupName + ": no WantedHudView");
                return;
            }

            var serialized = new SerializedObject(view);
            ExpectSpriteField(serialized, "_star", "IconBtn_Star", problems);
            ExpectSpriteField(serialized, "_starRed", "IconBtn_Star_Red", problems);
        }

        private static void ExpectSpriteField(SerializedObject serialized, string field, string expected,
            List<string> problems)
        {
            var property = serialized.FindProperty(field);
            if (property == null)
            {
                problems.Add("WantedHudView: no serialized field " + field);
                return;
            }

            var sprite = property.objectReferenceValue as Sprite;
            if (sprite == null) problems.Add("WantedHudView." + field + ": not set, expected '" + expected + "'");
            else if (sprite.name != expected)
                problems.Add("WantedHudView." + field + ": '" + sprite.name + "', expected '" + expected + "'");
        }
    }
}
#endif
