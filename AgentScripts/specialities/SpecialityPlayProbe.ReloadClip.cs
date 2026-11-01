// SpecialityPlayProbe.ReloadClip.cs - the reload cases' Animator evidence: a per-frame sample of the
// Firearm layer while a reload runs, the clip fraction of the last frame seen in Reload, the
// arms-back wait that times the exit crossfade, and reload.regrip's four measurements: Glock at
// Pistols 1, an unsettled M14 control at Rifles 100, Glock at Pistols 100 and M14 at Rifles 100,
// all but the control after a 0.5 s settle. The layer is read only at run time through the Animator,
// so the probe needs no source change for FirearmReload. Kept out of Cases.cs for the 500-line rule.
using System.Collections;
using System.Text;
using UnityEngine;
using Zombera.Characters;

public static partial class SpecialityPlayProbe
{
    // ── Reload Animator sampling ─────────────────────────────────────────────────────────────

    private const string FirearmLayerName = "Firearm";
    // The game crossfades Reload -> Empty over 0.1 s when the timer ends, then the controller picks a
    // hold state. 1 s is the wait's own deadline; 0.3 s is the pass bound on the exit itself.
    private const float ArmsBackDeadlineSeconds = 1f, ArmsBackPassSeconds = 0.3f;
    private static readonly int ReloadStateHash = Animator.StringToHash("Reload");
    private static readonly int EmptyStateHash = Animator.StringToHash("Empty");
    private static readonly int PistolHoldStateHash = Animator.StringToHash("PistolHold");
    private static readonly int PistolAimStateHash = Animator.StringToHash("PistolAim");
    private static readonly int RifleHoldStateHash = Animator.StringToHash("RifleHold");
    private static readonly int RifleAimStateHash = Animator.StringToHash("RifleAim");

    private static string _reloadFirstState, _reloadBackState;
    private static bool _reloadReloadSeen, _regripEntryPass, _regripAborted;
    private static float _reloadArmsBackSeconds = -1f, _reloadArmsBackFrameDelta;

    /// <summary>The Firearm layer index, or -1 when the player has no Animator or no such layer.</summary>
    private static int FirearmLayer()
    {
        return _animator != null ? _animator.GetLayerIndex(FirearmLayerName) : -1;
    }

    /// <summary>How far through its clip the Firearm layer's current state is.</summary>
    private static float ReadFirearmClipFraction()
    {
        var layer = FirearmLayer();
        return layer < 0 ? -1f : _animator.GetCurrentAnimatorStateInfo(layer).normalizedTime;
    }

    /// <summary>Clears the per-reload Animator evidence before a new reload measurement starts.</summary>
    private static void ResetReloadClipSample()
    {
        _reloadReloadSeen = false;
        _reloadFirstState = null;
        _reloadArmsBackSeconds = -1f;
        _reloadArmsBackFrameDelta = 0f;
        _reloadBackState = null;
    }

    /// <summary>
    ///     One frame of the Firearm layer. Reload counts when its state is the current one, or the next
    ///     one during a transition; the normalized time comes from whichever of the two it is.
    /// </summary>
    private static void SampleReloadFrame()
    {
        var layer = FirearmLayer();
        if (layer < 0) return;
        var current = _animator.GetCurrentAnimatorStateInfo(layer);
        if (_reloadFirstState == null) _reloadFirstState = FirearmStateName(current.shortNameHash);
        if (current.shortNameHash == ReloadStateHash)
        {
            _reloadReloadSeen = true;
            _reloadClipFraction = ReadFirearmClipFraction();
            return;
        }
        if (!_animator.IsInTransition(layer)) return;
        var next = _animator.GetNextAnimatorStateInfo(layer);
        if (next.shortNameHash != ReloadStateHash) return;
        _reloadReloadSeen = true;
        _reloadClipFraction = next.normalizedTime;
    }

