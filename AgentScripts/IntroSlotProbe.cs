using System.Globalization;
using System.Reflection;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.Video;
using Zombera.Core;
using Zombera.UI.Menus;

/// <summary>
///     Unity-slot probe for the skippable new-game intro. Every entry returns a short status string for the caller to
///     print; compile-only here, run later with run_script.
/// </summary>
public static class IntroSlotProbe
{
    /// <summary>Finds the main menu and invokes the private StartSession entry point.</summary>
    public static string StartFromMenu()
    {
        if (!Application.isPlaying) return "not playing";

        var menu = Object.FindFirstObjectByType<MainMenuController>();
        if (menu == null) return "no MainMenuController in the active scene";

        var method = typeof(MainMenuController).GetMethod(
            "StartSession",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (method == null) return "MainMenuController.StartSession not found";

        method.Invoke(menu, null);
        return "started intro=" + NewGameIntro.IsPlaying;
    }

    /// <summary>Samples the intro, its video frame and the game state once.</summary>
    public static string Sample()
    {
        if (!Application.isPlaying) return "not playing";

        var video = Object.FindFirstObjectByType<VideoPlayer>();
        var frame = video != null ? video.frame : -1L;
        var frameCount = video != null ? video.frameCount : 0UL;

        return "t=" + Time.realtimeSinceStartup.ToString("0.000", CultureInfo.InvariantCulture) +
               " introPlaying=" + NewGameIntro.IsPlaying +
               " frame=" + frame + "/" + frameCount +
               " state=" + DescribeState();
    }

    /// <summary>Queues a Space key press through the Input System.</summary>
    public static string PressSpace()
    {
        if (!Application.isPlaying) return "not playing";

        var keyboard = Keyboard.current;
        if (keyboard == null)
            return "Keyboard.current is null; Space not queued (fallback: use SkipDirect)";

        // No manual InputSystem.Update(): the player loop's own update must consume the press, or
        // wasPressedThisFrame is already false by the time NewGameIntro.Update reads it.
        InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Space));
        return "queued Space via Input System; introPlaying=" + NewGameIntro.IsPlaying +
               " editorInputBehavior=" + InputSystem.settings.editorInputBehaviorInPlayMode;
    }

    /// <summary>Queues the matching Space release.</summary>
    public static string ReleaseSpace()
    {
        if (!Application.isPlaying) return "not playing";

        var keyboard = Keyboard.current;
        if (keyboard == null) return "Keyboard.current is null";

        InputSystem.QueueStateEvent(keyboard, new KeyboardState());
        return "queued Space release; introPlaying=" + NewGameIntro.IsPlaying;
    }

    /// <summary>Completes the running intro as skipped.</summary>
    public static string SkipDirect()
    {
        NewGameIntro.Skip();
        return "skip requested; introPlaying=" + NewGameIntro.IsPlaying;
    }

    private static string DescribeState()
    {
        var gateway = GameManagerGateway.Instance;
        return gateway != null ? gateway.CurrentState.ToString() : "n/a";
    }
}
