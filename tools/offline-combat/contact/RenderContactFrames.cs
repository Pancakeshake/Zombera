// RenderContactFrames - bounded editor job. Run until it reports ALL DONE:
//   unity command run_script --project-path A:/Zombera --file tools/offline-combat/contact/RenderContactFrames.cs --entry RenderContactFrames.RenderNext
// Each call renders the next <= 4 incomplete clips (well under the CLI's 30 s timeout) to
// artifacts/offline-combat/contact/frames/<clip>/fNNN.png (256x320) and rewrites progress.txt from complete folders.
// Reuses MeasureContactFrames' clip table, rig loading and manual PlayableGraph sampling in a preview scene (no play
// mode, no save). Orthographic side view perpendicular to frame-0 hips forward. BUDGET: 16 clips x 80 frames.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.SceneManagement;

public static class RenderContactFrames
{
    private const int MaxClips = 16;
    private const int MaxFramesPerClip = 80;
    private const int MaxClipsPerCall = 4;
    private const double Fps = 30.0;
    private const int Width = 256;
    private const int Height = 320;
    private const float CallBudgetSeconds = 18f;

    private const string PlayerRig = "Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab";
    private const string ZombieRig = "Assets/01_Game/04_Zombies/Retopo/Hazmat/Hazmat_Retopo.fbx";

    private static readonly string[] BoneNames = {"Hips", "Head", "LeftHand", "RightHand", "LeftFoot", "RightFoot" };

    private sealed class ClipSpec { public string Path, Clip, Style, RigPath; public float ExpectedLength; }

    private sealed class RigInstance
    {
        public GameObject Root;
        public Animator Animator;
        public Transform[] Bones, Nodes;
        public Renderer[] Renderers;
        public SkinnedMeshRenderer[] Skins;
        public Mesh[] BakedSkins;
        public bool BakeWithScale;
        public string SkinNote; // null until CalibrateSkins has run for this rig
    }

    public static string RenderNext()
    {
        List<ClipSpec> specs = BuildClipTable();
        string framesRoot = Path.Combine(ResolveArtifactsRoot(), "frames");
        string budgetError = CheckBudget(specs);
        if (budgetError != null) return budgetError;

        var done = new HashSet<string>(StringComparer.Ordinal);
        foreach (var spec in specs) if (IsClipComplete(framesRoot, spec)) done.Add(spec.Clip);

        WriteProgress(framesRoot, specs, done);
        if (done.Count == specs.Count) return "ALL DONE";

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var rendered = new List<string>(MaxClipsPerCall);
        var skinNotes = new List<string>(2);
        var rigs = new Dictionary<string, RigInstance>(StringComparer.Ordinal);
        Scene preview = default(Scene);
        GameObject cameraObject = null, keyLightObject = null, fillLightObject = null;
        RenderTexture target = null;
        Texture2D readback = null;

        try
        {
            preview = EditorSceneManager.NewPreviewScene();
            cameraObject = CreateSceneObject("~ContactSheetCamera", preview);
            keyLightObject = CreateSceneObject("~ContactSheetKey", preview);
            fillLightObject = CreateSceneObject("~ContactSheetFill", preview);
            Camera camera = cameraObject.AddComponent<Camera>();
            ConfigureCamera(camera);
            camera.scene = preview; // without this the camera draws the open scene, not the rig
            Light keyLight = ConfigureLight(keyLightObject, 1.15f, Color.white);
            Light fillLight = ConfigureLight(fillLightObject, 0.45f, new Color(0.66f, 0.72f, 0.82f));
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            target.antiAliasing = 1;
            target.Create();
            readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            foreach (var spec in specs)
            {
                if (rendered.Count >= MaxClipsPerCall) break;
                if (done.Contains(spec.Clip)) continue;
                RenderOne(spec, framesRoot, preview, rigs, camera, keyLight, fillLight, target, readback);
                done.Add(spec.Clip);
                rendered.Add(spec.Style);
                WriteProgress(framesRoot, specs, done);
                if (clock.Elapsed.TotalSeconds >= CallBudgetSeconds) break;
            }
        }
        catch (Exception exception)
        {
            return "RenderContactFrames ERROR: " + exception.GetType().Name + ": " + exception.Message;
        }
        finally
        {
            foreach (var pair in rigs) skinNotes.Add(pair.Value.SkinNote);
            ReleaseRigs(rigs);
            DestroyObject(cameraObject);
            DestroyObject(keyLightObject);
            DestroyObject(fillLightObject);
            if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
            if (preview.IsValid() && preview.isLoaded) EditorSceneManager.ClosePreviewScene(preview);
        }

        return "RENDERED " + done.Count + "/" + specs.Count + " (clips: " + string.Join(", ", rendered) + ") skins: " +
               string.Join("; ", skinNotes);
    }