    /// <summary>
    ///     Waits for the exit crossfade to land on a state that is neither Reload nor transitioning, at
    ///     most 1 s of game time from the reload timer's end, and records how long that took.
    /// </summary>
    private static IEnumerator WaitFirearmArmsBack(double timerEnd)
    {
        var deadline = timerEnd + ArmsBackDeadlineSeconds;
        while (Time.timeAsDouble < deadline)
        {
            yield return null;
            if (Time.timeAsDouble >= deadline) break;
            _reloadArmsBackFrameDelta = Mathf.Max(_reloadArmsBackFrameDelta, Time.deltaTime);
            if (!TryReadArmsBackState(out var stateHash)) continue;
            _reloadArmsBackSeconds = (float)(Time.timeAsDouble - timerEnd);
            _reloadBackState = FirearmStateName(stateHash);
            yield break;
        }
        _reloadArmsBackSeconds = -1f;
        _reloadBackState = null;
    }

    /// <summary>True once the layer is out of Reload and no longer transitioning, with the state it landed on.</summary>
    private static bool TryReadArmsBackState(out int stateHash)
    {
        stateHash = 0;
        var layer = FirearmLayer();
        if (layer < 0 || _animator.IsInTransition(layer)) return false;
        var current = _animator.GetCurrentAnimatorStateInfo(layer);
        if (current.shortNameHash == ReloadStateHash) return false;
        stateHash = current.shortNameHash;
        return true;
    }

    /// <summary>Names the states the exit is expected to land on; any other state is reported by hash.</summary>
    private static string FirearmStateName(int stateHash)
    {
        if (stateHash == ReloadStateHash) return "Reload";
        if (stateHash == EmptyStateHash) return "Empty";
        if (stateHash == PistolHoldStateHash) return "PistolHold";
        if (stateHash == PistolAimStateHash) return "PistolAim";
        if (stateHash == RifleHoldStateHash) return "RifleHold";
        if (stateHash == RifleAimStateHash) return "RifleAim";
        return "hash" + stateHash;
    }

    // ── reload.regrip ─────────────────────────────────────────────────────────────────────────

    /// <summary>
    ///     Four real swaps: Glock at Pistols 1 after a 0.5 s settle, M14 at Rifles 100 with no settle as
    ///     a control, Glock at Pistols 100 after 0.5 s, then M14 at Rifles 100 after 0.5 s. Each of the
    ///     three checks must show the test source serving it, a measured timer, the Reload state with
    ///     its clip below its own 0.9 exit, and the hands back within 0.3 s plus that wait's slowest
    ///     frame. The control is printed and marked, and does not decide the row.
    /// </summary>
    private static IEnumerator CaseReloadRegrip()
    {
        var row = AddRow("reload.regrip",
            "Glock Pistols 1 (settle 0.5 s), Glock Pistols 100 (0.5 s) and M14 Rifles 100 (0.5 s): servedByTestSource and seconds >= 0; Reload seen with 0 < clip < 0.9; arms back <= 0.3 s + its largest frame step. M14 Rifles 100 with settle 0 is a printed control and is not counted");
        var actual = new StringBuilder();
        yield return MeasureRegripReload(row, actual, GlockItemPath, "Glock", UnitStatKey.Pistols, 1, 0.5f);
        if (_regripAborted) yield break;
        var pass = _regripEntryPass;
        yield return MeasureRegripReload(row, actual, M14ItemPath, "M14", UnitStatKey.Rifles, 100, 0f, true);
        if (_regripAborted) yield break;
        yield return MeasureRegripReload(row, actual, GlockItemPath, "Glock", UnitStatKey.Pistols, 100, 0.5f);
        if (_regripAborted) yield break;
        pass = pass && _regripEntryPass;
        yield return MeasureRegripReload(row, actual, M14ItemPath, "M14", UnitStatKey.Rifles, 100, 0.5f);
        if (_regripAborted) yield break;
        SetRow(row, pass && _regripEntryPass, actual.ToString());
    }

