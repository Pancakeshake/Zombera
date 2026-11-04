// KoFlowProbe.Panel.cs - limit 14: the REAL WorldHUDController + its IKoBodyChoicePresenter.Show, with
// every option pressed through the real Button.onClick.Invoke(). One action per click; a Kill click gets
// its own subject so it cannot end the rest of the test; Kill must not be first (option order and the
// first active button are both recorded). The panel must close on wake and on death. One ScreenCapture
// of the open panel goes to frames\panel.png; if the HUD is genuinely absent the lookup is reported and
// the scenario is notExercised, never simulated.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Zombera.Characters;
using Zombera.Combat;
using Zombera.Interaction;
using Zombera.UI;

public static partial class KoFlowProbe
{
    private enum PanelStage { Lookup, Prepare, Click, Verify, AwakeShow, AwakeCheck, DeathShow, DeathCheck, Shot, Finish }

    private sealed class PanelResult
    {
        public bool HudFound;
        public string Hud = "<none>";
        public string Lookup = "FindFirstObjectByType<WorldHUDController>() then FindObjectsByType(Include)";
        public bool PresenterIsHud;
        public string Status = "notExercised";
        public string Why = string.Empty;
        public string Subject = "<none>";
        public string OptionOrder = "<none>";
        public int KillIndex = -1;
        public string FirstFocused = "<none>";
        public bool ClosedOnWake = false;
        public bool ClosedOnDeath = false;
        public bool KillWasFirst = false;
        public bool OneActionPerClick = true;
        public bool ClickEligible;
        public string Screenshot = "not taken";
        public string Error = string.Empty;
        public readonly List<string> Clicks = new List<string>(4);
    }

    private static PanelResult _panel;
    private static PanelStage _panelStage;
    private static float _panelNext;
    private static WorldHUDController _hud;
    private static IKoBodyChoicePresenter _presenter;
    private static Button[] _panelButtons;
    private static KoBodyAction[] _panelOptions;
    private static Unit _panelTieSubject, _panelKillSubject, _panelHoldSubject;
    private static UnitKnockout _panelHoldKo;
    private static KoBodyAction _panelAction;
    private static int _panelIndex = -1;
    private static int _tiedBefore, _deathBefore;

    private static void BeginPanelScenario()
    {
        _panel = new PanelResult();
        _panelStage = PanelStage.Lookup;
        _panelNext = Time.time + 0.2f;
    }

    private static void TickPanel()
    {
        if (Time.time < _panelNext) return;
        try
        {
            switch (_panelStage)
            {
                case PanelStage.Lookup: PanelLookup(); break;
                case PanelStage.Prepare: PanelPrepare(); break;
                case PanelStage.Click: PanelClick(); break;
                case PanelStage.Verify: PanelVerify(); break;
                case PanelStage.AwakeShow: PanelAwakeShow(); break;
                case PanelStage.AwakeCheck: PanelAwakeCheck(); break;
                case PanelStage.DeathShow: PanelDeathShow(); break;
                case PanelStage.DeathCheck: PanelDeathCheck(); break;
                case PanelStage.Shot: PanelScreenshot(); break;
                default: FinishPanel(); break;
            }
        }
        catch (Exception e)
        {
            _panel.Error = e.GetType().Name + ": " + e.Message;
            Errors.Add("scenario6 panel: " + _panel.Error);
            _panel.Status = "error";
            FinishPanel();
        }
    }

