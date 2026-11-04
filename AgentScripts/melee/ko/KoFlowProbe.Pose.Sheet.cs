// KoFlowProbe.Pose.Sheet.cs - split of the pose partial: camera framing from the body's renderer
// bounds, tile rendering, sheet composition and camera/RenderTexture teardown.
using System;
using System.IO;
using UnityEngine;

public static partial class KoFlowProbe
{
    private static Color32[] RenderTile(Camera cam, RenderTexture rt)
    {
        cam.targetTexture = rt;
        cam.Render();
        cam.targetTexture = null;
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        var texture = new Texture2D(PoseTileWidth, PoseTileHeight, TextureFormat.RGB24, false);
        texture.ReadPixels(new Rect(0, 0, PoseTileWidth, PoseTileHeight), 0, 0);
        texture.Apply();
        var pixels = texture.GetPixels32();
        RenderTexture.active = previous;
        UnityEngine.Object.Destroy(texture);
        return pixels;
    }

    private static void PoseCompose()
    {
        var subject = _poseSubject;
        if (subject == null) { _poseStage = PoseStage.NextSubject; return; }
        try
        {
            var sheet = new Texture2D(PoseTileWidth * PoseSamples, PoseTileHeight * 4, TextureFormat.RGB24, false);
            var filled = 0;
            for (var row = 0; row < 4; row++)
            {
                for (var col = 0; col < PoseSamples; col++)
                {
                    var tile = _poseTiles[row * PoseSamples + col];
                    if (tile == null) continue;
                    sheet.SetPixels32(col * PoseTileWidth, (3 - row) * PoseTileHeight, PoseTileWidth, PoseTileHeight, tile);
                    filled++;
                }
            }
            sheet.Apply();
            Directory.CreateDirectory(FramesDir);
            var slug = subject.Label.Replace(' ', '-').Replace('/', '-');
            var path = Path.Combine(FramesDir, "pose-" + subject.Arm + "-" + slug + ".png");
            File.WriteAllBytes(path, sheet.EncodeToPNG());
            UnityEngine.Object.Destroy(sheet);
            subject.Sheet = path;
            subject.Status = filled == PoseSamples * 4 ? "exercised" : "partial: " + filled + "/" + PoseSamples * 4 + " tiles";
            Events.Add("pose " + subject.Label + " arm=" + subject.Arm + " sex=" + subject.Sex +
                       " fall=" + F(subject.FallSeconds) + "s getUp=" + F(subject.GetUpSeconds) + "s tiles=" + filled);
        }
        catch (Exception e)
        {
            subject.Status = "error";
            subject.Error = e.GetType().Name + ": " + e.Message;
            Errors.Add("scenario7 pose: " + subject.Error);
            Gaps.Add("scenario7 pose (" + subject.Label + "): compose failed, no sheet written — " + subject.Error);
        }
        _poseStage = PoseStage.NextSubject;
        _poseNext = Time.time + 0.2f;
    }

    private static void FailPoseSubject(string why)
    {
        if (_poseSubject != null) { _poseSubject.Status = "notExercised"; _poseSubject.Error = why; }
        Gaps.Add("scenario7 pose (" + (_poseSubject != null ? _poseSubject.Label : "?") + "): " + why);
        _poseStage = PoseStage.NextSubject;
        _poseNext = Time.time + 0.1f;
    }

    private static void PoseFinish()
    {
        var captured = 0;
        for (var i = 0; i < _poseResults.Count; i++) if (_poseResults[i].Status == "exercised") captured++;
        if (captured == 0)
            Gaps.Add("scenario7 pose: 0 subject sheet(s); " + _poseResults.Count + " subject(s) admitted from " +
                     (_poseQueue != null ? _poseQueue.Count : 0) + " candidate(s) — no frame was written, see the named gap above");
        _pose = captured + " subject sheet(s) captured; gaps=" + Gaps.Count;
        ReleasePose();
        Finish();
    }

