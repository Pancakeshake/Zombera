// KoFlowProbe.Pose.cs - limit 11's picture: ONE real fall and ONE real get-up, sampled at 8 evenly
// spaced moments across each clip's real length (not the fall re-triggered eight times). Two probe-owned
// cameras (front, side) frame the subject; each sample is Camera.Render -> RenderTexture -> ReadPixels ->
// EncodeToPNG, and the 8 fall-front + 8 fall-side + 8 get-up-front + 8 get-up-side tiles become one
// contact sheet per subject in frames\. Hip height and XZ displacement are recorded per frame.
// Priority: unarmed male, unarmed female, then armed (melee/pistol). Anything not captured is a named
// gap. Cameras, RenderTextures and the weapon state are released on EVERY exit (ReleasePose).
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using Zombera.Characters;
using Zombera.Combat;

public static partial class KoFlowProbe
{
    private const int PoseTileWidth = 320;
    private const int PoseTileHeight = 240;
    private const int PoseSamples = 8;
    private const int PoseMaxSubjects = 3;
    private const float PoseFallFallbackSeconds = 1f;   // stated fallback when the animator exposes no clip
    private const float PoseDeadlineMargin = 45f;
    private const float PoseSubjectWaitSeconds = 12f;   // bounded wait for a KO'd/getting-up pick inside the 190 s budget

    private enum PoseStage { Idle, FallStart, FallWait, Fall, GetUpStart, GetUpWait, GetUp, Compose, NextSubject, Done }

    private sealed class PoseFrameSample
    {
        public string Phase;
        public int Index;
        public float T;
        public float HipHeight;
        public float XzDisplacement;
        public float ClipSeconds;
    }

    private sealed class PoseSubjectResult
    {
        public Unit Unit;
        public string Label = "<none>";
        public string Role = "<none>";
        public string Sex = "notAsserted";
        public string Arm = "unarmed";
        public string FallClip = "<none>";
        public string GetUpClip = "<none>";
        public float FallSeconds;
        public float GetUpSeconds;
        public bool ApplyRootMotion;
        public string Status = "notExercised";
        public string Error = string.Empty;
        public string Sheet = "<none>";
        public readonly List<PoseFrameSample> Frames = new List<PoseFrameSample>(16);
    }

    private static readonly List<PoseSubjectResult> _poseResults = new List<PoseSubjectResult>(4);
    private static readonly List<Color32[]> _poseTiles = new List<Color32[]>(PoseSamples * 4);
    private static readonly List<KeyValuePair<WeaponSystem, bool>> _poseWeaponRestore = new List<KeyValuePair<WeaponSystem, bool>>(4);
    private static List<Unit> _poseQueue;
    private static PoseSubjectResult _poseSubject;
    private static PoseStage _poseStage;
    private static Camera _poseFront, _poseSide;
    private static RenderTexture _poseFrontRt, _poseSideRt;
    private static Animator _poseAnimator;
    private static UnitKnockout _poseKo;
    private static Vector3 _poseOriginXz, _poseFacing;
    private static float _poseNext, _posePhaseStart, _poseLength;
    private static int _poseCursor, _poseStep;
    private static Unit _poseWaitUnit;
    private static float _poseWaitUntil;

    private static void BeginPoseScenario()
    {
        _phase = "pose";
        _poseStage = PoseStage.Idle;
        // A scenario zombie that outlived its phase must not stand in the sheet's shot.
        ReleaseZombies();
        _poseResults.Clear();
        _poseSubject = null;
        _poseWaitUnit = null;
        _poseWaitUntil = 0f;
        _poseQueue = BuildPoseQueue();
        _poseCursor = 0;
        CreatePoseCameras();
        if (_poseQueue.Count == 0)
        {
            _pose = "notExercised: no living human subject for the fall/get-up sheet";
            Gaps.Add("scenario7 pose: " + _pose);
            _poseStage = PoseStage.Done;
            _poseNext = Time.time + 0.1f;
            return;
        }
        _poseNext = Time.time + 0.2f;
        _poseStage = PoseStage.NextSubject;
    }