    private static void PanelLookup()
    {
        _hud = UnityEngine.Object.FindFirstObjectByType<WorldHUDController>();
        if (_hud == null)
        {
            var all = UnityEngine.Object.FindObjectsByType<WorldHUDController>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            if (all != null && all.Length > 0) _hud = all[0];
        }
        _panel.HudFound = _hud != null;
        if (_hud == null)
        {
            _panel.Status = "notExercised";
            _panel.Why = "WorldHUDController not in the loaded scene (lookup: " + _panel.Lookup + ")";
            Gaps.Add("scenario6 panel: " + _panel.Why);
            FinishPanel();
            return;
        }
        _panel.Hud = _hud.name + " (" + _hud.GetType().Name + ")";
        _panelButtons = GetInstance(_hud, "_koChoiceButtons") as Button[];
        _panelOptions = GetInstance(_hud, "_koChoiceOptions") as KoBodyAction[];
        if (_panelButtons == null || _panelOptions == null)
        {
            Errors.Add("scenario6 panel: HUD button/option arrays did not resolve");
            _panel.Status = "error";
            FinishPanel();
            return;
        }
        _presenter = KoBodyInteractionProvider.ChoicePresenter;
        _panel.PresenterIsHud = ReferenceEquals(_presenter, _hud);
        if (_presenter == null)
        {
            _panel.Status = "notExercised";
            _panel.Why = "KoBodyInteractionProvider.ChoicePresenter is null; the HUD did not register";
            Gaps.Add("scenario6 panel: " + _panel.Why);
            FinishPanel();
            return;
        }
        _panel.Status = "running";
        _panelAction = KoBodyAction.Tie;
        _panelStage = PanelStage.Prepare;
        _panelNext = Time.time + 0.2f;
    }

    /// <summary>
    ///     One fresh subject per click. Tie and Kill get their own (the tie survives wake, the kill dies);
    ///     Cancel reuses an untied KO'd subject so the wake/death close checks below are meaningful.
    /// </summary>
    private static void PanelPrepare()
    {
        var subject = TakeSubject();
        if (subject == null)
        {
            _panel.Why = "no subject left for the " + _panelAction + " click (pool exhausted)";
            Gaps.Add("scenario6 panel: " + _panel.Why);
            AdvancePanelAction();
            return;
        }
        if (_panelAction == KoBodyAction.Tie) { _panelTieSubject = subject; }
        else if (_panelAction == KoBodyAction.Kill) { _panelKillSubject = subject; }
        else { _panelHoldSubject = subject; _panelHoldKo = null; }
        var target = PanelTarget();
        if (!KnockOutSubject(target))
        {
            _panel.Why = "could not knock out the " + _panelAction + " subject";
            Gaps.Add("scenario6 panel: " + _panel.Why);
            AdvancePanelAction();
            return;
        }
        // The first KO ADDS UnitKnockout; capture it after the takedown, or Wake/Apply run on null.
        if (_panelAction == KoBodyAction.Cancel) _panelHoldKo = target.GetComponent<UnitKnockout>();
        _panel.Subject = NameOf(target);
        _panelStage = PanelStage.Click;
        _panelNext = Time.time + 0.15f;
    }

    private static Unit PanelTarget()
    {
        if (_panelAction == KoBodyAction.Tie) return _panelTieSubject;
        if (_panelAction == KoBodyAction.Kill) return _panelKillSubject;
        return _panelHoldSubject;
    }

