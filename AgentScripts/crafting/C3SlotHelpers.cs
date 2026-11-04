// C3 slot helpers (scene dirtiness, screenshot, F3 crafting tab): run as
//   unity command run_script --file AgentScripts/crafting/C3SlotHelpers.cs --entry Zombera.AgentScripts.C3SlotHelpers.ClearBefore
// Self-contained on purpose: `run_script --file X` compiles X ALONE, so this file shares no class or helper with the
// other C3Slot*.cs files. F3 at 42c8ef2c8 runs WorldHUDController.ToggleTab(TabId.Crafting), not HUDManager.
using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEditor;
using Zombera.Editor;
using Zombera.UI;

namespace Zombera.AgentScripts
{
    public static class C3SlotHelpers
    {
        private const string SlotFolder =
            @"A:\Zombera\.claude\worktrees\crafting-system-9f2e10\artifacts\crafting\c3\slot";
        private const string ScreenshotPath = SlotFolder + @"\f3-slot.png";
        private const string BeforeTests = "before Zombera.Tests.EditMode.Crafting";
        private const string AfterTests = "after Zombera.Tests.EditMode.Crafting";
        private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        private const BindingFlags Public = BindingFlags.Instance | BindingFlags.Public;

        // Same cross-call SessionState keys in every C3Slot*.cs file (run_script keeps no statics).
        internal const string RecipeKey = "C3SlotProbe.Recipe";
        internal const string GrantedKey = "C3SlotProbe.Granted";
        internal const string BaselineOutPrefix = "C3SlotProbe.BaselineOut.";
        internal const string BaselineXpPrefix = "C3SlotProbe.BaselineXp.";

        // ---------------------------------------------------------------- scene dirtiness
        public static string ClearBefore() => Clear(BeforeTests);
        public static string ClearAfter() => Clear(AfterTests);

        private static string Clear(string phase)
        {
            var cleared = SceneDirtiness.ClearForTests(phase);
            var result = cleared >= 0 ? "PASS" : "FAIL (ClearSceneDirtiness API missing)";
            return "ClearForTests(" + phase + ") cleared=" + cleared + " RESULT: " + result;
        }

        // ---------------------------------------------------------------- screenshot
        public static string Screenshot()
        {
            Directory.CreateDirectory(SlotFolder);
            if (File.Exists(ScreenshotPath)) File.Delete(ScreenshotPath);
            ScreenCapture.CaptureScreenshot(ScreenshotPath);
            return "screenshot=" + ScreenshotPath + " (written at end of frame) RESULT: PASS";
        }

        // ---------------------------------------------------------------- F3 crafting tab
        // What the F3 key actually does: WorldHUDController.TryHandleTabHotkey -> ToggleTab(TabId.Crafting).
        public static string OpenCraftingTab() => ToggleCrafting(true);
        public static string CloseCraftingTab() => ToggleCrafting(false);

        private static string ToggleCrafting(bool open)
        {
            var hud = UnityEngine.Object.FindFirstObjectByType<WorldHUDController>(FindObjectsInactive.Include);
            if (hud == null) return "RESULT: FAIL WorldHUDController not found";

            var type = typeof(WorldHUDController);
            var active = type.GetProperty("ActiveTab", Public);
            if (active == null) return "RESULT: FAIL WorldHUDController.ActiveTab missing";
            var tabType = type.GetNestedType("TabId", BindingFlags.Public);
            if (tabType == null) return "RESULT: FAIL WorldHUDController.TabId missing";
            var crafting = Enum.Parse(tabType, "Crafting");
            var panelField = type.GetField("craftingPanel", Private);
            if (panelField == null) return "RESULT: FAIL WorldHUDController.craftingPanel missing";
            var panel = panelField.GetValue(hud) as GameObject;
            if (panel == null) return "RESULT: FAIL WorldHUDController.craftingPanel is null";

            var before = active.GetValue(hud);
            var wasOpen = IsCrafting(before);
            if (open && wasOpen) return "RESULT: FAIL crafting tab already open";
            if (!open && !wasOpen) return "RESULT: FAIL crafting tab is not open";

            var method = open
                ? type.GetMethod("ToggleTab", Public)
                : type.GetMethod("CloseTab", Public);
            if (method == null)
                return "RESULT: FAIL WorldHUDController." + (open ? "ToggleTab" : "CloseTab") + " missing";

            method.Invoke(hud, open ? new[] { crafting } : null);

            var after = active.GetValue(hud);
            var isOpen = IsCrafting(after);
            var panelActive = panel.activeSelf;
            var ok = open ? isOpen && panelActive : !isOpen && !panelActive;
            return "craftingTab open=" + open + " before=" + TabName(before)
                   + " after=" + TabName(after) + " panelActive=" + panelActive
                   + " RESULT: " + (ok ? "PASS" : "FAIL");
        }

        private static bool IsCrafting(object tab)
        {
            return tab != null && string.Equals(tab.ToString(), "Crafting", StringComparison.Ordinal);
        }

        private static string TabName(object tab) => tab == null ? "<null>" : tab.ToString();
    }
}