    /// <summary>
    ///     Priority order from the brief: unarmed male, unarmed female, then armed (melee, then pistol).
    ///     Exactly one of each is selected, so three males cannot fill the sheet and hide the missing female.
    /// </summary>
    private static List<Unit> BuildPoseQueue()
    {
        var candidates = new List<Unit>(8);
        var all = UnitManager.Instance != null ? UnitManager.Instance.GetAllActiveUnits() : new List<Unit>();
        for (var i = 0; i < all.Count; i++)
        {
            var unit = all[i];
            if (unit == null || !unit.IsAlive || unit == _player) continue;
            if (unit.GetComponent<ZombieController>() != null) continue;
            if (candidates.Contains(unit)) continue;
            candidates.Add(unit);
        }
        AddPoseIfUsable(candidates, _survivor);
        AddPoseIfUsable(candidates, _second);
        AddPoseIfUsable(candidates, _zombieSubject);
        for (var i = 0; i < _poseReserve.Count; i++) AddPoseIfUsable(candidates, _poseReserve[i]);
        candidates.Sort((a, b) => PoseRank(a).CompareTo(PoseRank(b)));

        var selected = new List<Unit>(PoseMaxSubjects);
        AddFirstRanked(selected, candidates, 0);
        AddFirstRanked(selected, candidates, 1);
        var armed = AddFirstArmed(selected, candidates);
        // A busy ranked pick (p7g: the loot subject was still in its 1.83 s get-up when pose began
        // 0.35 s after Wake) must not starve the sheet. Fill the remaining slots with live candidates,
        // still in rank order, so the ranked picks keep priority and the next one can be photographed.
        for (var i = 0; i < candidates.Count && selected.Count < PoseMaxSubjects; i++)
            if (candidates[i] != null && !selected.Contains(candidates[i])) selected.Add(candidates[i]);
        if (selected.Count == 0) return selected;
        if (IndexOfRank(selected, 0) < 0) Gaps.Add("scenario7 pose: no unarmed male subject (priority 1) — named gap");
        if (IndexOfRank(selected, 1) < 0) Gaps.Add("scenario7 pose: no unarmed female subject (priority 2) — named gap");
        if (!armed) Gaps.Add("scenario7 pose: no armed subject that can be made through the real equipment path (priority 3) — named gap");
        return selected;
    }

    private static void AddFirstRanked(List<Unit> selected, List<Unit> candidates, int rank)
    {
        for (var i = 0; i < candidates.Count && selected.Count < PoseMaxSubjects; i++)
        {
            var unit = candidates[i];
            if (selected.Contains(unit) || PoseRank(unit) != rank) continue;
            selected.Add(unit);
            return;
        }
    }

    private static bool AddFirstArmed(List<Unit> selected, List<Unit> candidates)
    {
        for (var i = 0; i < candidates.Count && selected.Count < PoseMaxSubjects; i++)
        {
            var unit = candidates[i];
            if (selected.Contains(unit) || PoseRank(unit) < 2) continue;
            selected.Add(unit);
            return true;
        }
        return false;
    }

    private static int IndexOfRank(List<Unit> selected, int rank)
    {
        for (var i = 0; i < selected.Count; i++) if (PoseRank(selected[i]) == rank) return i;
        return -1;
    }

    private static void AddPoseIfUsable(List<Unit> candidates, Unit unit)
    {
        if (unit == null || !unit.IsAlive || candidates.Contains(unit)) return;
        if (unit.GetComponent<ZombieController>() != null) return;
        candidates.Add(unit);
    }

    private static int PoseRank(Unit unit)
    {
        var arm = ArmOf(unit);
        if (arm == "unarmed") return SexOf(unit) == "female" ? 1 : 0;
        return arm == "melee" ? 2 : 3;
    }

    private static void TickPose()
    {
        if (Time.time < _poseNext) return;
        if (_poseStage != PoseStage.Done && Time.time - _startedAt > MaxRunSeconds - PoseDeadlineMargin)
        {
            Gaps.Add("scenario7 pose: stopped at the " + F(MaxRunSeconds - PoseDeadlineMargin) + " s deadline");
            _poseStage = PoseStage.Done;
        }
        try
        {
            switch (_poseStage)
            {
                case PoseStage.FallStart: PoseFallStart(); break;
                case PoseStage.FallWait: PoseFallBegin(); break;
                case PoseStage.Fall: PoseSampleStep(false); break;
                case PoseStage.GetUpStart: PoseGetUpStart(); break;
                case PoseStage.GetUpWait: PoseGetUpBegin(); break;
                case PoseStage.GetUp: PoseSampleStep(true); break;
                case PoseStage.Compose: PoseCompose(); break;
                case PoseStage.NextSubject: PoseNextSubject(); break;
                default: PoseFinish(); break;
            }
        }
        catch (Exception e)
        {
            if (_poseSubject != null) { _poseSubject.Status = "error"; _poseSubject.Error = e.GetType().Name + ": " + e.Message; }
            Errors.Add("scenario7 pose: " + e.GetType().Name + ": " + e.Message);
            _poseStage = PoseStage.Compose;
        }
    }