    /// <summary>The clip's real length from the animator; the stated fallback when no clip is exposed.</summary>
    private static float ClipSeconds(Animator animator, float fallback, out string clipName)
    {
        clipName = "<fallback " + F(fallback) + "s>";
        if (animator == null) return fallback;
        var clips = animator.GetCurrentAnimatorClipInfo(0);
        for (var i = 0; i < clips.Length; i++)
        {
            if (clips[i].clip == null) continue;
            clipName = clips[i].clip.name;
            return clips[i].clip.length;
        }
        return fallback;
    }

    /// <summary>Classification only; the draw is a separate, once-per-subject side effect (DrawWeapon).</summary>
    private static string ArmOf(Unit unit)    {
        var weapon = unit != null ? unit.GetComponentInChildren<WeaponSystem>() : null;
        if (weapon == null || weapon.EquippedWeapon == null) return "unarmed";
        if (weapon.IsBowEquipped) return "bow";
        return weapon.IsRangedWeaponEquipped ? "pistol" : "melee";
    }

    private static void DrawWeapon(Unit unit)
    {
        var weapon = unit != null ? unit.GetComponentInChildren<WeaponSystem>() : null;
        if (weapon == null || weapon.EquippedWeapon == null || !weapon.IsSheathed) return;
        _poseWeaponRestore.Add(new KeyValuePair<WeaponSystem, bool>(weapon, true));
        weapon.SetSheathed(false);
    }

    /// <summary>
    ///     Best-effort sex from UMA's race name (UMA_Core is a package, so reflect by type NAME only). Not
    ///     asserted when no avatar/race is found - the report says so rather than guessing.
    /// </summary>
    private static string SexOf(Unit unit)
    {
        if (unit == null) return "notAsserted";
        var components = unit.GetComponentsInChildren<Component>(true);
        for (var i = 0; i < components.Length; i++)
        {
            var component = components[i];
            if (component == null || component.GetType().Name != "DynamicCharacterAvatar") continue;
            var race = component.GetType().GetProperty("activeRace", BindingFlags.Public | BindingFlags.Instance)?.GetValue(component);
            if (race == null) continue;
            var type = race.GetType();
            var raceName = type.GetField("raceName", BindingFlags.Public | BindingFlags.Instance)?.GetValue(race) as string
                           ?? type.GetProperty("raceName", BindingFlags.Public | BindingFlags.Instance)?.GetValue(race) as string;
            if (string.IsNullOrEmpty(raceName)) continue;
            return raceName.IndexOf("Female", StringComparison.OrdinalIgnoreCase) >= 0 ? "female" : "male";
        }
        return "notAsserted";
    }

    private static void CreatePoseCameras()
    {
        _poseFront = CreatePoseCamera("~KoFlowProbePoseFront", out _poseFrontRt);
        _poseSide = CreatePoseCamera("~KoFlowProbePoseSide", out _poseSideRt);
    }

    private static Camera CreatePoseCamera(string name, out RenderTexture rt)
    {
        var host = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
        var camera = host.AddComponent<Camera>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.09f, 0.11f, 0.13f, 1f);
        camera.fieldOfView = 40f;
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = 60f;
        camera.enabled = false;
        rt = new RenderTexture(PoseTileWidth, PoseTileHeight, 24, RenderTextureFormat.ARGB32) { name = name + "RT" };
        rt.Create();
        return camera;
    }

    private static void ReleasePose()
    {
        DestroyPoseCamera(ref _poseFront, ref _poseFrontRt);
        DestroyPoseCamera(ref _poseSide, ref _poseSideRt);
        for (var i = 0; i < _poseWeaponRestore.Count; i++)
            if (_poseWeaponRestore[i].Key != null) _poseWeaponRestore[i].Key.SetSheathed(_poseWeaponRestore[i].Value);
        _poseWeaponRestore.Clear();
        _poseTiles.Clear();
        _poseStage = PoseStage.Idle;
    }

    private static void DestroyPoseCamera(ref Camera camera, ref RenderTexture rt)
    {
        if (camera != null) UnityEngine.Object.DestroyImmediate(camera.gameObject);
        camera = null;
        if (rt != null) { rt.Release(); UnityEngine.Object.DestroyImmediate(rt); }
        rt = null;
    }
}
