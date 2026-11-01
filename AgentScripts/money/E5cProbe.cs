// E5c live probe: one trade opened through EconomyService.Open, all 17 trade-window sprites resolved
// by the window's own lookup, one Game view screenshot, then close and remove the probe NPC.
// ONE entry, Run(). Run() does NOT block the main thread: it opens the window and returns, and a
// deferred EditorApplication.update tick waits three rendered frames for uGUI layout, asserts the
// sprites, measures the canvas, calls ScreenCapture.CaptureScreenshot, then waits (bounded) for the
// PNG before closing. No save slot is created, loaded or deleted and the save list is never read.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using Zombera.Characters;
using Zombera.Economy;
using Zombera.Economy.Host;
using Zombera.Social;
using Zombera.Systems;
using Zombera.World.Economy.UI;

public static class E5cProbe
{
    private const string ProbeNpcKey = "a:e5cprobe";
    private const string ProbeNpcRoot = "~E5cProbeNpc";
    private const string ShotName = "trade-window.png";
    private const int FramesBeforeShot = 3;
    private const int MaxCaptureFrames = 120;
    private const int MaxWaitSeconds = 30;
    private const float TradePanelRight = 1648f; // 880 + 768, TradeWindowLayout
    private const float TradePanelBottom = 749f; // 191 + 558

    private static readonly string[] SpriteNames =
    {
        "Trade_Window_Large", "Trade_Window_Medium", "Trade_Frame_Title_L",
        "Trade_Bar_Header_A", "Trade_Bar_Header_B", "Trade_Divider_Long",
        "Trade_Scrollbar_A", "Trade_ScrollThumb_Red", "Trade_Btn_Cancel",
        "Trade_Btn_Close_Red", "Trade_Btn_ConfirmTrade_Red", "Trade_Btn_Lock",
        "Trade_Btn_Minus_Red", "Trade_Btn_Swap", "Trade_CashField_Add_Large_Blank",
        "Trade_Dot_Yellow", "Trade_Hazard_Strip",
    };

    private static readonly string[] BorderedSprites =
    {
        "Trade_Window_Large", "Trade_Window_Medium", "Trade_Frame_Title_L",
        "Trade_Bar_Header_A", "Trade_Bar_Header_B", "Trade_Divider_Long",
        "Trade_Scrollbar_A",
    };

    private static EconomyService s_economy;
    private static TradeWindow s_window;
    private static GameObject s_npcObject;
    private static int s_phase;
    private static int s_openFrame;
    private static int s_captureFrame;
    private static int s_cleanupFrame;
    private static double s_started;
    private static bool s_failed;