    private static void PoseNextSubject()
    {
        // Do NOT set Done on entry: the bounded wait below returns with the stage still NextSubject so the
        // next tick retries the same candidate. Setting Done here made the default TickPose branch call
        // PoseFinish on the very next tick (0 sheets, no named reason) whenever the first candidate was
        // KO'd or getting up.
        while (_poseCursor < _poseQueue.Count)
        {
            var unit = _poseQueue[_poseCursor];
            if (unit == null || !unit.IsAlive)
            {
                _poseCursor++;
                Gaps.Add("scenario7 pose: a queued subject was dead or destroyed before its sheet; no frame taken — named gap");
                continue;
            }
            var ko = unit.GetComponent<UnitKnockout>();
            if (ko != null && (GetBool(ko, "IsOut") || GetBool(ko, "IsGettingUp")))
            {
                // A busy subject is waited for inside the run budget; a skip stays a named gap.
                if (!ReferenceEquals(_poseWaitUnit, unit)) { _poseWaitUnit = unit; _poseWaitUntil = Time.time + PoseSubjectWaitSeconds; }
                if (Time.time < _poseWaitUntil) { _poseNext = Time.time + 0.5f; return; }
                _poseCursor++;
                Gaps.Add("scenario7 pose (" + unit.name + "): knocked out or getting up at selection, not ready inside the " +
                         F(PoseSubjectWaitSeconds) + " s wait; no frame taken — named gap");
                continue;
            }
            _poseCursor++;
            if (IsTiedUnit(unit))
            {
                Gaps.Add("scenario7 pose (" + unit.name + "): tied at selection; no frame taken — named gap");
                continue;
            }
            if (!AvatarReady(unit))
            {
                Gaps.Add("scenario7 pose (" + unit.name + "): avatar not ready; no frame taken — named gap");
                continue;
            }
            var subject = new PoseSubjectResult
            {
                Unit = unit,
                Label = unit.name,
                Role = unit.Role.ToString(),
                Sex = SexOf(unit),
                Arm = ArmOf(unit)
            };
            _poseSubject = subject;
            _poseResults.Add(subject);
            _poseWaitUnit = null;
            _poseWaitUntil = 0f;
            _poseAnimator = unit.GetComponentInChildren<Animator>();
            _poseKo = ko;
            _poseFacing = unit.transform.forward;
            if (_poseFacing.sqrMagnitude < 0.01f) _poseFacing = Vector3.forward;
            DrawWeapon(unit);
            subject.ApplyRootMotion = _poseAnimator != null && _poseAnimator.applyRootMotion;
            _poseStage = PoseStage.FallStart;
            _poseNext = Time.time + 0.2f;
            return;
        }
        _poseStage = PoseStage.Done;
        _poseNext = Time.time + 0.1f;
    }

    private static void PoseFallStart()
    {
        var unit = _poseSubject != null ? _poseSubject.Unit : null;
        _poseOriginXz = unit != null ? new Vector3(unit.transform.position.x, 0f, unit.transform.position.z) : Vector3.zero;
        if (unit == null || !AvatarReady(unit))
        {
            FailPoseSubject("avatar not ready at the fall; no frame taken");
            return;
        }
        if (!KnockOutSubject(unit))
        {
            FailPoseSubject("TryResolveMeleeTakedown did not put the pose subject out");
            return;
        }
        _poseAnimator = unit.GetComponentInChildren<Animator>();
        _poseKo = unit.GetComponent<UnitKnockout>();
        // The KnockedOut transition has a 0.1 s duration; reading the current clip in the same frame
        // reports the previous (idle) clip and its length. One settle frame first.
        _poseStep = 0;
        _poseTiles.Clear();
        for (var i = 0; i < PoseSamples * 4; i++) _poseTiles.Add(null);
        _poseStage = PoseStage.FallWait;
        _poseNext = Time.time + 0.15f;
    }

    /// <summary>Reads the fall clip after the controller has entered it, then starts the sampled window.</summary>
    private static void PoseFallBegin()
    {
        _posePhaseStart = Time.time;
        _poseLength = Mathf.Max(0.2f, ClipSeconds(_poseAnimator, PoseFallFallbackSeconds, out var clipName));
        _poseSubject.FallSeconds = _poseLength;
        _poseSubject.FallClip = clipName;
        _poseStage = PoseStage.Fall;
        _poseNext = _posePhaseStart;
    }

