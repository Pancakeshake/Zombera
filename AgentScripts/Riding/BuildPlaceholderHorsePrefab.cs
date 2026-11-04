// run_script entry: builds Assets/01_Game/02_World/Riding/Resources/Riding/Horse_Placeholder.prefab from
// Art/Horse_Placeholder.fbx, wiring tack transforms by node name and gait clips by clip name.
// Idempotent; saves ONLY the prefab it owns with AssetDatabase.SaveAssetIfDirty (never SaveAssets).
//   unity command run_script --file AgentScripts/Riding/BuildPlaceholderHorsePrefab.cs --entry BuildPlaceholderHorsePrefab.DryRun
//   unity command run_script --file AgentScripts/Riding/BuildPlaceholderHorsePrefab.cs --entry BuildPlaceholderHorsePrefab.Run
//   unity command run_script --file AgentScripts/Riding/BuildPlaceholderHorsePrefab.cs --entry BuildPlaceholderHorsePrefab.Verify
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.Riding;

public static class BuildPlaceholderHorsePrefab
{
    public const string Folder = "Assets/01_Game/02_World/Riding/Art";
    public const string FbxPath = Folder + "/Horse_Placeholder.fbx";

    // Under Resources so RidingService can load it when the runtime-added service has no serialized prefab.
    public const string ResourceName = "Riding/Horse_Placeholder";
    public const string ResourcesFolder = "Assets/01_Game/02_World/Riding/Resources/Riding";
    public const string PrefabPath = ResourcesFolder + "/Horse_Placeholder.prefab";

    private const string SaddleNode = "Saddle";
    private const string StirrupLeftNode = "Stirrup_L";
    private const string StirrupRightNode = "Stirrup_R";
    private const string ReinLeftNode = "Rein_L";
    private const string ReinRightNode = "Rein_R";
    private const string HeadNode = "Head";
    private const string HipsNode = "Hips";

    private const string IdleClipName = "Idle";
    private const string WalkClipName = "Walk";
    private const string TrotClipName = "Trot";
    private const string CanterClipName = "Canter";
    private const string GallopClipName = "Gallop";

    private const string SoundFolder = "Assets/03_ThirdParty/Universal Sound FX/ANIMALS/";
    private const string FootfallSoundName = "ANIMAL_Horse_Walk_01_mono.wav";
    private const string NeighSoundName = "ANIMAL_Horse_Neigh_01_Dry_mono.wav";
    private const string SnortSoundName = "ANIMAL_Horse_Snort_01_Dry_mono.wav";

    private const float TackScaleTolerance = 0.01f;
    private const float SaddleForwardToleranceDegrees = 5f;
    private const float ColliderTolerance = 0.001f;

    // Every firearm shot casts against Physics.DefaultRaycastLayers, which includes Default (0).
    private const int ShotLayer = 0;

    public static void DryRun()
    {
        Build(true);
    }

    public static void Run()
    {
        Build(false);
    }