    public static string ResultPath =>
        Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "money", "e5c", "probe-result.txt"));

    public static string ShotPath =>
        Path.GetFullPath(Path.Combine(Application.dataPath, "..", "artifacts", "money", "e5c", ShotName));

    /// <summary>Opens one trade, schedules the deferred shot, returns immediately. One entry point.</summary>
    public static string Run()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
        File.WriteAllText(ResultPath, "RUN " + DateTime.UtcNow.ToString("o") + "\n");
        if (File.Exists(ShotPath)) File.Delete(ShotPath);
        EditorApplication.update -= Tick;
        s_window = null;
        s_npcObject = null;
        s_started = EditorApplication.timeSinceStartup;
        s_failed = false;

        if (!Application.isPlaying) return FailFast("not playing");
        if (!UnitManager.HasInstance) return FailFast("no UnitManager");
        var player = UnitManager.Instance.FindFirstUnitByRole(UnitRole.Player);
        if (player == null) return FailFast("no player Unit");
        s_economy = EconomyService.Instance;
        if (s_economy == null) return FailFast("no EconomyService.Instance");

        s_npcObject = new GameObject(ProbeNpcRoot);
        var npc = s_npcObject.AddComponent<NpcTalkable>();
        npc.Configure("a", "e5cprobe", "civilian", null);
        Append("NPC path=" + ProbeNpcRoot + " key=" + ProbeNpcKey);

        var session = s_economy.Open(player, ProbeNpcKey, null);
        if (session == null)
        {
            Cleanup();
            return Finish("EconomyService.Open refused " + s_economy.LastRefusal);
        }

        s_window = s_economy.GetComponent<TradeWindow>();
        if (s_window == null || !s_window.IsOpen)
        {
            Cleanup();
            return Finish("no open TradeWindow after Open");
        }

        Append("OPEN pass IsOpen=true mode=" + session.Mode + " session=" + ProbeNpcKey);
        s_openFrame = Time.frameCount;
        s_phase = 0;
        EditorApplication.update += Tick;
        return "STARTED shot=" + ShotPath + " result=" + ResultPath;
    }

    private static void Tick()
    {
        try
        {
            TickPhases();
        }
        catch (Exception error)
        {
            Fail("exception " + error.GetType().Name + ": " + error.Message);
            try { Cleanup(); } catch (Exception closeError) { Fail("cleanup exception " + closeError.Message); }
            Finish("exception");
        }
    }

    private static void TickPhases()
    {
        if (s_phase == 0 && !Application.isPlaying)
        {
            Fail("left play mode before the shot");
            Cleanup();
            return;
        }

        if (s_phase == 0)
        {
            if (EditorApplication.timeSinceStartup - s_started > MaxWaitSeconds)
            {
                Fail("no frame within " + MaxWaitSeconds + " s");
                Cleanup();
                return;
            }

            if (Time.frameCount - s_openFrame < FramesBeforeShot) return;
            AssertSprites();
            AssertBakedLabels();
            MeasureAndCapture();
            s_captureFrame = Time.frameCount;
            s_phase = 1;
            return;
        }

        if (s_phase == 1)
        {
            if (!ShotReady())
            {
                if (Time.frameCount - s_captureFrame <= MaxCaptureFrames) return;
                Fail("screenshot not written within " + MaxCaptureFrames + " frames");
                Cleanup();
                return;
            }

            AppendShotFile();
            Cleanup();
            return;
        }

        if (s_phase == 2)
        {
            if (Time.frameCount - s_cleanupFrame < 1) return;
            var gone = GameObject.Find(ProbeNpcRoot) == null;
            Step("remove", gone, "npcRootGone=" + gone);
            Finish("completed");
        }
    }

    private static void AssertSprites()
    {
        var catalog = TradeWindowSpriteCatalog.Load();
        Step("catalog", catalog != null,
            "ResourcesPath=" + TradeWindowSpriteCatalog.ResourcesPath
            + " name=" + (catalog != null ? catalog.name : "null"));

        var method = typeof(TradeWindow).GetMethod("GetSprite",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (method == null)
        {
            Step("sprites", false, "TradeWindow.GetSprite not found");
            return;
        }

        var missing = new List<string>();
        var zeroBorder = new List<string>();
        var resolved = 0;
        foreach (var name in SpriteNames)
        {
            var sprite = method.Invoke(s_window, new object[] { name }) as Sprite;
            if (sprite == null)
            {
                missing.Add(name);
                continue;
            }

            resolved++;
            if (Array.IndexOf(BorderedSprites, name) >= 0
                && Vector4.Distance(sprite.border, Vector4.zero) <= 0.01f)
            {
                zeroBorder.Add(name);
            }
        }

        var detail = "resolved=" + resolved + "/" + SpriteNames.Length
                     + " missing=" + (missing.Count == 0 ? "none" : string.Join(",", missing));
        Step("sprites", missing.Count == 0, detail);
        Step("borders", zeroBorder.Count == 0,
            "bordered=" + BorderedSprites.Length + " zeroBorder="
            + (zeroBorder.Count == 0 ? "none" : string.Join(",", zeroBorder)));
    }

    /// <summary>The two baked-text buttons must not draw a live label when their sprite resolves.</summary>
    private static void AssertBakedLabels()
    {
        var cancel = s_window.transform.Find("~TradeWindowCanvas/Root/Cancel/CancelLabel");
        var confirm = s_window.transform.Find("~TradeWindowCanvas/Root/Confirm/ConfirmLabel");
        if (cancel == null || confirm == null)
        {
            Step("labels", false, "CancelLabel/ConfirmLabel transform not found");
            return;
        }

        var cancelActive = cancel.gameObject.activeSelf;
        var confirmActive = confirm.gameObject.activeSelf;
        Step("labels", !cancelActive && !confirmActive,
            "cancelActive=" + cancelActive + " confirmActive=" + confirmActive);
    }

    private static void MeasureAndCapture()
    {
        var canvas = s_window.GetComponentInChildren<Canvas>(true);
        var scale = canvas != null ? canvas.scaleFactor : 0f;
        var gameView = Handles.GetMainGameViewSize();
        var panelRight = TradePanelRight * scale;
        var panelBottom = TradePanelBottom * scale;
        var onScreen = scale > 0f
                       && panelRight <= Screen.width + 0.5f
                       && panelBottom <= Screen.height + 0.5f;
        Step("view", onScreen,
            "screen=" + Screen.width + "x" + Screen.height
            + " gameView=" + gameView.x.ToString("0") + "x" + gameView.y.ToString("0")
            + " scale=" + scale.ToString("0.00000")
            + " canvasW=" + (scale > 0f ? (Screen.width / scale).ToString("0.0") : "n/a")
            + " panelRight=" + panelRight.ToString("0.0")
            + " panelBottom=" + panelBottom.ToString("0.0")
            + " onScreen=" + onScreen);
        ScreenCapture.CaptureScreenshot(ShotPath);
        Append("SHOT requested=" + ShotPath);
    }

    private static bool ShotReady()
    {
        if (!File.Exists(ShotPath)) return false;
        return new FileInfo(ShotPath).Length > 0;
    }

    private static void AppendShotFile()
    {
        var bytes = new FileInfo(ShotPath).Length;
        string hash;
        using (var sha = SHA256.Create())
        using (var stream = File.OpenRead(ShotPath))
        {
            hash = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", string.Empty).ToLowerInvariant();
        }

        Append("SHOT file=" + ShotPath + " bytes=" + bytes + " sha256=" + hash);
        Step("shot", bytes > 0, "bytes=" + bytes);
    }

    private static void Cleanup()
    {
        if (s_economy != null) s_economy.CloseSession();
        Step("close", s_window == null || !s_window.IsOpen,
            "IsOpen=" + (s_window != null && s_window.IsOpen));
        if (s_npcObject != null)
        {
            s_npcObject.SetActive(false);
            UnityEngine.Object.Destroy(s_npcObject);
            s_npcObject = null;
        }

        s_phase = 2;
        s_cleanupFrame = Time.frameCount;
    }

    private static string Finish(string detail)
    {
        EditorApplication.update -= Tick;
        Append(s_failed ? "DONE FAIL" : "DONE PASS");
        var text = s_failed ? "DONE FAIL" : "DONE PASS";
        Debug.Log("[E5cProbe] " + text + " " + detail + " result=" + ResultPath);
        return text;
    }

    private static string FailFast(string detail)
    {
        Fail(detail);
        EditorApplication.update -= Tick;
        Append("DONE FAIL");
        Debug.LogWarning("[E5cProbe] DONE FAIL " + detail);
        return "DONE FAIL";
    }

    private static void Fail(string detail)
    {
        s_failed = true;
        Append("FAIL " + detail);
    }

    private static void Step(string name, bool ok, string detail)
    {
        s_failed |= !ok;
        Append((ok ? "PASS " : "FAIL ") + name + " " + detail);
    }

    private static void Append(string line)
    {
        try
        {
            File.AppendAllText(ResultPath, line + "\n");
        }
        catch (Exception error)
        {
            Debug.LogWarning("[E5cProbe] Could not write the result file: " + error.Message);
        }
    }
}
