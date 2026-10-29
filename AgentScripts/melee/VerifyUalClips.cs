// VerifyUalClips.cs - P3 read-only clip audit for the melee slot. Run:
//   unity command run_script --project-path A:/Zombera --file AgentScripts/melee/VerifyUalClips.cs --entry VerifyUalClips.Run
//
// For each clip it counts float-curve bindings in BOTH fields (binding.path names a Generic bone;
// binding.propertyName names a Humanoid muscle with an empty path), samples the clip on the baked UMA
// player rig in an isolated preview scene with a manual PlayableGraph, records RightHand/Hips travel and
// renders ONE contact PNG at the frame of maximum right-hand travel. Never opens/edits/saves a scene.
// Bounded: 10 clips x 80 samples, one rig. Deletes every object it creates.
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

public static class VerifyUalClips
{
    private const string RigPath = "Assets/00_Inbox/Characters/UmaCivilians/Civilian_Baked_20260119.prefab";
    private const int MaxClips = 10;
    private const int MaxSamples = 80;
    private const double Fps = 30.0;
    private const int Width = 256;
    private const int Height = 320;
    private const float PassTravelMeters = 0.01f;

    private sealed class ClipSpec
    {
        public string Label;
        public string Path;
    }

    private sealed class RigInstance
    {
        public GameObject Root;
        public Animator Animator;
        public Transform Hips;
        public Transform RightHand;
        public Transform[] Nodes;
        public SkinnedMeshRenderer[] Skins;
        public Mesh[] BakedSkins;
        public bool BakeWithScale;
        public bool Calibrated;
        public Renderer[] Renderers;
    }

    [Serializable]
    private sealed class ClipResult
    {
        public string clip;
        public string path;
        public string source;
        public float lengthSeconds;
        public int samples;
        public int floatCurveBindings;
        public int genericPathBindings;
        public int humanoidMuscleBindings;
        public int genericBoneNameHits;
        public float rightHandTravelMeters;
        public float hipsTravelMeters;
        public float maxBoneTravelMeters;
        public int contactFrame;
        public float contactTimeSeconds;
        public string png;
        public string error;
        public bool pass;
    }
    public static string Run()
    {
        var specs = BuildClipTable();
        if (specs.Count > MaxClips) return "EXHAUSTED: " + specs.Count + " clips, cap " + MaxClips;
        var deletedRoots = DeleteProbeRoots(); // before creating anything (AGENTS finding 10)
        var outputDir = Path.Combine(ProjectRoot(), "artifacts", "melee", "p3");
        Directory.CreateDirectory(outputDir);

        var results = new List<ClipResult>(specs.Count);
        var rigs = new List<RigInstance>(specs.Count);
        Scene preview = default(Scene);
        GameObject cameraObject = null, keyObject = null, fillObject = null;
        RenderTexture target = null;
        Texture2D readback = null;
        try
        {
            preview = EditorSceneManager.NewPreviewScene();
            for (var i = 0; i < specs.Count; i++) rigs.Add(CreateRig(preview, 60f + (4f * i)));
            cameraObject = CreateSceneObject("~MeleeClipCamera", preview);
            keyObject = CreateSceneObject("~MeleeClipKey", preview);
            fillObject = CreateSceneObject("~MeleeClipFill", preview);
            var camera = cameraObject.AddComponent<Camera>();
            ConfigureCamera(camera, preview);
            var key = ConfigureLight(keyObject, 1.15f, Color.white);
            var fill = ConfigureLight(fillObject, 0.45f, new Color(0.66f, 0.72f, 0.82f));
            target = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32);
            target.antiAliasing = 1;
            target.Create();
            readback = new Texture2D(Width, Height, TextureFormat.RGB24, false);

            for (var i = 0; i < specs.Count; i++)
            {
                for (var r = 0; r < rigs.Count; r++) rigs[r].Root.SetActive(r == i);
                try { results.Add(SampleClip(specs[i], rigs[i], preview, camera, key, fill, target, readback, outputDir)); }
                catch (Exception exception)
                {
                    results.Add(new ClipResult { clip = specs[i].Label, path = specs[i].Path, error = exception.GetType().Name + ": " + exception.Message });
                }
            }
        }
        catch (Exception exception)
        {
            return "VerifyUalClips ERROR: " + exception.GetType().Name + ": " + exception.Message;
        }
        finally
        {
            foreach (var rig in rigs) DestroyRig(rig);
            Destroy(cameraObject);
            Destroy(keyObject);
            Destroy(fillObject);
            if (target != null) { target.Release(); UnityEngine.Object.DestroyImmediate(target); }
            if (readback != null) UnityEngine.Object.DestroyImmediate(readback);
            if (preview.IsValid() && preview.isLoaded) EditorSceneManager.ClosePreviewScene(preview);
        }

