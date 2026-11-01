using System.IO;
using System.Reflection;
using System.Text;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Zombera.Core;
using Zombera.Systems;
using Zombera.UI.Menus;
using Zombera.UI.SettingsV2;

// Play-slot probe, one entry per step because run_script resets statics per call. It follows the routes the game
// uses: the main menu's settings page, its Controls toggle, StartNewGame, then pause and ShowSettings. Screenshots
// use ScreenCapture, which does not depend on Time.timeScale. It never opens the save list and never saves.
public static class MenusProbe
{
    public static string Enter()
    {
        EditorApplication.isPlaying = true;
        return "entering play";
    }

    public static string Exit()
    {
        EditorApplication.isPlaying = false;
        return "leaving play";
    }

    public static string Status()
    {
        var main = FindInScene<MainMenuController>();
        var pause = FindInScene<PauseMenuController>();
        var state = GameManager.HasInstance ? GameManager.Instance.CurrentState.ToString() : "no GameManager";
        return "playing=" + EditorApplication.isPlaying + " state=" + state +
               " mainMenu=" + (main != null) + " pauseMenu=" + (pause != null) +
               " hotspot=" + CursorService.AppliedHotspot + " screen=" + Screen.width + "x" + Screen.height +
               " timeScale=" + Time.timeScale;
    }

    public static string OpenMainSettings()
    {
        var page = PageUnder(FindInScene<MainMenuController>());
        if (page == null) return "FAIL: no settings page under the main menu";
        page.Show();
        return "main settings shown: " + page.gameObject.name;
    }

    public static string ShotMainSettings()
    {
        return Shot("main-settings", PageUnder(FindInScene<MainMenuController>()));
    }

    public static string OpenControls()
    {
        var page = PageUnder(FindInScene<MainMenuController>());
        if (page == null) return "FAIL: no settings page under the main menu";
        var button = FindChild(page.transform, "CONTROLS_Button");
        if (button == null) return "FAIL: no CONTROLS_Button";
        var toggle = button.GetComponent<Toggle>();
        if (toggle == null) return "FAIL: CONTROLS_Button has no Toggle";
        toggle.isOn = true;
        return "controls toggle on=" + toggle.isOn;
    }

    public static string ShotControls()
    {
        return Shot("main-controls", PageUnder(FindInScene<MainMenuController>()));
    }

    public static string PressReset()
    {
        var page = PageUnder(FindInScene<MainMenuController>());
        if (page == null) return "FAIL: no settings page under the main menu";
        var reset = ButtonField(page, "_resetButton");
        if (reset == null) return "FAIL: _resetButton is not wired";
        var before = ButtonField(page, "_applyButton").interactable;
        reset.onClick.Invoke();
        return "reset pressed: applyBefore=" + before + " applyAfter=" + ButtonField(page, "_applyButton").interactable;
    }

    public static string ShotReset()
    {
        return Shot("main-reset", PageUnder(FindInScene<MainMenuController>()));
    }

    private static Button ButtonField(SettingsPageController page, string name)
    {
        var field = typeof(SettingsPageController).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        return field == null ? null : field.GetValue(page) as Button;
    }

    public static string StartWorld()
    {
        var page = PageUnder(FindInScene<MainMenuController>());
        if (page != null) page.Hide();
        if (!GameManager.HasInstance) return "FAIL: no GameManager";
        GameManager.Instance.StartNewGame();
        return "StartNewGame called";
    }

    public static string OpenPauseSettings()
    {
        var pause = FindInScene<PauseMenuController>();
        if (pause == null) return "FAIL: no PauseMenuController in a loaded scene";
        pause.Show();
        GameManager.Instance.SetGameState(GameState.Paused);
        pause.ShowSettings();
        var page = PageUnder(pause);
        return "pause settings shown: page=" + (page != null ? page.gameObject.name : "none") +
               " timeScale=" + Time.timeScale;
    }

    public static string ShotPauseSettings()
    {
        return Shot("pause-settings", PageUnder(FindInScene<PauseMenuController>()));
    }

    private static string Shot(string name, SettingsPageController page)
    {
        if (page == null) return "FAIL: no settings page for " + name;
        var folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "menus", "shots"));
        Directory.CreateDirectory(folder);
        ScreenCapture.CaptureScreenshot(Path.Combine(folder, name + ".png"));

        var text = new StringBuilder();
        var rect = (RectTransform)page.transform;
        text.AppendLine("page=" + page.gameObject.name + " active=" + page.gameObject.activeInHierarchy +
                        " rect=" + rect.rect.size + " screen=" + Screen.width + "x" + Screen.height);
        var labels = page.GetComponentsInChildren<TMP_Text>(false);
        for (var i = 0; i < labels.Length; i++) text.AppendLine(labels[i].text);
        File.WriteAllText(Path.Combine(folder, name + ".txt"), text.ToString());
        return name + ": active=" + page.gameObject.activeInHierarchy + " rect=" + rect.rect.size + " labels=" + labels.Length;
    }

    private static SettingsPageController PageUnder(Component owner)
    {
        return owner == null ? null : owner.GetComponentInChildren<SettingsPageController>(true);
    }

    private static Transform FindChild(Transform root, string name)
    {
        var all = root.GetComponentsInChildren<Transform>(true);
        for (var i = 0; i < all.Length; i++)
        {
            if (all[i].name == name) return all[i];
        }

        return null;
    }

    private static T FindInScene<T>() where T : Component
    {
        var all = Resources.FindObjectsOfTypeAll<T>();
        for (var i = 0; i < all.Length; i++)
        {
            if (all[i].gameObject.scene.IsValid() && all[i].gameObject.scene.isLoaded) return all[i];
        }

        return null;
    }
}