    private static void PanelClick()
    {
        var target = PanelTarget();
        if (!ShowPanel(target))
        {
            _panel.Why = "presenter.Show returned false for " + _panelAction;
            Gaps.Add("scenario6 panel: " + _panel.Why);
            AdvancePanelAction();
            return;
        }
        var order = OrderOf(3);
        _panel.OptionOrder = order;
        _panel.KillIndex = IndexOf(KoBodyAction.Kill, 3);
        _panel.KillWasFirst = _panel.KillIndex == 0 || FirstActiveOption() == KoBodyAction.Kill;
        _panel.FirstFocused = FocusedName();
        if (!ModelOrderMatches()) Gaps.Add("scenario6 panel: real order " + order + " differs from KoBodyChoiceModel");
        _panelIndex = IndexOf(_panelAction, 3);
        if (_panelIndex < 0)
        {
            _panel.Why = "the real panel has no button for " + _panelAction;
            Gaps.Add("scenario6 panel: " + _panel.Why);
            AdvancePanelAction();
            return;
        }
        _tiedBefore = _unitTied;
        _deathBefore = _unitDeath;
        // Click-time eligibility is recorded, not assumed: the handler re-checks it and a refused click
        // still closes the panel, so "closed" alone cannot tell a real action from a refused one.
        _panel.ClickEligible = KoBodyChoiceModel.IsActionAllowed(_panelAction, target);
        Events.Add("panel pre-click " + _panelAction + " eligible=" + Bool(_panel.ClickEligible) +
                   " isOut=" + Bool(IsTargetOut(target)) + " tied=" + Bool(unitIsTied(target)) +
                   " actorDowned=" + Bool(UnitIncapacitation.IsDowned(_player)));
        // The Kill click is the probe's own real kill route; mark it so its death is expected. A death
        // from any other source is still unexpected (G2).
        if (_panelAction == KoBodyAction.Kill) MarkExpectedKill(target);
        _panelButtons[_panelIndex].onClick.Invoke();
        if (_panelAction == KoBodyAction.Kill) ClearExpectedKill();
        _panelStage = PanelStage.Verify;
        _panelNext = Time.time + 0.2f;
    }

    private static void PanelVerify()
    {
        var target = PanelTarget();
        var closed = !GetBool(_hud, "_koChoiceVisible");
        var tiedDelta = _unitTied - _tiedBefore;
        var deathDelta = _unitDeath - _deathBefore;
        var passed = closed;
        switch (_panelAction)
        {
            case KoBodyAction.Tie:
                passed &= tiedDelta == 1 && target != null && unitIsTied(target);
                break;
            case KoBodyAction.Kill:
                passed &= deathDelta == 1 && target != null && target.Health != null && target.Health.IsDead;
                break;
            case KoBodyAction.Cancel:
                passed &= tiedDelta == 0 && deathDelta == 0;
                break;
        }
        if (!passed) _panel.OneActionPerClick = false;
        _panel.Clicks.Add(_panelAction + ": index=" + _panelIndex + " closed=" + Bool(closed) +
                          " tied+=" + tiedDelta + " death+=" + deathDelta + " ok=" + Bool(passed));
        Events.Add("panel click " + _panelAction + " index=" + _panelIndex + " closed=" + Bool(closed) +
                   " tied+=" + tiedDelta + " death+=" + deathDelta);
        AdvancePanelAction();
    }

    private static bool unitIsTied(Unit unit)
    {
        var restraint = GetRestraint(unit);
        return GetBool(restraint, "IsTied");
    }

    private static bool IsTargetOut(Unit unit)
    {
        if (unit == null) return false;
        var ko = unit.GetComponent<UnitKnockout>();
        return ko != null && GetBool(ko, "IsOut");
    }

    private static void AdvancePanelAction()
    {
        if (_panelAction == KoBodyAction.Tie) { _panelAction = KoBodyAction.Kill; _panelStage = PanelStage.Prepare; _panelNext = Time.time + 0.2f; return; }
        if (_panelAction == KoBodyAction.Kill) { _panelAction = KoBodyAction.Cancel; _panelStage = PanelStage.Prepare; _panelNext = Time.time + 0.2f; return; }
        if (_panelHoldSubject == null)
        {
            _panel.Why = "no subject for the wake/death close checks";
            Gaps.Add("scenario6 panel: " + _panel.Why);
            _panelStage = PanelStage.Finish;
            _panelNext = Time.time + 0.1f;
            return;
        }
        _panelStage = PanelStage.AwakeShow;
        _panelNext = Time.time + 0.2f;
    }

    private static void PanelAwakeShow()
    {
        if (!ShowPanel(_panelHoldSubject))
        {
            _panel.Why = "Show refused the wake-close subject";
            Gaps.Add("scenario6 panel: " + _panel.Why);
            _panelStage = PanelStage.Finish;
            return;
        }
        InvokeVoid(_panelHoldKo, "Wake");
        _panelStage = PanelStage.AwakeCheck;
        _panelNext = Time.time + 0.35f;
    }

