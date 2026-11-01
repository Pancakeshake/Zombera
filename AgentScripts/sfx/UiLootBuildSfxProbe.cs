// Play-mode only probe for v3o. Fire() reaches the REAL SfxGameplayBridge and SfxService:
//   UI.Confirm  calls the real CommandSystem.ExecuteCommand(Move, empty members, player pos). That publishes the
//               real SquadCommandIssuedEvent at its source and moves nobody (the command body returns on an empty
//               member list), so this row proves a real publisher without changing squad state.
//   Loot.Pickup.Container publishes ContainerLootedEvent; Loot.Pickup.WorldItem publishes ItemPickedUpEvent. Both
//               go through CoreEventBus.PublishGlobal like the real publishers. These are EVENT-ONLY rows: the probe
//               does not open a container or add an item, so inventory, saves and world state stay untouched.
//   UI.Click.Decision exercises SfxUiClickRules only. A real pointer cannot be driven safely, so this row does NOT
//               drive SfxUiClickDetector's raycast and plays no sound; it proves the five decision cases only.
//   UI.Click.Real / UI.Click.RealMiss drive the REAL SfxUiClickDetector raycast on a temporary top canvas with a
//               full-screen non-Button Image behind the Button, so an off-Button release lands on the overlay, never
//               on the world. Both rows press ON the Button; Real releases on it and Miss releases 160 px off.
// Positions are captured from InputSystem.onAfterUpdate: it fires after a queued state event is applied and before
// MonoBehaviour.Update, so its device position and wasPressed/ReleasedThisFrame counters are exactly what the
// detector reads later that frame. The handler is a delegate from a run_script assembly compiled per call, so a
// later call cannot remove it by method identity; RemoveCaptureHandlers recovers the live delegate from the older
// assembly's static field by reflection and removes that instance on every ClickCheck. The handler also self-removes
// on release, on a dispose flag, or at a frame deadline.
// This probe never refreshes the save list, deletes saves or calls SaveAssets. ASCII only.
using System;
using System.Globalization;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Zombera.Audio;
using Zombera.Core;
using Zombera.Inventory;
using Zombera.Systems;

// >>> CLICK-VERDICT-BEGIN
// Pure click-row verdict. No Unity types and C# 5 only. A later mouse position is deliberately not an input.
public static class ClickRowVerdict
{
    public const float TolerancePixels = 4f;
    public static string Judge(int expected, int played, bool focused, bool pressCaptured, bool releaseCaptured,
        float ipx, float ipy, float irx, float iry, float cpx, float cpy, float crx, float cry)
    {
        string p = " press=" + Coord(cpx, cpy) + " release=" + Coord(crx, cry);
        if (!focused) return "VOID reason=focus-lost focused=0" + p;
        if (!pressCaptured) return "VOID reason=press-not-captured focused=1" + p;
        if (!releaseCaptured) return "VOID reason=release-not-captured focused=1" + p;
        if (Moved(cpx, cpy, ipx, ipy)) return "VOID reason=press-drift focused=1 intendedPress=" + Coord(ipx, ipy) + p;
        if (Moved(crx, cry, irx, iry)) return "VOID reason=release-drift focused=1 intendedRelease=" + Coord(irx, iry) + p;
        return (played == expected ? "PASS" : "FAIL") + " played=" + played + " expected=" + expected + " focused=1" + p;
    }
    private static bool Moved(float ax, float ay, float bx, float by)
    { float dx = ax - bx; float dy = ay - by; return (dx * dx + dy * dy) > TolerancePixels * TolerancePixels; }
    private static string Coord(float x, float y)
    { return "(" + x.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "," + y.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + ")"; }
}
// <<< CLICK-VERDICT-END

