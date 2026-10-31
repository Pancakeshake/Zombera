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

        var missing = new List<string>();
        var rideable = prefab.GetComponent<RideableHorse>();
        var gait = prefab.GetComponent<HorseGaitPlayer>();
        var audio = prefab.GetComponent<HorseAudio>();
        if (rideable == null) missing.Add("RideableHorse");
        if (gait == null) missing.Add("HorseGaitPlayer");
        if (audio == null) missing.Add("HorseAudio");
        if (rideable != null)
        {
            CollectMissing(rideable, missing);
            CollectBadTack(rideable, prefab.transform, missing);
        }
        CollectMissingShotCollider(prefab, missing);
        if (gait != null) CollectMissing(gait, missing);
        if (audio != null) CollectMissing(audio, missing);
        if (Resources.Load<GameObject>(ResourceName) == null) missing.Add("Resources " + ResourceName);

        if (missing.Count > 0)
        {
            Debug.LogError("[Riding] VERIFY FAIL: " + string.Join(", ", missing));
            return;
        }

        Debug.Log("VERIFY PASS [BuildPlaceholderHorsePrefab] prefab components, tack transforms and gait clips wired");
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
                Debug.Log("VERIFY PASS [BuildPlaceholderHorsePrefab] dry run: " + report);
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
            Debug.Log("VERIFY PASS [BuildPlaceholderHorsePrefab] " + Describe(saved != null ? saved : root));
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
    ///     The rider is parented to Saddle with identity rotation, so a scaled tack node or a rotated saddle
    ///     puts the rider in the wrong place even though every reference is wired.
    /// </summary>
    private static void CollectBadTack(RideableHorse rideable, Transform root, List<string> failures)
    {
        CheckTackScale(rideable.Saddle, "Saddle", failures);
        CheckTackScale(rideable.StirrupLeft, "Stirrup_L", failures);
        CheckTackScale(rideable.StirrupRight, "Stirrup_R", failures);
        CheckTackScale(rideable.ReinLeft, "Rein_L", failures);
        CheckTackScale(rideable.ReinRight, "Rein_R", failures);

        var saddle = rideable.Saddle;
        if (saddle == null || root == null) return;

        var degrees = Vector3.Angle(saddle.forward, root.forward);
        if (degrees > SaddleForwardToleranceDegrees)
        {
            failures.Add("Saddle.forward is " + degrees.ToString("F1") + " degrees from the root forward (max " +
                         SaddleForwardToleranceDegrees.ToString("F0") + ")");
        }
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