    private static void PanelAwakeCheck()
    {
        _panel.ClosedOnWake = !GetBool(_hud, "_koChoiceVisible");
        Events.Add("panel closedOnWake=" + Bool(_panel.ClosedOnWake));
        if (!_panel.ClosedOnWake) Gaps.Add("scenario6 panel: did not close on wake");
        _panelStage = PanelStage.DeathShow;
        _panelNext = Time.time + 0.2f;
    }

    private static void PanelDeathShow()
    {
        InvokeVoid(_panelHoldKo, "Apply", KoSeconds);
        if (!ShowPanel(_panelHoldSubject))
        {
            _panel.Why = "Show refused the death-close subject";
            Gaps.Add("scenario6 panel: " + _panel.Why);
            _panelStage = PanelStage.Finish;
            return;
        }
        _deathBefore = _unitDeath;
        MarkExpectedKill(_panelHoldSubject);
        InvokeBool(_manager, "TryKillIncapacitated", _player, _panelHoldSubject);
        ClearExpectedKill();
        _panelStage = PanelStage.DeathCheck;
        _panelNext = Time.time + 0.35f;
    }

    private static void PanelDeathCheck()
    {
        _panel.ClosedOnDeath = !GetBool(_hud, "_koChoiceVisible");
        Events.Add("panel closedOnDeath=" + Bool(_panel.ClosedOnDeath) + " deaths+" + (_unitDeath - _deathBefore));
        if (!_panel.ClosedOnDeath) Gaps.Add("scenario6 panel: did not close on death");
        _panelStage = PanelStage.Shot;
        _panelNext = Time.time + 0.1f;
    }

    /// <summary>One real ScreenCapture of the open panel; the file is checked after the frame boundary.</summary>
    private static void PanelScreenshot()
    {
        try
        {
            var probe = TakeSubject();
            if (probe == null || !KnockOutSubject(probe) || !ShowPanel(probe))
            {
                _panel.Screenshot = "not taken: no subject left to hold the panel open";
                Gaps.Add("scenario6 panel: screenshot " + _panel.Screenshot);
                _panelStage = PanelStage.Finish;
                return;
            }
            Directory.CreateDirectory(FramesDir);
            var path = Path.Combine(FramesDir, "panel.png");
            ScreenCapture.CaptureScreenshot(path);
            _panel.Screenshot = path;
            _panelStage = PanelStage.Finish;
            _panelNext = Time.time + 0.4f;
        }
        catch (Exception e)
        {
            _panel.Screenshot = "not taken: " + e.GetType().Name;
            Gaps.Add("scenario6 panel: screenshot " + _panel.Screenshot);
            _panelStage = PanelStage.Finish;
        }
    }

    private static void FinishPanel()
    {
        // p7g: "running" only means the lookup succeeded. exercised requires a real option click.
        if (string.Equals(_panel.Status, "running", StringComparison.Ordinal))
        {
            if (_panel.Clicks.Count > 0) _panel.Status = "exercised";
            else
            {
                _panel.Status = "notExercised";
                if (string.IsNullOrEmpty(_panel.Why)) _panel.Why = "no option was clicked";
                Gaps.Add("scenario6 panel: no option was clicked (" + _panel.Why + ")");
            }
        }
        if (!File.Exists(Path.Combine(FramesDir, "panel.png")) && _panel.Screenshot != "not taken")
            _panel.Screenshot += " (file not present at report time)";
        HidePanel();
        RunLootScenario();  // finally: phase = "pose" and BeginPoseScenario()
    }

    private static bool ShowPanel(Unit target)
    {
        if (_presenter == null || target == null) return false;
        var candidate = new InteractionCandidate
        {
            Provider = KoBodyInteractionProvider.Instance,
            Target = target,
            TargetIndex = target.GetInstanceID(),
            StableKey = target.GetInstanceID(),
            Position = target.transform.position,
            ApproachPoint = target.transform.position,
            Distance = Vector3.Distance(_player.transform.position, target.transform.position),
            FacingAngle = 0f,
            OutOfReach = false
        };
        var query = new InteractionQuery
        {
            Actor = _player,
            ActorPosition = _player.transform.position,
            ActorForward = _player.transform.forward,
            DirectMode = true,
            Reach = 3f
        };
        return _presenter.Show(_player, target, candidate, query) && GetBool(_hud, "_koChoiceVisible");
    }