public static class UiLootBuildSfxProbe
{
    private const float MinListenerDistance = 13f;
    private const string KeyPrefix = "UiLootBuildSfxProbe.";
    private const string ProbeRootName = "~SfxClickProbe";
    private const string RealClickRow = "UI.Click.Real";
    private const string MissClickRow = "UI.Click.RealMiss";
    private const float MissOffsetPixels = 160f;
    private const int CaptureDeadlineFrames = 600;

    // The live onAfterUpdate delegate lives here. A later run_script call reads this field off this assembly by
    // reflection, so teardown never depends on delegate identity surviving a recompile.
    private static Action _captureHandler;

    private static float GetMark(string row) => SessionState.GetFloat(KeyPrefix + row + ".mark", 0f);
    private static void SetMark(string row, float value) => SessionState.SetFloat(KeyPrefix + row + ".mark", value);
    private static int GetRowInt(string row, string key) => SessionState.GetInt(KeyPrefix + row + "." + key, 0);
    private static float GetRowFloat(string row, string key) => SessionState.GetFloat(KeyPrefix + row + "." + key, 0f);
    private static void SetRowInt(string row, string key, int value) => SessionState.SetInt(KeyPrefix + row + "." + key, value);
    private static void SetRowFloat(string row, string key, float value) => SessionState.SetFloat(KeyPrefix + row + "." + key, value);
    private static int GetClickInt(string key) => SessionState.GetInt(KeyPrefix + "click." + key, 0);
    private static void SetClickInt(string key, int value) => SessionState.SetInt(KeyPrefix + "click." + key, value);