    /// <summary>Read-only verdict: every component exists and every tack transform, gait clip and sound is wired.</summary>
    public static void Verify()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null)
        {
            Debug.LogError("[Riding] VERIFY FAIL: prefab is missing at " + PrefabPath);
            return;
        }

        Report("prefab components, tack transforms and gait clips wired", prefab, true);
    }

    /// <summary>One verdict path for Verify and both build modes; PASS is never printed without the checks.</summary>
    private static void Report(string context, GameObject root, bool checkComponents)
    {
        var failures = new List<string>();
        if (root == null)
        {
            failures.Add("prefab root");
        }
        else
        {
            if (checkComponents) CollectComponentFailures(root, failures);
            CollectBadTack(root.transform, failures);
            if (checkComponents && Resources.Load<GameObject>(ResourceName) == null)
                failures.Add("Resources " + ResourceName);
        }

        if (failures.Count > 0)
        {
            Debug.LogError("[Riding] VERIFY FAIL: " + string.Join(", ", failures));
            return;
        }

        Debug.Log("VERIFY PASS [BuildPlaceholderHorsePrefab] " + context);
    }

    private static void CollectComponentFailures(GameObject prefab, List<string> failures)
    {
        var rideable = prefab.GetComponent<RideableHorse>();
        var gait = prefab.GetComponent<HorseGaitPlayer>();
        var audio = prefab.GetComponent<HorseAudio>();
        if (rideable == null) failures.Add("RideableHorse");
        if (gait == null) failures.Add("HorseGaitPlayer");
        if (audio == null) failures.Add("HorseAudio");
        if (prefab.GetComponent<Animator>() == null) failures.Add("Animator");
        if (rideable != null) CollectMissing(rideable, failures);
        CollectMissingShotCollider(prefab, failures);
        if (gait != null) CollectMissing(gait, failures);
        if (audio != null) CollectMissing(audio, failures);
    }

    private static void Build(bool dryRun)
    {
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
        if (fbx == null)
        {
            Debug.LogError("[Riding] missing model: " + FbxPath + " (nothing written)");
            return;
        }

        if (dryRun)
        {
            var probe = Object.Instantiate(fbx) as GameObject;
            if (probe == null)
            {
                Debug.LogError("[Riding] could not instantiate " + FbxPath + " for the dry run");
                return;
            }

            try
            {
                var report = Describe(probe);
                Debug.Log("[Riding] DRY RUN — writes nothing. " + report);
                Report("dry run: " + report, probe, false);
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }

            return;
        }

        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var root = existing != null ? PrefabUtility.LoadPrefabContents(PrefabPath) : SpawnFromFbx(fbx);
        if (root == null)
        {
            Debug.LogError("[Riding] could not instantiate " + FbxPath);
            return;
        }

        try
        {
            Wire(root);
            EnsureAssetFolder(ResourcesFolder);
            var saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            if (saved != null) AssetDatabase.SaveAssetIfDirty(saved);
            var built = saved != null ? saved : root;
            Report("built " + PrefabPath + " — " + Describe(built), built, true);
        }
        finally
        {
            if (existing != null) PrefabUtility.UnloadPrefabContents(root);
            else Object.DestroyImmediate(root);
        }
    }

    private static void EnsureAssetFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return;

        var parent = System.IO.Path.GetDirectoryName(folder)?.Replace('\\', '/');
        if (string.IsNullOrEmpty(parent)) return;

        EnsureAssetFolder(parent);
        AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(folder));
    }

    private static GameObject SpawnFromFbx(GameObject fbx)
    {
        var instance = PrefabUtility.InstantiatePrefab(fbx) as GameObject;
        if (instance != null) instance.name = "Horse_Placeholder";

        return instance;
    }

    private static void Wire(GameObject root)
    {
        var rideable = root.GetComponent<RideableHorse>();
        if (rideable == null) rideable = root.AddComponent<RideableHorse>();
        var gait = root.GetComponent<HorseGaitPlayer>();
        if (gait == null) gait = root.AddComponent<HorseGaitPlayer>();
        var audio = root.GetComponent<HorseAudio>();
        if (audio == null) audio = root.AddComponent<HorseAudio>();
        var animator = root.GetComponent<Animator>();
        if (animator == null) animator = root.AddComponent<Animator>();
        animator.applyRootMotion = false;

        AddShotCollider(root, rideable);

        var transforms = root.GetComponentsInChildren<Transform>(true);
        var rideableSo = new SerializedObject(rideable);
        SetTransform(rideableSo, "_saddle", FindTransform(transforms, SaddleNode));
        SetTransform(rideableSo, "_stirrupLeft", FindTransform(transforms, StirrupLeftNode));
        SetTransform(rideableSo, "_stirrupRight", FindTransform(transforms, StirrupRightNode));
        SetTransform(rideableSo, "_reinLeft", FindTransform(transforms, ReinLeftNode));
        SetTransform(rideableSo, "_reinRight", FindTransform(transforms, ReinRightNode));
        rideableSo.ApplyModifiedPropertiesWithoutUndo();

        var clips = LoadClips();
        var gaitSo = new SerializedObject(gait);
        SetClip(gaitSo, "_idleClip", FindClip(clips, IdleClipName));
        SetClip(gaitSo, "_walkClip", FindClip(clips, WalkClipName));
        SetClip(gaitSo, "_trotClip", FindClip(clips, TrotClipName));
        SetClip(gaitSo, "_canterClip", FindClip(clips, CanterClipName));
        SetClip(gaitSo, "_gallopClip", FindClip(clips, GallopClipName));
        SetClip(gaitSo, "_animator", animator);
        gaitSo.ApplyModifiedPropertiesWithoutUndo();

        var audioSo = new SerializedObject(audio);
        SetClip(audioSo, "_footfallClip", LoadSoundClip(FootfallSoundName));
        SetClip(audioSo, "_neighClip", LoadSoundClip(NeighSoundName));
        SetClip(audioSo, "_snortClip", LoadSoundClip(SnortSoundName));
        audioSo.ApplyModifiedPropertiesWithoutUndo();

        if (rideableSo.FindProperty("_saddle").objectReferenceValue == null)
            Debug.LogWarning("[Riding] node '" + SaddleNode + "' was not found under the model; wire it in the prefab.");
    }

    private static void CollectMissing(RideableHorse rideable, List<string> missing)
    {
        var so = new SerializedObject(rideable);
        CollectMissing(so, "_saddle", missing);
        CollectMissing(so, "_stirrupLeft", missing);
        CollectMissing(so, "_stirrupRight", missing);
        CollectMissing(so, "_reinLeft", missing);
        CollectMissing(so, "_reinRight", missing);
    }

    private static void CollectMissing(HorseGaitPlayer gait, List<string> missing)
    {
        var so = new SerializedObject(gait);
        CollectMissing(so, "_idleClip", missing);
        CollectMissing(so, "_walkClip", missing);
        CollectMissing(so, "_trotClip", missing);
        CollectMissing(so, "_canterClip", missing);
        CollectMissing(so, "_gallopClip", missing);
        CollectMissing(so, "_animator", missing);
    }

    private static void CollectMissing(HorseAudio audio, List<string> missing)
    {
        var so = new SerializedObject(audio);
        CollectMissing(so, "_footfallClip", missing);
        CollectMissing(so, "_neighClip", missing);
        CollectMissing(so, "_snortClip", missing);
    }

    /// <summary>
    ///     One non-trigger BoxCollider on the root, on the layer shots use, sized by the footprint and body
    ///     height. Navigation only bakes NavMeshBlocker (7), so this collider never carves the NavMesh and no
    ///     NavMeshObstacle is allowed on the horse.
    /// </summary>
    private static void AddShotCollider(GameObject root, RideableHorse rideable)
    {
        root.layer = ShotLayer;

        var existing = root.GetComponents<BoxCollider>();
        var collider = existing.Length > 0 ? existing[0] : root.AddComponent<BoxCollider>();
        for (var i = 1; i < existing.Length; i++) Object.DestroyImmediate(existing[i]);

        var box = rideable.BodyBox;
        collider.center = new Vector3(0f, box.CenterY, 0f);
        collider.size = new Vector3(box.Width, box.Height, box.Length);
        collider.isTrigger = false;

        var obstacle = root.GetComponent<NavMeshObstacle>();
        if (obstacle != null) Object.DestroyImmediate(obstacle);
    }

    private static void CollectMissingShotCollider(GameObject prefab, List<string> missing)
    {
        var collider = prefab.GetComponent<BoxCollider>();
        if (collider == null)
        {
            missing.Add("BoxCollider");
            return;
        }

        var rideable = prefab.GetComponent<RideableHorse>();
        if (rideable == null) return;

        var box = rideable.BodyBox;
        if (!Approximately(collider.center, new Vector3(0f, box.CenterY, 0f)))
            missing.Add("BoxCollider center");
        if (!Approximately(collider.size, new Vector3(box.Width, box.Height, box.Length)))
            missing.Add("BoxCollider size");
        if (prefab.layer != ShotLayer) missing.Add("shot layer");
        if (prefab.GetComponent<NavMeshObstacle>() != null) missing.Add("NavMeshObstacle");
    }

    private static bool Approximately(Vector3 a, Vector3 b)
    {
        return (a - b).sqrMagnitude <= ColliderTolerance * ColliderTolerance;
    }

    private static void CollectMissing(SerializedObject so, string property, List<string> missing)
    {
        var found = so.FindProperty(property);
        if (found == null || found.objectReferenceValue == null) missing.Add(property);
    }

    /// <summary>
    ///     The rider is parented to Saddle with identity rotation, so a scaled or rotated tack node, a
    ///     tail-first model or a swapped stirrup puts the rider in the wrong place even when every
    ///     reference is wired. Nodes are looked up by name so the raw-FBX dry run gets the same checks.
    /// </summary>
    private static void CollectBadTack(Transform root, List<string> failures)
    {
        if (root == null) return;

        var transforms = root.GetComponentsInChildren<Transform>(true);
        var saddle = FindTransform(transforms, SaddleNode);
        var stirrupLeft = FindTransform(transforms, StirrupLeftNode);
        var stirrupRight = FindTransform(transforms, StirrupRightNode);
        var reinLeft = FindTransform(transforms, ReinLeftNode);
        var reinRight = FindTransform(transforms, ReinRightNode);
        CheckTackNode(saddle, SaddleNode, failures);
        CheckTackNode(stirrupLeft, StirrupLeftNode, failures);
        CheckTackNode(stirrupRight, StirrupRightNode, failures);
        CheckTackNode(reinLeft, ReinLeftNode, failures);
        CheckTackNode(reinRight, ReinRightNode, failures);
        CheckTackScale(saddle, SaddleNode, failures);
        CheckTackScale(stirrupLeft, StirrupLeftNode, failures);
        CheckTackScale(stirrupRight, StirrupRightNode, failures);
        CheckTackScale(reinLeft, ReinLeftNode, failures);
        CheckTackScale(reinRight, ReinRightNode, failures);

        if (saddle != null) CheckSaddleAxes(saddle, root, failures);
        CheckHeadAheadOfHips(transforms, root, failures);
        CheckStirrupSides(stirrupLeft, stirrupRight, root, failures);
    }

    private static void CheckTackNode(Transform tack, string label, List<string> failures)
    {
        if (tack == null) failures.Add(label + " node");
    }

    private static void CheckSaddleAxes(Transform saddle, Transform root, List<string> failures)
    {
        CheckSaddleAngle(saddle.forward, root.forward, "forward", failures);
        CheckSaddleAngle(saddle.up, root.up, "up", failures);
    }

    private static void CheckSaddleAngle(Vector3 actual, Vector3 expected, string axis,
                                         List<string> failures)
    {
        var degrees = Vector3.Angle(actual, expected);
        if (degrees <= SaddleForwardToleranceDegrees) return;

        failures.Add("Saddle." + axis + " is " + degrees.ToString("F1") + " degrees from the root " +
                     axis + " (max " + SaddleForwardToleranceDegrees.ToString("F0") + ")");
    }

    private static void CheckHeadAheadOfHips(Transform[] transforms, Transform root, List<string> failures)
    {
        var head = FindTransform(transforms, HeadNode);
        var hips = FindTransform(transforms, HipsNode);
        if (head == null || hips == null)
        {
            failures.Add("Head/Hips nodes");
            return;
        }

        var ahead = Vector3.Dot(head.position - hips.position, root.forward);
        if (ahead > 0f) return;

        failures.Add("Head is " + ahead.ToString("F3") +
                     " m along the root forward from Hips (it must be ahead)");
    }

    private static void CheckStirrupSides(Transform stirrupLeft, Transform stirrupRight, Transform root,
                                          List<string> failures)
    {
        CheckStirrupSide(stirrupLeft, StirrupLeftNode, true, root, failures);
        CheckStirrupSide(stirrupRight, StirrupRightNode, false, root, failures);
    }

    private static void CheckStirrupSide(Transform stirrup, string label, bool expectLeft, Transform root,
                                         List<string> failures)
    {
        if (stirrup == null) return;

        var x = root.InverseTransformPoint(stirrup.position).x;
        if (expectLeft ? x < 0f : x > 0f) return;

        failures.Add(label + " root-local x " + x.ToString("F3") + " is not on the " +
                     (expectLeft ? "left" : "right"));
    }

    private static void CheckTackScale(Transform tack, string label, List<string> failures)
    {
        if (tack == null) return;

        var scale = tack.lossyScale;
        if (Mathf.Abs(scale.x - 1f) <= TackScaleTolerance &&
            Mathf.Abs(scale.y - 1f) <= TackScaleTolerance &&
            Mathf.Abs(scale.z - 1f) <= TackScaleTolerance)
        {
            return;
        }

        failures.Add(label + " lossyScale " + scale.ToString("F3") + " is not within 1% of 1");
    }

    private static string Describe(GameObject root)
    {
        var transforms = root.GetComponentsInChildren<Transform>(true);
        var clips = LoadClips();
        return "root='" + root.name + "' saddle=" + (FindTransform(transforms, SaddleNode) != null) +
               " stirrups=" + (FindTransform(transforms, StirrupLeftNode) != null && FindTransform(transforms, StirrupRightNode) != null) +
               " reins=" + (FindTransform(transforms, ReinLeftNode) != null && FindTransform(transforms, ReinRightNode) != null) +
               " collider=" + (root.GetComponent<BoxCollider>() != null) +
               " clips=" + CountFoundClips(clips) + "/5";
    }

    private static int CountFoundClips(List<AnimationClip> clips)
    {
        var count = 0;
        if (FindClip(clips, IdleClipName) != null) count++;
        if (FindClip(clips, WalkClipName) != null) count++;
        if (FindClip(clips, TrotClipName) != null) count++;
        if (FindClip(clips, CanterClipName) != null) count++;
        if (FindClip(clips, GallopClipName) != null) count++;

        return count;
    }

    private static Transform FindTransform(Transform[] transforms, string wanted)
    {
        for (var i = 0; i < transforms.Length; i++)
        {
            var candidate = transforms[i];
            if (candidate != null && Matches(candidate.name, wanted)) return candidate;
        }

        return null;
    }

    private static bool Matches(string name, string wanted)
    {
        return name == wanted
               || name.EndsWith("|" + wanted, System.StringComparison.Ordinal)
               || name.EndsWith(":" + wanted, System.StringComparison.Ordinal);
    }

    private static List<AnimationClip> LoadClips()
    {
        var clips = new List<AnimationClip>();
        var assets = AssetDatabase.LoadAllAssetsAtPath(FbxPath);
        for (var i = 0; i < assets.Length; i++)
        {
            if (assets[i] is AnimationClip clip && !clip.name.StartsWith("__preview__")) clips.Add(clip);
        }

        return clips;
    }

    private static AnimationClip FindClip(List<AnimationClip> clips, string wanted)
    {
        for (var i = 0; i < clips.Count; i++)
        {
            if (Matches(clips[i].name, wanted)) return clips[i];
        }

        return null;
    }

    private static AudioClip LoadSoundClip(string fileName)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(SoundFolder + fileName);
        if (clip == null) Debug.LogWarning("[Riding] sound clip not found: " + SoundFolder + fileName);

        return clip;
    }

    private static void SetTransform(SerializedObject so, string property, Transform value)
    {
        var found = so.FindProperty(property);
        if (found != null) found.objectReferenceValue = value;
    }

    private static void SetClip(SerializedObject so, string property, UnityEngine.Object value)
    {
        var found = so.FindProperty(property);
        if (found != null) found.objectReferenceValue = value;
    }
}