        var passed = 0;
        foreach (var result in results) if (result.pass) passed++;
        WriteJson(Path.Combine(outputDir, "p3-clips.json"), results, passed, deletedRoots);
        return "VerifyUalClips " + (passed == results.Count ? "PASS" : "FAIL") + " " + passed + "/" + results.Count +
               " clips, deletedProbeRoots=" + deletedRoots.Count + ", p3-clips.json + " + results.Count + " PNGs -> " + outputDir;
    }

    private static List<string> DeleteProbeRoots()
    {
        var deleted = new List<string>(8);
        for (var s = 0; s < SceneManager.sceneCount; s++)
        {
            var scene = SceneManager.GetSceneAt(s);
            if (!scene.IsValid() || !scene.isLoaded) continue;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root == null || !root.name.StartsWith("~", StringComparison.Ordinal)) continue;
                deleted.Add(scene.name + "/" + root.name);
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
        return deleted;
    }
    private static void DestroyRig(RigInstance rig)
    {
        if (rig == null) return;
        if (rig.Root != null) UnityEngine.Object.DestroyImmediate(rig.Root);
        if (rig.BakedSkins != null) foreach (var mesh in rig.BakedSkins) if (mesh != null) UnityEngine.Object.DestroyImmediate(mesh);
    }

    private static ClipResult SampleClip(ClipSpec spec, RigInstance rig, Scene preview, Camera camera, Light key,
        Light fill, RenderTexture target, Texture2D readback, string outputDir)
    {
        var clip = LoadClip(spec);
        if (clip == null) throw new InvalidOperationException("clip not found: " + spec.Path);

        var result = new ClipResult
        {
            clip = spec.Label,
            path = spec.Path,
            source = spec.Path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) ? "anim" : "fbx",
            lengthSeconds = clip.length,
            samples = 0
        };
        CountBindings(clip, result);

        var sampleCount = Mathf.Clamp(Mathf.RoundToInt(clip.length * (float)Fps) + 1, 2, MaxSamples);
        result.samples = sampleCount;
        var firstRight = Vector3.zero; var firstHips = Vector3.zero;
        var bestRightTravel = 0f;
        var bestFrame = 0;
        var bestTime = 0f;
        var hipsTravel = 0f;
        var hipsForward = Vector3.forward;
        var bounds = new Bounds(rig.Hips.position, Vector3.zero);

        var graph = PlayableGraph.Create("VerifyUalClips");
        try
        {
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(graph, "melee-clip-audit", rig.Animator);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            playable.SetApplyPlayableIK(false);
            output.SetSourcePlayable(playable);
            graph.Play();
            for (var frame = 0; frame < sampleCount; frame++)
            {
                var time = sampleCount <= 1 ? 0f : (float)(clip.length * frame / (sampleCount - 1.0));
                playable.SetTime(time);
                graph.Evaluate(0f);
                if (frame == 0)
                {
                    firstRight = rig.RightHand.position;
                    firstHips = rig.Hips.position;
                    hipsForward = rig.Hips.forward;
                    if (!rig.Calibrated) { CalibrateSkins(rig); rig.Calibrated = true; }
                }
                var rightTravel = Vector3.Distance(firstRight, rig.RightHand.position);
                hipsTravel = Mathf.Max(hipsTravel, Vector3.Distance(firstHips, rig.Hips.position));
                if (rightTravel > bestRightTravel) { bestRightTravel = rightTravel; bestFrame = frame; bestTime = time; }
                foreach (var node in rig.Nodes) bounds.Encapsulate(node.position);
            }
            result.rightHandTravelMeters = bestRightTravel;
            result.hipsTravelMeters = hipsTravel;
            result.maxBoneTravelMeters = Mathf.Max(bestRightTravel, hipsTravel);
            result.contactFrame = bestFrame;
            result.contactTimeSeconds = bestTime;
            result.pass = result.genericPathBindings == 0 && result.maxBoneTravelMeters > PassTravelMeters;

            playable.SetTime(bestTime);
            graph.Evaluate(0f);
            BakeSkins(rig);
            FrameCamera(camera, bounds, hipsForward);
            key.transform.rotation = Quaternion.LookRotation(camera.transform.forward, Vector3.up);
            fill.transform.rotation = Quaternion.LookRotation(-camera.transform.forward, Vector3.up);
            var png = Path.Combine(outputDir, spec.Label + ".png");
            RenderFrame(camera, target, readback, png);
            result.png = png;
        }
        finally
        {
            if (graph.IsValid()) graph.Destroy();
        }
        return result;
    }

    private static AnimationClip LoadClip(ClipSpec spec)
    {
        if (spec.Path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
            return AssetDatabase.LoadAssetAtPath<AnimationClip>(spec.Path);
        foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(spec.Path))
        {
            var clip = asset as AnimationClip;
            if (clip != null) return clip;
        }
        return null;
    }
    private static void CountBindings(AnimationClip clip, ClipResult result)
    {
        var bindings = AnimationUtility.GetCurveBindings(clip);
        result.floatCurveBindings = bindings.Length;
        foreach (var binding in bindings)
        {
            if (string.IsNullOrEmpty(binding.path)) result.humanoidMuscleBindings++;
            else
            {
                result.genericPathBindings++;
                var path = binding.path;
                if (path.IndexOf("pelvis", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("spine_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("upperarm_", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("root", StringComparison.OrdinalIgnoreCase) >= 0)
                    result.genericBoneNameHits++;
            }
        }
    }
    private static RigInstance CreateRig(Scene preview, float x)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RigPath);
        if (prefab == null) throw new InvalidOperationException("rig not found: " + RigPath);
        var root = PrefabUtility.InstantiatePrefab(prefab, preview) as GameObject;
        if (root == null)
        {
            root = UnityEngine.Object.Instantiate(prefab);
            EditorSceneManager.MoveGameObjectToScene(root, preview);
        }
        root.transform.position = new Vector3(x, 0f, 0f); // AGENTS finding 10: never at the origin, one slot per clip
        root.transform.rotation = Quaternion.identity; root.transform.localScale = Vector3.one;

        var animator = root.GetComponent<Animator>() ?? root.GetComponentInChildren<Animator>(true);
        if (animator == null || animator.avatar == null || !animator.avatar.isHuman)
            throw new InvalidOperationException("not a Humanoid rig: " + RigPath);
        animator.enabled = true;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        var hips = animator.GetBoneTransform(HumanBodyBones.Hips);
        var right = animator.GetBoneTransform(HumanBodyBones.RightHand);
        if (hips == null || right == null) throw new InvalidOperationException("rig lacks Hips/RightHand: " + RigPath);

        var rig = new RigInstance
        {
            Root = root,
            Animator = animator,
            Hips = hips,
            RightHand = right,
            Nodes = root.GetComponentsInChildren<Transform>(true)
        };
        CreateSkinProxies(rig);
        rig.Renderers = root.GetComponentsInChildren<Renderer>(true);
        return rig;
    }
    private static void CreateSkinProxies(RigInstance rig)
    {
        rig.Skins = rig.Root.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        rig.BakedSkins = new Mesh[rig.Skins.Length];
        for (var index = 0; index < rig.Skins.Length; index++)
        {
            var skin = rig.Skins[index];
            var proxy = new GameObject("~BakedSkin");
            proxy.transform.SetParent(skin.transform, false);
            rig.BakedSkins[index] = new Mesh { name = "~BakedSkin" };
            proxy.AddComponent<MeshFilter>().sharedMesh = rig.BakedSkins[index];
            var renderer = proxy.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = skin.sharedMaterials;
            renderer.enabled = skin.enabled;
            skin.enabled = false;
        }
    }
    private static void BakeSkins(RigInstance rig)
    {
        for (var index = 0; index < rig.Skins.Length; index++)
            rig.Skins[index].BakeMesh(rig.BakedSkins[index], rig.BakeWithScale);
    }
    private static void CalibrateSkins(RigInstance rig)
    {
        var low = float.MaxValue;
        var high = float.MinValue;
        foreach (var node in rig.Nodes) { low = Mathf.Min(low, node.position.y); high = Mathf.Max(high, node.position.y); }
        var skeletonHeight = Mathf.Max(high - low, 0.01f);
        var bestError = float.MaxValue;
        var bestBake = false;
        var bestPlacement = 0;
        for (var candidate = 0; candidate < 4; candidate++)
        {
            var error = TryCandidate(rig, candidate >= 2, candidate % 2, skeletonHeight);
            if (error >= bestError) continue;
            bestError = error;
            bestBake = candidate >= 2;
            bestPlacement = candidate % 2;
        }
        TryCandidate(rig, bestBake, bestPlacement, skeletonHeight);
    }
    private static float TryCandidate(RigInstance rig, bool bakeWithScale, int placement, float skeletonHeight)
    {
        rig.BakeWithScale = bakeWithScale;
        BakeSkins(rig);
        var tallest = 0f;
        for (var index = 0; index < rig.Skins.Length; index++)
        {
            var proxy = rig.Skins[index].transform.Find("~BakedSkin");
            var lossy = rig.Skins[index].transform.lossyScale;
            proxy.localScale = placement == 0
                ? Vector3.one
                : new Vector3(1f / lossy.x, 1f / lossy.y, 1f / lossy.z);
            tallest = Mathf.Max(tallest, proxy.GetComponent<MeshRenderer>().bounds.size.y);
        }
        return Mathf.Abs(Mathf.Log10(Mathf.Max(tallest, 1e-6f) / skeletonHeight));
    }

    private static void FrameCamera(Camera camera, Bounds bounds, Vector3 hipsForward)
    {
        var flat = hipsForward;
        flat.y = 0f;
        if (flat.sqrMagnitude < 1e-6f) flat = Vector3.forward;
        flat.Normalize();
        var viewDirection = Vector3.Cross(flat, Vector3.up);
        if (viewDirection.sqrMagnitude < 1e-6f) viewDirection = Vector3.forward;
        viewDirection.Normalize();

        var half = bounds.size * 0.5f;
        var halfWidth = Mathf.Abs(flat.x) * half.x + Mathf.Abs(flat.y) * half.y + Mathf.Abs(flat.z) * half.z;
        var halfHeight = half.y;
        var halfDepth = Mathf.Abs(viewDirection.x) * half.x + Mathf.Abs(viewDirection.y) * half.y +
                        Mathf.Abs(viewDirection.z) * half.z;
        halfWidth *= 1.12f; halfHeight *= 1.12f; halfDepth *= 1.12f;
        camera.orthographic = true;
        camera.orthographicSize = Mathf.Max(0.25f, Mathf.Max(halfHeight, halfWidth / ((float)Width / Height)));
        var distance = halfDepth + 1.5f;
        camera.transform.position = bounds.center - viewDirection * distance;
        camera.transform.rotation = Quaternion.LookRotation(viewDirection, Vector3.up);
        camera.nearClipPlane = 0.05f;
        camera.farClipPlane = distance + halfDepth + 1.5f;
    }

    private static void ConfigureCamera(Camera camera, Scene preview)
    {
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.5f, 0.5f, 0.5f, 1f);
        camera.cullingMask = ~0;
        camera.allowHDR = false; camera.allowMSAA = false;
        camera.depth = -100f; camera.scene = preview;
    }

    private static Light ConfigureLight(GameObject host, float intensity, Color color)
    {
        var light = host.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = intensity;
        light.color = color;
        light.shadows = LightShadows.None;
        return light;
    }

    private static GameObject CreateSceneObject(string name, Scene preview)
    {
        var go = new GameObject(name);
        EditorSceneManager.MoveGameObjectToScene(go, preview);
        return go;
    }

    private static void RenderFrame(Camera camera, RenderTexture target, Texture2D readback, string path)
    {
        camera.targetTexture = target;
        camera.Render();
        var previous = RenderTexture.active;
        RenderTexture.active = target;
        readback.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
        readback.Apply(false);
        RenderTexture.active = previous;
        var png = readback.EncodeToPNG();
        if (png == null || png.Length == 0) throw new InvalidOperationException("PNG encode failed: " + path);
        File.WriteAllBytes(path, png);    }

    private static void Destroy(GameObject go)
    {
        if (go != null) UnityEngine.Object.DestroyImmediate(go);
    }

    private static string ProjectRoot()
    {
        return Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
    }

    private static List<ClipSpec> BuildClipTable()
    {
        const string converted = "Assets/02_Shared/Animations/UAL_Converted/";
        const string extracted = "Assets/02_Shared/Animations/Animation Packs/ExtractedClips/";
        const string zombies = "Assets/02_Shared/Animations/ZombieFemaleAnimations/Art/Animations/";
        return new List<ClipSpec>(MaxClips)
        {
            new ClipSpec { Label = "Sword_Heavy_A", Path = converted + "Sword_Heavy_A.anim" },
            new ClipSpec { Label = "Sword_Heavy_B", Path = converted + "Sword_Heavy_B.anim" },
            new ClipSpec { Label = "Sword_Heavy_C", Path = converted + "Sword_Heavy_C.anim" },
            new ClipSpec { Label = "Sword_Block", Path = converted + "Sword_Block.anim" },
            new ClipSpec { Label = "Takedown_Assassinate_Attacker", Path = extracted + "Combat/Animation_Neck_Slashing_Gesture.anim" },
            new ClipSpec { Label = "Takedown_Knockout_Attacker", Path = extracted + "Actions/Animation_Heavy_Hammer_Swing.anim" },
            new ClipSpec { Label = "Takedown_Choke_Victim", Path = extracted + "Actions/Animation_Strangled_and_Fall_Forward.anim" },
            new ClipSpec { Label = "Takedown_Choke_Attacker", Path = zombies + "ZombieFemale_GrabBiteTakeDownStartAttacker.FBX" },
            new ClipSpec { Label = "Takedown_Paired_Attacker", Path = zombies + "ZombieFemale_GrabBiteTakeDownKillAttacker.FBX" },
            new ClipSpec { Label = "Takedown_Paired_Victim", Path = zombies + "UnityManVictim/UnityMan_ZombieFemale_GrabBiteTakeDownKillVictim.FBX" }
        };
    }

    private static void WriteJson(string path, List<ClipResult> results, int passed, List<string> deletedRoots)
    {
        var json = new StringBuilder();
        json.AppendLine("{");
        json.AppendLine("  \"generatedUtc\": \"" + DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture) + "\",");
        json.AppendLine("  \"unity\": \"" + Application.unityVersion + "\",");
        json.AppendLine("  \"rig\": \"" + RigPath + "\",");
        json.AppendLine("  \"preexistingProbeRootsDeleted\": { \"count\": " + deletedRoots.Count + ", \"names\": [");
        for (var i = 0; i < deletedRoots.Count; i++)
            json.AppendLine("    \"" + Escape(deletedRoots[i]) + "\"" + (i + 1 < deletedRoots.Count ? "," : string.Empty));
        json.AppendLine("  ] },");
        json.AppendLine("  \"passCriteria\": \"genericPathBindings == 0 AND maxBoneTravelMeters > 0.01\",");
        json.AppendLine("  \"clips\": [");
        for (var index = 0; index < results.Count; index++)
        {
            var r = results[index];
            json.AppendLine("    {");
            json.AppendLine("      \"clip\": \"" + r.clip + "\",");
            json.AppendLine("      \"path\": \"" + r.path + "\",");
            json.AppendLine("      \"source\": \"" + r.source + "\",");
            json.AppendLine("      \"lengthSeconds\": " + F(r.lengthSeconds) + ",");
            json.AppendLine("      \"samples\": " + r.samples + ",");
            json.AppendLine("      \"floatCurveBindings\": " + r.floatCurveBindings + ",");
            json.AppendLine("      \"genericPathBindings\": " + r.genericPathBindings + ",");
            json.AppendLine("      \"humanoidMuscleBindings\": " + r.humanoidMuscleBindings + ",");
            json.AppendLine("      \"genericBoneNameHits\": " + r.genericBoneNameHits + ",");
            json.AppendLine("      \"rightHandTravelMeters\": " + F(r.rightHandTravelMeters) + ",");
            json.AppendLine("      \"hipsTravelMeters\": " + F(r.hipsTravelMeters) + ",");
            json.AppendLine("      \"maxBoneTravelMeters\": " + F(r.maxBoneTravelMeters) + ",");
            json.AppendLine("      \"contactFrame\": " + r.contactFrame + ",");
            json.AppendLine("      \"contactTimeSeconds\": " + F(r.contactTimeSeconds) + ",");
            json.AppendLine("      \"png\": \"" + (r.png ?? string.Empty).Replace("\\", "\\\\") + "\",");
            if (!string.IsNullOrEmpty(r.error)) json.AppendLine("      \"error\": \"" + r.error.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\",");
            json.AppendLine("      \"pass\": " + (r.pass ? "true" : "false"));
            json.AppendLine("    }" + (index + 1 < results.Count ? "," : string.Empty));
        }
        json.AppendLine("  ],");
        json.AppendLine("  \"summary\": { \"clips\": " + results.Count + ", \"passed\": " + passed + ", \"failed\": " +
                        (results.Count - passed) + ", \"pass\": " + (passed == results.Count ? "true" : "false") + " }");
        json.AppendLine("}");
        File.WriteAllText(path, json.ToString(), new UTF8Encoding(false));
    }

    private static string F(float value) { return value.ToString("0.######", CultureInfo.InvariantCulture); }
    private static string Escape(string value) { return (value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\""); }
}