    private static void PoseGetUpStart()
    {
        var unit = _poseSubject != null ? _poseSubject.Unit : null;
        if (unit == null || _poseKo == null) { FailPoseSubject("no UnitKnockout for the get-up"); return; }
        InvokeVoid(_poseKo, "Wake");
        _poseStage = PoseStage.GetUpWait;   // one frame for the controller to enter its get-up state
        _poseNext = Time.time + 0.15f;
    }

    private static void PoseGetUpBegin()
    {
        _posePhaseStart = Time.time;
        _poseLength = Mathf.Max(0.2f, ClipSeconds(_poseAnimator, 1.8333334f, out var clipName));
        _poseSubject.GetUpSeconds = _poseLength;
        _poseSubject.GetUpClip = clipName;
        _poseStep = 0;
        _poseStage = PoseStage.GetUp;
        _poseNext = _posePhaseStart;
    }

    private static void PoseSampleStep(bool getUp)
    {
        if (_poseSubject == null) { _poseStage = PoseStage.Done; return; }
        var due = _posePhaseStart + _poseLength * (_poseStep + 0.5f) / PoseSamples;
        if (Time.time < due) { _poseNext = due; return; }
        CapturePoseSample(getUp);
        _poseStep++;
        if (_poseStep < PoseSamples)
        {
            _poseNext = _posePhaseStart + _poseLength * (_poseStep + 0.5f) / PoseSamples;
            return;
        }
        _poseStage = getUp ? PoseStage.Compose : PoseStage.GetUpStart;
        _poseNext = Time.time + 0.05f;
    }

    /// <summary>Renders both cameras from the subject's CURRENT root, so a real fall is followed, not framed.</summary>
    private static void CapturePoseSample(bool getUp)
    {
        var unit = _poseSubject.Unit;
        var p = unit.transform.position;
        var facing = _poseFacing;
        var right = Vector3.Cross(Vector3.up, facing).normalized;
        // Frame the WHOLE body from its current renderer bounds: a fixed 3.2 m shot framed the legs of a
        // fallen body and left the torso out of the tile.
        var bounds = PoseBounds(unit, p);
        var target = bounds.center;
        var extent = Mathf.Max(0.75f, bounds.extents.magnitude);
        var halfFov = _poseFront.fieldOfView * 0.5f * Mathf.Deg2Rad;
        var distance = Mathf.Max(3.2f, extent / Mathf.Tan(halfFov) * 1.15f);

        _poseFront.transform.position = target + facing * distance;
        _poseFront.transform.LookAt(target);
        _poseSide.transform.position = target + right * distance;
        _poseSide.transform.LookAt(target);

        var front = RenderTile(_poseFront, _poseFrontRt);
        var side = RenderTile(_poseSide, _poseSideRt);
        var row = getUp ? 2 : 0;
        _poseTiles[row * PoseSamples + _poseStep] = front;
        _poseTiles[(row + 1) * PoseSamples + _poseStep] = side;

        var hips = _poseAnimator != null ? _poseAnimator.GetBoneTransform(HumanBodyBones.Hips) : null;
        _poseSubject.Frames.Add(new PoseFrameSample
        {
            Phase = getUp ? "getUp" : "fall",
            Index = _poseStep,
            T = Time.time - _posePhaseStart,
            ClipSeconds = _poseLength,
            HipHeight = hips != null ? hips.position.y - p.y : -1f,
            XzDisplacement = Vector3.Distance(new Vector3(p.x, 0f, p.z), _poseOriginXz)
        });
    }

    /// <summary>Union of the subject's renderer bounds, in world space; a 1.8 m box fallback.</summary>
    private static Bounds PoseBounds(Unit unit, Vector3 fallbackCenter)
    {
        var renderers = unit.GetComponentsInChildren<Renderer>(true);
        var found = false;
        var bounds = new Bounds();
        for (var i = 0; i < renderers.Length; i++)
        {
            var renderer = renderers[i];
            if (renderer == null || !renderer.enabled || renderer is ParticleSystemRenderer) continue;
            if (!found) { bounds = renderer.bounds; found = true; }
            else bounds.Encapsulate(renderer.bounds);
        }
        return found ? bounds : new Bounds(fallbackCenter + Vector3.up * 0.9f, new Vector3(1f, 1.8f, 1f));
    }

}