    private static void RenderOne(ClipSpec spec, string framesRoot, Scene preview,
        Dictionary<string, RigInstance> rigs, Camera camera, Light keyLight, Light fillLight,
        RenderTexture target, Texture2D readback)
    {
        AnimationClip clip = LoadClip(spec);
        int lastFrame = ExpectedFrames(spec.ExpectedLength) - 1;
        RigInstance rig = GetRig(rigs, spec.RigPath, preview);
        string folder = Path.Combine(framesRoot, spec.Clip);
        PrepareFolder(folder);

        PlayableGraph graph = PlayableGraph.Create("RenderContactFrames");
        try
        {
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "contact-sheets", rig.Animator);
            AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            output.SetSourcePlayable(playable);
            graph.Play();

            SampleBounds(graph, playable, rig, lastFrame, out Bounds bounds, out Vector3 hipsForward);
            FrameCamera(camera, bounds, hipsForward, out Vector3 viewDirection);
            keyLight.transform.rotation = Quaternion.LookRotation(viewDirection, Vector3.up);
            fillLight.transform.rotation = Quaternion.LookRotation(-viewDirection, Vector3.up);

            for (int frame = 0; frame <= lastFrame; frame++)
            {
                playable.SetTime(frame / Fps);
                graph.Evaluate(0f);
                BakeSkins(rig);
                RenderFrame(camera, target, readback, Path.Combine(folder, FrameName(frame)));
            }
        }
        finally
        {
            if (graph.IsValid()) graph.Destroy();
        }
    }

    private static void SampleBounds(PlayableGraph graph, AnimationClipPlayable playable, RigInstance rig,
        int lastFrame, out Bounds bounds, out Vector3 hipsForward)
    {
        bounds = new Bounds(rig.Bones[0].position, Vector3.zero);
        hipsForward = Vector3.forward;

        for (int frame = 0; frame <= lastFrame; frame++)
        {
            playable.SetTime(frame / Fps);
            graph.Evaluate(0f);
            BakeSkins(rig);
            if (frame == 0 && rig.SkinNote == null) CalibrateSkins(rig);
            if (frame == 0) hipsForward = rig.Bones[0].forward;

            foreach (Transform node in rig.Nodes) bounds.Encapsulate(node.position);
            EncapsulateRendererBounds(rig.Renderers, ref bounds);
        }
    }

    private static void EncapsulateRendererBounds(Renderer[] renderers, ref Bounds bounds)
    {
        for (int index = 0; index < renderers.Length; index++)
        {
            if (!renderers[index].enabled || !renderers[index].gameObject.activeInHierarchy) continue;
            Bounds rendererBounds = renderers[index].bounds;
            Vector3 size = rendererBounds.size;
            // A skinned renderer can report a stale or uninitialised box; a ~1.9 m character cannot be this big.
            if (Mathf.Max(size.x, Mathf.Max(size.y, size.z)) > 5f) continue;
            if (rendererBounds.center.sqrMagnitude > 100f) continue;
            bounds.Encapsulate(rendererBounds);
        }
    }

    private static void FrameCamera(Camera camera, Bounds bounds, Vector3 hipsForward, out Vector3 viewDirection)
    {
        Vector3 flatForward = hipsForward;
        flatForward.y = 0f;
        if (flatForward.sqrMagnitude < 1e-6f) flatForward = Vector3.forward;
        flatForward.Normalize();

        // Screen right is the hips forward axis, so forward reach reads left -> right.
        viewDirection = Vector3.Cross(flatForward, Vector3.up);
        if (viewDirection.sqrMagnitude < 1e-6f) viewDirection = Vector3.forward;
        viewDirection.Normalize();

        Vector3 half = bounds.size * 0.5f;
        float halfWidth = Mathf.Abs(flatForward.x) * half.x + Mathf.Abs(flatForward.y) * half.y +
                          Mathf.Abs(flatForward.z) * half.z;
        float halfHeight = half.y;
        float halfDepth = Mathf.Abs(viewDirection.x) * half.x + Mathf.Abs(viewDirection.y) * half.y +
                          Mathf.Abs(viewDirection.z) * half.z;

        halfWidth *= 1.12f; // padding
        halfHeight *= 1.12f;
        halfDepth *= 1.12f;

        float aspect = (float)Width / Height;
        camera.orthographic = true;
        camera.orthographicSize = Mathf.Max(0.25f, Mathf.Max(halfHeight, halfWidth / aspect));

        float distance = halfDepth + 1.5f;
        camera.transform.position = bounds.center - viewDirection * distance;
        camera.transform.rotation = Quaternion.LookRotation(viewDirection, Vector3.up);
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = distance + halfDepth + 1.5f;
    }

    private static void RenderFrame(Camera camera, RenderTexture target, Texture2D readback, string path)
    {
        camera.targetTexture = target;
        camera.Render();

        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = target;
        readback.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
        readback.Apply(false);
        RenderTexture.active = previous;

        byte[] png = readback.EncodeToPNG();
        if (png == null || png.Length == 0) throw new InvalidOperationException("PNG encode failed for " + path);
        File.WriteAllBytes(path, png);
    }

    private static void ConfigureCamera(Camera camera)
    {
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        camera.cullingMask = ~0;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        camera.depth = -100f;
    }

    private static Light ConfigureLight(GameObject lightObject, float intensity, Color color)
    {
        Light light = lightObject.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.color = color;
        light.shadows = LightShadows.None;
        return light;
    }

    private static GameObject CreateSceneObject(string name, Scene preview)
    {
        var gameObject = new GameObject(name);
        EditorSceneManager.MoveGameObjectToScene(gameObject, preview);
        return gameObject;
    }

    private static void DestroyObject(GameObject gameObject)
    {
        if (gameObject != null) UnityEngine.Object.DestroyImmediate(gameObject);
    }

    private static string CheckBudget(List<ClipSpec> specs)
    {
        if (specs.Count > MaxClips) return "RenderContactFrames EXHAUSTED: " + specs.Count + " clips, cap " + MaxClips;
        foreach (var spec in specs)
        {
            int frames = ExpectedFrames(spec.ExpectedLength);
            if (frames > MaxFramesPerClip)
            {
                return "RenderContactFrames EXHAUSTED: " + spec.Clip + " needs " + frames + " frames, cap " + MaxFramesPerClip;
            }
        }
        return null; // <= 16 clips of <= 80 frames each bounds the total
    }

    private static AnimationClip LoadClip(ClipSpec spec)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(spec.Path);
        if (clip == null) throw new InvalidOperationException("clip not found: " + spec.Path);
        if (Mathf.Abs(clip.length - spec.ExpectedLength) > 0.02f)
        {
            throw new InvalidOperationException("clip length changed: " + spec.Clip + " is " + clip.length.ToString(
                "0.####", CultureInfo.InvariantCulture) + "s, expected " + spec.ExpectedLength.ToString("0.####", CultureInfo.InvariantCulture));
        }
        return clip;
    }

    private static RigInstance GetRig(Dictionary<string, RigInstance> rigs, string path, Scene preview)
    {
        // Only the rig in use may be visible: a rig kept from an earlier clip would stand in the shot.
        foreach (var pair in rigs) pair.Value.Root.SetActive(string.Equals(pair.Key, path, StringComparison.Ordinal));
        if (rigs.TryGetValue(path, out RigInstance rig)) return rig;
        rig = CreateRig(path, preview);
        rigs.Add(path, rig);
        return rig;
    }

    // Edit-mode skinning does not follow a manually evaluated graph, so each frame's skin is baked into a proxy mesh.
    private static void CreateSkinProxies(RigInstance rig)
    {
        rig.Skins = rig.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        rig.BakedSkins = new Mesh[rig.Skins.Length];
        for (int index = 0; index < rig.Skins.Length; index++)
        {
            SkinnedMeshRenderer skin = rig.Skins[index];
            var proxy = new GameObject("~BakedSkin");
            proxy.transform.SetParent(skin.transform, false);
            rig.BakedSkins[index] = new Mesh { name = "~BakedSkin" };
            proxy.AddComponent<MeshFilter>().sharedMesh = rig.BakedSkins[index];
            MeshRenderer proxyRenderer = proxy.AddComponent<MeshRenderer>();
            proxyRenderer.sharedMaterials = skin.sharedMaterials; proxyRenderer.enabled = skin.enabled;
            skin.enabled = false;
        }
    }

    private static void BakeSkins(RigInstance rig)
    {
        for (int index = 0; index < rig.Skins.Length; index++) rig.Skins[index].BakeMesh(rig.BakedSkins[index], rig.BakeWithScale);
    }

    // BakeMesh's scale convention differs between rigs (an FBX rig carries a 0.01 armature scale), so the proxy placement
    // is chosen against ground truth: of {bake with/without scale} x {proxy local scale 1, 1/lossyScale}, keep the one
    // whose baked height best matches the skeleton's. Reported in the result line so a misfit cannot pass silently.
    private static void CalibrateSkins(RigInstance rig)
    {
        float skeletonHeight = SkeletonHeight(rig.Bones);
        float bestError = float.MaxValue;
        bool bestBake = false; int bestPlacement = 0;
        for (int candidate = 0; candidate < 4; candidate++)
        {
            float error = TrySkinCandidate(rig, candidate >= 2, candidate % 2, skeletonHeight);
            if (error >= bestError) continue;
            bestError = error;
            bestBake = candidate >= 2;
            bestPlacement = candidate % 2;
        }
        float fit = TrySkinCandidate(rig, bestBake, bestPlacement, skeletonHeight);
        rig.SkinNote = rig.Root.name + ":bakeScale=" + bestBake + ",placement=" + (bestPlacement == 0 ? "local" : "unscaled") +
                       ",skeletonH=" + skeletonHeight.ToString("0.00", CultureInfo.InvariantCulture) +
                       ",logFit=" + fit.ToString("0.00", CultureInfo.InvariantCulture);
        if (fit <= 0.3f) return;
        // No candidate fits (e.g. the bake came back empty): fall back to the live skin, and say so.
        rig.SkinNote += ",UNFIT->live-skin";
        foreach (var skin in rig.Skins) { skin.enabled = true; skin.transform.Find("~BakedSkin").gameObject.SetActive(false); }
        rig.Skins = new SkinnedMeshRenderer[0];
    }

    private static float TrySkinCandidate(RigInstance rig, bool bakeWithScale, int placement, float skeletonHeight)
    {
        rig.BakeWithScale = bakeWithScale;
        BakeSkins(rig);
        float tallest = 0f;
        for (int index = 0; index < rig.Skins.Length; index++)
        {
            Transform proxy = rig.Skins[index].transform.Find("~BakedSkin");
            Vector3 lossy = rig.Skins[index].transform.lossyScale;
            proxy.localScale = placement == 0 ? Vector3.one : new Vector3(1f / lossy.x, 1f / lossy.y, 1f / lossy.z);
            tallest = Mathf.Max(tallest, proxy.GetComponent<MeshRenderer>().bounds.size.y);
        }
        return Mathf.Abs(Mathf.Log10(Mathf.Max(tallest, 1e-6f) / Mathf.Max(skeletonHeight, 1e-3f)));
    }

    private static float SkeletonHeight(Transform[] bones)
    {
        float low = float.MaxValue, high = float.MinValue;
        foreach (Transform bone in bones) { low = Mathf.Min(low, bone.position.y); high = Mathf.Max(high, bone.position.y); }
        return high - low;
    }

    private static RigInstance CreateRig(string path, Scene preview)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (prefab == null) throw new InvalidOperationException("rig not found: " + path);
        GameObject root = PrefabUtility.InstantiatePrefab(prefab, preview) as GameObject;
        if (root == null)
        {
            root = UnityEngine.Object.Instantiate(prefab);
            EditorSceneManager.MoveGameObjectToScene(root, preview);
        }

        root.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        root.transform.localScale = Vector3.one;
        Animator animator = root.GetComponent<Animator>();
        if (animator == null) animator = root.GetComponentInChildren<Animator>(true);
        if (animator == null) throw new InvalidOperationException("rig has no Animator: " + path);
        if (animator.avatar == null || !animator.avatar.isHuman) throw new InvalidOperationException("not Humanoid: " + path);
        animator.enabled = true;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        var bones = new Transform[BoneNames.Length];
        for (int index = 0; index < bones.Length; index++)
        {
            bones[index] = animator.GetBoneTransform((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), BoneNames[index]));
            if (bones[index] == null) throw new InvalidOperationException("rig lacks bone " + BoneNames[index] + ": " + path);
        }
        var rig = new RigInstance { Root = root, Animator = animator, Bones = bones, Nodes = root.GetComponentsInChildren<Transform>(true) };
        CreateSkinProxies(rig);
        rig.Renderers = root.GetComponentsInChildren<Renderer>(true);
        return rig;
    }

    private static void ReleaseRigs(Dictionary<string, RigInstance> rigs)
    {
        foreach (var pair in rigs)
        {
            if (pair.Value.Root != null) UnityEngine.Object.DestroyImmediate(pair.Value.Root);
            if (pair.Value.BakedSkins == null) continue;
            foreach (Mesh baked in pair.Value.BakedSkins) UnityEngine.Object.DestroyImmediate(baked);
        }
        rigs.Clear();
    }

    private static bool IsClipComplete(string framesRoot, ClipSpec spec)
    {
        string folder = Path.Combine(framesRoot, spec.Clip);
        if (!Directory.Exists(folder)) return false;
        int frames = ExpectedFrames(spec.ExpectedLength);
        for (int frame = 0; frame < frames; frame++) if (!File.Exists(Path.Combine(folder, FrameName(frame)))) return false;
        return true;
    }

    private static void PrepareFolder(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (string stale in Directory.GetFiles(folder, "*.png")) File.Delete(stale);
    }

    private static void WriteProgress(string framesRoot, List<ClipSpec> specs, HashSet<string> done)
    {
        Directory.CreateDirectory(framesRoot);
        var text = new StringBuilder();
        text.AppendLine("# RenderContactFrames progress - derived from complete frame folders.");
        foreach (var spec in specs)
        {
            if (done.Contains(spec.Clip)) text.AppendLine("done=" + spec.Clip);
        }
        text.AppendLine("rendered=" + done.Count.ToString(CultureInfo.InvariantCulture) + "/" +
                        specs.Count.ToString(CultureInfo.InvariantCulture));
        File.WriteAllText(Path.Combine(framesRoot, "progress.txt"), text.ToString(), new UTF8Encoding(false));
    }

    private static int ExpectedFrames(float length)
    {
        return Mathf.RoundToInt(length * (float)Fps) + 1;
    }

    private static string FrameName(int frame)
    {
        return "f" + frame.ToString("000", CultureInfo.InvariantCulture) + ".png";
    }

    private static string ResolveArtifactsRoot()
    {
        string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        return Path.Combine(projectRoot, "artifacts", "offline-combat", "contact");
    }

    private static List<ClipSpec> BuildClipTable()
    {
        var clips = new List<ClipSpec>(MaxClips);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Punch_Jab.anim", "Jab", PlayerRig, 0.86666673f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Punch_Cross.anim", "Cross", PlayerRig, 1f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Hook.anim", "Hook", PlayerRig, 0.4666667f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Uppercut.anim", "Uppercut", PlayerRig, 1.0666667f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Knee.anim", "Knee", PlayerRig, 0.86666673f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Kick.anim", "LowKick", PlayerRig, 1.1f);
        Add(clips, "Assets/02_Shared/Animations/Players/Combat/Armature_Melee_Combo.anim", "Combo", PlayerRig, 2.266667f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_A.anim", "SwordSlash", PlayerRig, 0.36666667f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_B.anim", "SwordLightB", PlayerRig, 0.43333337f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_C.anim", "SwordLightC", PlayerRig, 0.86666673f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Light_D.anim", "SwordLightD", PlayerRig, 1.6666667f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Sword_Heavy_A.anim", "SwordHeavyA", PlayerRig, 0.73333335f);
        Add(clips, "Assets/02_Shared/Animations/Players/Bow/Armature_Bow_Shoot.anim", "BowShoot", PlayerRig, 0.6666667f);
        Add(clips, "Assets/02_Shared/Animations/Players/Bow/Armature_Bow_Notch.anim", "BowNotch", PlayerRig, 2.5000002f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Zombie_Bite.anim", "ZombieBite", ZombieRig, 1.5000001f);
        Add(clips, "Assets/02_Shared/Animations/UAL_Converted/Zombie_Scratch.anim", "ZombieScratch", ZombieRig, 1.8000001f);
        return clips;
    }

    private static void Add(List<ClipSpec> clips, string path, string style, string rig, float expectedLength)
    {
        clips.Add(new ClipSpec { Path = path, Clip = Path.GetFileNameWithoutExtension(path), Style = style,
                                 RigPath = rig, ExpectedLength = expectedLength });
    }
}