    /// <summary>Fires one probe row through the real publisher/bridge; returns a status line.</summary>
    public static string Fire(string row)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!GameplayActive()) return "not in a gameplay state";
        var player = FindPlayer();
        if (player == null) return "no player unit";
        if (SfxService.Instance == null) return "no SfxService";

        switch (row)
        {
            case "UI.Confirm":
                return FireCommand(player);
            case "UI.Click.Decision":
                return FireUiClickDecision();
            case "Loot.Pickup.Container":
                return FireContainerLoot(player, row);
            case "Loot.Pickup.WorldItem":
                return FirePickup(player, row);
            default:
                return "unknown row: " + row;
        }
    }

    /// <summary>Reads SfxPlaybackLog since Fire(row). PASS = exactly one cue, at the expected tag/distance.</summary>
    public static string Check(string row)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (row == "UI.Click.Decision") return CheckUiClickDecision(row);
        if (!TryExpected(row, out var cueId, out var tag, out var spatial)) return "FAIL unknown row: " + row;
        var mark = GetMark(row);
        if (mark <= 0f) return "FAIL no mark (call Fire first)";

        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var count = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var played = 0;
        var listenerDistance = -1f;
        for (var i = 0; i < count; i++)
        {
            var entry = buffer[i];
            if (entry.Time < mark || entry.CueId != cueId || entry.SourceTag != tag) continue;
            played++;
            if (spatial) listenerDistance = Mathf.Max(listenerDistance, DistanceToListener(entry.Position));
        }

        var pass = played == 1 && (!spatial || listenerDistance >= MinListenerDistance);
        var mode = row == "UI.Confirm" ? "real-publisher" : "event-only";
        var distanceText = spatial ? listenerDistance.ToString("0.0", CultureInfo.InvariantCulture) : "n/a";
        return (pass ? "PASS" : "FAIL") + " row=" + row + " played=" + played + " cue=" + cueId +
               " listenerDist=" + distanceText + " tag=" + tag + " mode=" + mode;
    }

    /// <summary>
    ///     Creates the temporary top-canvas Button plus its full-screen non-Button backdrop at screen centre.
    ///     Requires an existing EventSystem (never creates one) and a focused application.
    /// </summary>
    public static string ClickPrepare()
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!Application.isFocused) return "FAIL application not focused; queued input may not be processed";
        if (!GameplayActive()) return "not in a gameplay state";
        if (SfxService.Instance == null) return "no SfxService";
        var position = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        var eventSystem = EventSystem.current;
        if (eventSystem == null || !eventSystem.isActiveAndEnabled)
        {
            SessionState.SetInt(KeyPrefix + "click.prepared", 0);
            return "FAIL no EventSystem at " + Format(position) + "; " + ProbeRootName + " not created";
        }

        DisarmCapture();
        ResetRow(RealClickRow);
        ResetRow(MissClickRow);
        DestroyProbe();
        CreateProbe();
        SessionState.SetFloat(KeyPrefix + "click.x", position.x);
        SessionState.SetFloat(KeyPrefix + "click.y", position.y);
        SessionState.SetInt(KeyPrefix + "click.prepared", 1);
        return "Prepared " + ProbeRootName + " at " + Format(position) + " eventSystem=True overlay=True editorInputBehavior=" +
               InputSystem.settings.editorInputBehaviorInPlayMode +
               " t=" + Time.time.ToString("0.000", CultureInfo.InvariantCulture);
    }

    public static string ClickPress() { return QueueClick(RealClickRow, true, false); }
    public static string ClickRelease() { return QueueClick(RealClickRow, false, false); }
    public static string ClickMissRelease() { return QueueClick(MissClickRow, false, true); }
    public static string ClickCheck() { return CheckClick(RealClickRow, 1, "mode=real-raycast"); }
    public static string ClickCheckMiss() { return CheckClick(MissClickRow, 0, "mode=real-raycast-control"); }

    /// <summary>
    ///     Presses on the Button. ClickCheck tears the canvas down, so this rebuilds it on the spot when the Miss row
    ///     follows a completed Real row without a second ClickPrepare; it re-runs the same focus/EventSystem checks.
    /// </summary>
    public static string ClickMissPress()
    {
        if (SessionState.GetInt(KeyPrefix + "click.prepared", 0) != 1)
        {
            var rebuilt = ClickPrepare();
            if (rebuilt.StartsWith("FAIL", StringComparison.Ordinal)) return rebuilt;
        }

        return QueueClick(MissClickRow, true, true);
    }

    private static string QueueClick(string row, bool down, bool miss)
    {
        if (!Application.isPlaying) return "not in play mode";
        if (!Prepared()) return "FAIL row=" + row + " call ClickPrepare first";
        var mouse = Mouse.current;
        if (mouse == null) return "FAIL row=" + row + " Mouse.current is null";
        var position = PreparedPosition();
        if (miss && !down) position = new Vector2(Mathf.Clamp(position.x + MissOffsetPixels, 0f, Screen.width - 1f), position.y);
        if (down)
        {
            SetRowFloat(row, "intendedPressX", position.x);
            SetRowFloat(row, "intendedPressY", position.y);
            SetMark(row, Time.time);
        }
        else
        {
            SetRowFloat(row, "intendedReleaseX", position.x);
            SetRowFloat(row, "intendedReleaseY", position.y);
        }

        ArmCapture(row);
        InputSystem.QueueStateEvent(mouse, new MouseState { position = position, buttons = down ? (ushort)1 : (ushort)0 });
        return "queued row=" + row + (down ? " press" : " release") + " at " + Format(position) +
               " editorInputBehavior=" + InputSystem.settings.editorInputBehaviorInPlayMode +
               " captureHandler=" + SessionState.GetString(KeyPrefix + "click.handlerAssembly", string.Empty);
    }

    private static string CheckClick(string row, int expected, string mode)
    {
        if (!Application.isPlaying) { DisarmCapture(); return "not in play mode"; }
        if (!Prepared()) { DisarmCapture(); return "FAIL row=" + row + " call ClickPrepare first"; }

        var played = CountClicks(GetMark(row));
        var focused = Application.isFocused;
        DisarmCapture();
        DestroyProbe();
        SessionState.SetInt(KeyPrefix + "click.prepared", 0);
        var verdict = ClickRowVerdict.Judge(expected, played, focused,
            GetRowInt(row, "pressCaptured") == 1, GetRowInt(row, "releaseCaptured") == 1,
            GetRowFloat(row, "intendedPressX"), GetRowFloat(row, "intendedPressY"),
            GetRowFloat(row, "intendedReleaseX"), GetRowFloat(row, "intendedReleaseY"),
            GetRowFloat(row, "capturedPressX"), GetRowFloat(row, "capturedPressY"),
            GetRowFloat(row, "capturedReleaseX"), GetRowFloat(row, "capturedReleaseY"));
        return verdict + " row=" + row + " cue=UI.Click tag=ui.click " + mode;
    }

    private static int CountClicks(float mark)
    {
        if (mark <= 0f) return -1;
        var buffer = new SfxPlaybackEntry[SfxPlaybackLog.Capacity];
        var count = SfxPlaybackLog.Shared.CopyRecent(buffer);
        var played = 0;
        for (var i = 0; i < count; i++)
        {
            var entry = buffer[i];
            if (entry.Time < mark || entry.CueId != "UI.Click" || entry.SourceTag != "ui.click") continue;
            played++;
        }

        return played;
    }

    private static bool Prepared() => SessionState.GetInt(KeyPrefix + "click.prepared", 0) == 1;
    private static Vector2 PreparedPosition() =>
        new Vector2(SessionState.GetFloat(KeyPrefix + "click.x", 0f), SessionState.GetFloat(KeyPrefix + "click.y", 0f));

    private static void ResetRow(string row)
    {
        SetMark(row, 0f);
        SetRowInt(row, "pressCaptured", 0);
        SetRowInt(row, "releaseCaptured", 0);
        foreach (var edge in new[] { "capturedPress", "capturedRelease", "intendedPress", "intendedRelease" })
        {
            SetRowFloat(row, edge + "X", 0f);
            SetRowFloat(row, edge + "Y", 0f);
        }
    }

    private static void ArmCapture(string row)
    {
        RemoveCaptureHandlers();
        SetClickInt("captureArmed", 1);
        SetClickInt("captureDisposed", 0);
        SetClickInt("deadlineFrame", Time.frameCount + CaptureDeadlineFrames);
        SessionState.SetString(KeyPrefix + "click.activeRow", row);
        SessionState.SetString(KeyPrefix + "click.handlerAssembly", typeof(UiLootBuildSfxProbe).Assembly.GetName().Name);
        _captureHandler = OnAfterInputUpdate;
        InputSystem.onAfterUpdate += _captureHandler;
    }

    private static void OnAfterInputUpdate()
    {
        if (CaptureExpired() || GetClickInt("captureArmed") != 1) { StopCapture(); return; }
        var row = SessionState.GetString(KeyPrefix + "click.activeRow", string.Empty);
        var mouse = Mouse.current;
        if (mouse == null || row.Length == 0) return;
        var pressed = mouse.leftButton.wasPressedThisFrame;
        var released = mouse.leftButton.wasReleasedThisFrame;
        if (!pressed && !released) return;
        var position = mouse.position.ReadValue();
        if (pressed) CaptureEdge(row, "press", position);
        if (!released) return;
        CaptureEdge(row, "release", position);
        StopCapture();
    }

    private static void CaptureEdge(string row, string edge, Vector2 position)
    {
        if (GetRowInt(row, edge + "Captured") == 1) return;
        var prefix = edge == "press" ? "capturedPress" : "capturedRelease";
        SetRowFloat(row, prefix + "X", position.x);
        SetRowFloat(row, prefix + "Y", position.y);
        SetRowInt(row, edge + "Captured", 1);
    }

    private static bool CaptureExpired() => GetClickInt("captureDisposed") == 1 ||
        Time.frameCount > SessionState.GetInt(KeyPrefix + "click.deadlineFrame", int.MaxValue);
    private static void StopCapture()
    {
        SetClickInt("captureArmed", 0);
        if (_captureHandler == null) return;
        InputSystem.onAfterUpdate -= _captureHandler;
        _captureHandler = null;
    }
    private static void DisarmCapture()
    {
        SetClickInt("captureDisposed", 1);
        SetClickInt("captureArmed", 0);
        StopCapture();
        RemoveCaptureHandlers();
        SessionState.SetString(KeyPrefix + "click.handlerAssembly", string.Empty);
    }

    // A run_script call is a fresh assembly, so its -= method-group does not match the older delegate. The older
    // assembly's static field still holds the live delegate; find it by name and remove that exact instance.
    private static void RemoveCaptureHandlers()
    {
        var assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (var i = 0; i < assemblies.Length; i++)
        {
            try
            {
                var type = assemblies[i].GetType("UiLootBuildSfxProbe", false);
                var field = type != null ? type.GetField("_captureHandler", BindingFlags.Static | BindingFlags.NonPublic) : null;
                var handler = field != null ? field.GetValue(null) as Action : null;
                if (handler == null) continue;
                InputSystem.onAfterUpdate -= handler;
                field.SetValue(null, null);
            }
            catch (Exception)
            {
                // A collectible or unloaded run_script assembly cannot own a live delegate; move on.
            }
        }
    }
    private static void CreateProbe()
    {
        var root = new GameObject(ProbeRootName, typeof(RectTransform), typeof(Canvas), typeof(GraphicRaycaster));
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 32767;
        // First child: full-screen raycast target with no Button. An off-Button press/release hits this instead of
        // the world. The Button is the later sibling, so uGUI raycasts it first and it stays clickable.
        var overlayObject = new GameObject("ClickOverlay", typeof(RectTransform), typeof(Image));
        overlayObject.transform.SetParent(root.transform, false);
        var overlayRect = overlayObject.GetComponent<RectTransform>();
        overlayRect.anchorMin = Vector2.zero; overlayRect.anchorMax = Vector2.one;
        overlayRect.offsetMin = Vector2.zero; overlayRect.offsetMax = Vector2.zero;
        var overlayImage = overlayObject.GetComponent<Image>();
        overlayImage.color = new Color(0f, 0f, 0f, 0.01f);
        overlayImage.raycastTarget = true;
        var buttonObject = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.transform.SetParent(root.transform, false);
        var rect = buttonObject.GetComponent<RectTransform>();
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(96f, 48f);
        var image = buttonObject.GetComponent<Image>();
        image.color = new Color(0.1f, 0.1f, 0.1f, 0.35f);
        var button = buttonObject.GetComponent<Button>();
        button.targetGraphic = image;
        // No onClick listener: the temporary Button must not run gameplay code.
    }

    private static void DestroyProbe()
    {
        var root = GameObject.Find(ProbeRootName);
        if (root == null) return;
        // Deterministic teardown of our own temporary root; never touches a scene asset.
        UnityEngine.Object.DestroyImmediate(root);
    }
    private static string FireCommand(Transform player)
    {
        var commands = SquadManager.ResolveRuntimeCommandSystem();
        if (commands == null) return "no CommandSystem";
        SetMark("UI.Confirm", Time.time);
        // Empty member list: this publishes SquadCommandIssuedEvent and the move body returns without moving units.
        commands.ExecuteCommand(SquadCommandType.Move, Array.Empty<SquadMember>(), player.position);
        return "Fired UI.Confirm via CommandSystem.ExecuteCommand members=0 pos=" + Format(player.position) +
               " t=" + Time.time.ToString("0.000", CultureInfo.InvariantCulture);
    }
    private static string FireUiClickDecision()
    {
        var same = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 1, true, true, true);
        var aToB = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 2, true, true, true);
        var noPress = SfxUiClickRules.ShouldPlayOnRelease(false, 0, 1, true, true, true);
        var disabled = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 1, true, false, true);
        var notGameplay = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 1, true, true, false);
        return "Fired UI.Click.Decision (decision only; raycast=no playback=no) same=" + same +
               " aToB=" + aToB + " noPress=" + noPress + " disabled=" + disabled +
               " notGameplay=" + notGameplay;
    }

    private static string CheckUiClickDecision(string row)
    {
        var same = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 1, true, true, true);
        var aToB = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 2, true, true, true);
        var noPress = SfxUiClickRules.ShouldPlayOnRelease(false, 0, 1, true, true, true);
        var disabled = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 1, true, false, true);
        var notGameplay = SfxUiClickRules.ShouldPlayOnRelease(true, 1, 1, true, true, false);
        var pass = same && !aToB && !noPress && !disabled && !notGameplay;
        return (pass ? "PASS" : "FAIL") + " row=" + row + " same=" + same + " aToB=" + aToB +
               " noPress=" + noPress + " disabled=" + disabled + " notGameplay=" + notGameplay +
               " raycast=no played=0 mode=decision-only";
    }
    private static string FireContainerLoot(Transform player, string row)
    {
        if (!CoreEventBus.HasInstance) return "no CoreEventBus";
        SetMark(row, Time.time);
        CoreEventBus.PublishGlobal(new ContainerLootedEvent
        {
            ContainerId = "probe:container",
            Position = player.position,
            ItemCount = 2,
            LooterObject = player.gameObject
        });
        return "Fired " + row + " (event only) cue=Loot.Pickup pos=" + Format(player.position) +
               " t=" + Time.time.ToString("0.000", CultureInfo.InvariantCulture);
    }

    private static string FirePickup(Transform player, string row)
    {
        if (!CoreEventBus.HasInstance) return "no CoreEventBus";
        SetMark(row, Time.time);
        CoreEventBus.PublishGlobal(new ItemPickedUpEvent
        {
            ItemId = "probe:item",
            Quantity = 1,
            Position = player.position,
            LooterObject = player.gameObject
        });
        return "Fired " + row + " (event only) cue=Loot.Pickup pos=" + Format(player.position) +
               " t=" + Time.time.ToString("0.000", CultureInfo.InvariantCulture);
    }
    private static bool TryExpected(string row, out string cueId, out string tag, out bool spatial)
    {
        cueId = string.Empty;
        tag = string.Empty;
        spatial = true;
        switch (row)
        {
            case "UI.Confirm":
                cueId = "UI.Confirm";
                tag = "squad.command";
                spatial = false;
                return true;
            case "Loot.Pickup.Container":
            case "Loot.Pickup.WorldItem":
                cueId = "Loot.Pickup";
                tag = "loot.pickup";
                return true;
            default:
                return false;
        }
    }

    private static bool GameplayActive()
    {
        if (!GameManager.HasInstance) return false;
        var state = GameManager.Instance.CurrentState;
        return state == GameState.LoadingWorld || state == GameState.Playing || state == GameState.Paused;
    }

    private static float DistanceToListener(Vector3 position)
    {
        var listeners = UnityEngine.Object.FindObjectsByType<AudioListener>(FindObjectsSortMode.None);
        for (var i = 0; i < listeners.Length; i++)
        {
            if (listeners[i].isActiveAndEnabled) return (listeners[i].transform.position - position).magnitude;
        }

        return -1f;
    }

    private static string Format(Vector3 value)
    {
        return "(" + value.x.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.y.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.z.ToString("0.0", CultureInfo.InvariantCulture) + ")";
    }

    private static string Format(Vector2 value)
    {
        return "(" + value.x.ToString("0.0", CultureInfo.InvariantCulture) + "," +
               value.y.ToString("0.0", CultureInfo.InvariantCulture) + ")";
    }

    private static Transform FindPlayer()
    {
        var manager = UnitManager.Instance;
        var unit = manager != null ? manager.FindFirstUnitByRole(Zombera.Characters.UnitRole.Player) : null;
        return unit != null ? unit.transform : null;
    }
}