    private static string OrderOf(int count)
    {
        var text = string.Empty;
        for (var i = 0; i < count; i++) text += (i > 0 ? "," : "") + _panelOptions[i];
        return text;
    }

    private static KoBodyAction FirstActiveOption()
    {
        for (var i = 0; i < _panelButtons.Length; i++)
            if (_panelButtons[i] != null && _panelButtons[i].gameObject.activeSelf) return _panelOptions[i];
        return KoBodyAction.Cancel;
    }

    private static bool ModelOrderMatches()
    {
        var scratch = new KoBodyAction[KoBodyChoiceModel.MaxOptions];
        var count = KoBodyChoiceModel.FillOptions(PanelTarget(), scratch);
        if (count < 1) return false;
        for (var i = 0; i < count; i++)
            if (scratch[i] != _panelOptions[i]) return false;
        return true;
    }

    private static int IndexOf(KoBodyAction action, int count)
    {
        for (var i = 0; i < count && i < _panelOptions.Length; i++)
            if (_panelOptions[i] == action) return i;
        return -1;
    }

    private static string FocusedName()
    {
        var current = EventSystem.current;
        return current != null && current.currentSelectedGameObject != null
            ? current.currentSelectedGameObject.name
            : "<none>";
    }

    private static void HidePanel()
    {
        if (_hud == null) return;
        try { InvokeVoid(_hud, "HideKoBodyChoicePanel"); }
        catch (MissingMemberException) { /* preflight already failed loudly at Start */ }
    }

    private static void ReleasePanel()
    {
        HidePanel();
        _panelButtons = null;
        _panelOptions = null;
        _hud = null;
        _presenter = null;
        _panelTieSubject = null;
        _panelKillSubject = null;
        _panelHoldSubject = null;
        _panelHoldKo = null;
    }

    private static void PanelJson(System.Text.StringBuilder json)
    {
        var panel = _panel ?? new PanelResult();
        json.AppendLine("  \"panel\": {");
        json.AppendLine("    \"status\": \"" + Escape(panel.Status) + "\", \"why\": \"" + Escape(panel.Why) + "\",");
        json.AppendLine("    \"hudFound\": " + Bool(panel.HudFound) + ", \"hud\": \"" + Escape(panel.Hud) +
                        "\", \"lookup\": \"" + Escape(panel.Lookup) + "\",");
        json.AppendLine("    \"presenterIsHud\": " + Bool(panel.PresenterIsHud) + ",");
        json.AppendLine("    \"optionOrder\": \"" + Escape(panel.OptionOrder) + "\", \"killIndex\": " + panel.KillIndex +
                        ", \"killWasFirst\": " + Bool(panel.KillWasFirst) + ", \"firstFocused\": \"" + Escape(panel.FirstFocused) + "\",");
        json.AppendLine("    \"oneActionPerClick\": " + Bool(panel.OneActionPerClick) + ",");
        json.AppendLine("    \"closedOnWake\": " + Bool(panel.ClosedOnWake) + ", \"closedOnDeath\": " + Bool(panel.ClosedOnDeath) + ",");
        json.AppendLine("    \"screenshot\": \"" + Escape(panel.Screenshot) + "\", \"error\": \"" + Escape(panel.Error) + "\",");
        json.Append("    \"clicks\": [");
        for (var i = 0; i < panel.Clicks.Count; i++) json.Append((i > 0 ? ", " : "") + "\"" + Escape(panel.Clicks[i]) + "\"");
        json.AppendLine("]");
        json.AppendLine("  },");
    }
}