    /// <summary>
    ///     One reload entry for one weapon: its own equip, cancel, ammo capture and finally restore, so a
    ///     refusal cannot leak a test source or ammo state into the next weapon. The level and ammo
    ///     source are set after the settle, immediately before the reload. A <paramref name="control" />
    ///     entry asks the same question but is printed only.
    /// </summary>
    private static IEnumerator MeasureRegripReload(CaseRow row, StringBuilder actual, string itemPath,
        string weaponName, UnitStatKey skill, int level, float settleSeconds, bool control = false)
    {
        _regripEntryPass = false;
        _regripAborted = false;
        var equip = Equip(itemPath, weaponName);
        if (equip != null)
        {
            SetRow(row, false, weaponName + " equip failed: " + equip);
            _regripAborted = true;
            yield break;
        }
        if (_weapon == null || _weapon.EquippedWeapon == null)
        {
            SetRow(row, false, "no WeaponSystem/firearm after equipping " + weaponName);
            _regripAborted = true;
            yield break;
        }
        CancelActiveReload();
        var original = CaptureAmmo();
        if (!original.Valid)
        {
            SetRow(row, false, "no firearm ammo state to snapshot after equipping " + weaponName);
            _regripAborted = true;
            yield break;
        }

        try
        {
            yield return WaitRegripSettle(settleSeconds);
            _stats.SetStat(skill, level);
            if (!PrepareReloadSource(original, 100))
            {
                SetRow(row, false, "cannot install the test ammo source for " + weaponName);
                _regripAborted = true;
                yield break;
            }
            yield return ReloadOnce();
            _regripEntryPass = ReloadEntryPasses();
            actual.Append(weaponName).Append(' ').Append(skill).Append(' ').Append(level)
                .Append(" settle=").Append(F(settleSeconds)).Append('s')
                .Append(control ? " control" : string.Empty).Append(' ')
                .Append(ReloadEntryText()).Append(RegripEntrySuffix(control));
        }
        finally
        {
            RestoreAmmoState(original);
        }
    }

    /// <summary>
    ///     Waits by the reload clock after the equip and keeps the player alive. The equip can rebuild the
    ///     rig graph, so this is what separates a settled reload from the same-frame swap the control asks
    ///     about. A zero settle does not yield: equip and reload stay in one frame.
    /// </summary>
    private static IEnumerator WaitRegripSettle(float settleSeconds)
    {
        var deadline = Time.timeAsDouble + settleSeconds;
        while (Time.timeAsDouble < deadline)
        {
            KeepAlive();
            yield return null;
        }
    }

    /// <summary>The row's per-entry verdict; a control's verdict is printed but never counted.</summary>
    private static string RegripEntrySuffix(bool control)
    {
        if (control) return _regripEntryPass ? " control-not-counted; " : " control-FAIL-not-counted; ";
        return _regripEntryPass ? "; " : " FAIL; ";
    }

    /// <summary>
    ///     The Animator evidence one reload just sampled, read after its <c>ReloadOnce</c>. The caller
    ///     labels it so a same-frame equip and a settled reload can be told apart. <c>sampleStep</c> is
    ///     the slowest frame step seen while waiting for the hands to come back.
    /// </summary>
    private static string ReloadSampleText()
    {
        return "reloadSeen=" + Bool(_reloadReloadSeen) + " first=" + (_reloadFirstState ?? "none") +
               " clip=" + F(_reloadClipFraction) + " armsBack=" + F(_reloadArmsBackSeconds) +
               " sampleStep=" + F(_reloadArmsBackFrameDelta) + " backState=" + (_reloadBackState ?? "none");
    }

    /// <summary>Every reload fact the row reads, including the evidence of which source served it.</summary>
    private static string ReloadEntryText()
    {
        return "seconds=" + F(_reloadSeconds) + " " + ReloadSampleText() + " [" + ReloadEvidence() + "]" +
               (_reloadRefusal != null ? " refused=" + _reloadRefusal : string.Empty);
    }

    private static bool ReloadEntryPasses()
    {
        var clipOk = _reloadReloadSeen && _reloadClipFraction > 0f && _reloadClipFraction < 0.9f;
        var armsOk = _reloadArmsBackSeconds >= 0f &&
                     _reloadArmsBackSeconds <= ArmsBackPassSeconds + _reloadArmsBackFrameDelta;
        return _reloadServedByTestSource && _reloadSeconds >= 0f && clipOk && armsOk;
    }
}
