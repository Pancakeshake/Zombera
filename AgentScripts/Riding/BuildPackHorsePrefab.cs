// run_script entry: builds Assets/01_Game/02_World/Riding/Resources/Riding/Horse_LP.prefab from the
// LPHorse_Version_2_9 pack the user imported: model, saddle follow, tack empties, URP materials, gait clips.
// Idempotent; saves ONLY the prefab and materials it owns with AssetDatabase.SaveAssetIfDirty (never SaveAssets).
//   unity command run_script --file AgentScripts/Riding/BuildPackHorsePrefab.cs --entry BuildPackHorsePrefab.DryRun
//   unity command run_script --file AgentScripts/Riding/BuildPackHorsePrefab.cs --entry BuildPackHorsePrefab.Run
//   unity command run_script --file AgentScripts/Riding/BuildPackHorsePrefab.cs --entry BuildPackHorsePrefab.Verify
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Zombera.World.Riding;
public static class BuildPackHorsePrefab {
    private const string PackRoot = "Assets/LPHorse_Version_2_9"; // the user's own full import of the pack
    private const string ModelFbx = PackRoot + "/Version_2_9/Mesh/LP_Horse_Mesh_2_9.fbx";
    private const string SaddleFbx = PackRoot + "/Version_2_9/Saddle/Mesh/Saddle_English.fbx";
    private const string ClipFolder = PackRoot + "/Version_2_9/Animations/Primary_Cycles";
    private const string TextureFolder = PackRoot;
    private const string MaterialFolder = "Assets/01_Game/02_World/Riding/Art/LPHorse";
    private const string ResourcesFolder = "Assets/01_Game/02_World/Riding/Resources/Riding";
    private const string PrefabPath = ResourcesFolder + "/Horse_LP.prefab";
    private const string ResourceName = "Riding/Horse_LP";
    private const string SaddleFollowScript = "Assets/01_Game/02_World/Riding/HorseSaddleFollow.cs";
    private const string SoundFolder = "Assets/03_ThirdParty/Universal Sound FX/ANIMALS/";
    private const string ModelNode = "Model", SaddleNode = "Saddle", SeatNode = "Seat";
    // Saddle_Dark.prefab's CharacterBindPoint in the saddle frame (pack units), and the stirrups hung from the seat.
    private static readonly Vector3 CharacterBindPoint = new Vector3(0f, 0.217f, 1.062f);
    private const float StirrupSide = 0.33f, StirrupDrop = 0.55f;
    private const string AnchorBone = "Chest_Pull", AimBone = "Saddle_MCH_Back_end";
    private const float ModelScale = 0.6778f, WalkClipSpeed = 0.6291f, TrotClipSpeed = 0.9907f;
    private const float CanterClipSpeed = 3.4457f, GallopClipSpeed = 8.2262f;
    // Ground speeds slowed to the pack clips: leg rate walk 1.35x, trot 2.02x (user: trot just above zombies),
    // canter 1.31x, gallop 1.09-1.39x across the Riding skill's 10.5-13.5 m/s range scaled by 0.85.
    // The lance's full-damage speed drops to 11.5 m/s, this horse's top gallop.
    private static readonly string[] RideSpeedProps =
        { "_walkSpeed", "_trotSpeed", "_canterSpeed", "_gallopSpeedScale", "_lanceReferenceSpeed" };
    private static readonly float[] RideSpeeds = { 0.85f, 2.0f, 4.5f, 0.85f, 11.5f };
    private const float ScaleTolerance = 0.0005f, SpeedTolerance = 0.0001f;
    private const int ShotLayer = 0;
    private static readonly string[] ClipNames = {
        "Rig_Idle_Center", "Rig_Collected_Walk_RM", "Rig_Collected_Trot_RM",
        "Rig_Left_Lead_Canter_RootMotion", "Rig_Gallop_Steady_RootMotion"
    };
    private static readonly string[] GaitProps =
        { "_animator", "_idleClip", "_walkClip", "_trotClip", "_canterClip", "_gallopClip" };
    private static readonly string[] SpeedProps =
        { "_walkClipSpeed", "_trotClipSpeed", "_canterClipSpeed", "_gallopClipSpeed" };
    private static readonly float[] GaitSpeeds = { WalkClipSpeed, TrotClipSpeed, CanterClipSpeed, GallopClipSpeed };
    private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    private static readonly int MetallicId = Shader.PropertyToID("_Metallic");
    private sealed class MaterialSet {
        public Material Body, Eye, Mouth, Saddle, SaddlePad;
    }
    public static void DryRun() => Build(true);
    public static void Run() => Build(false);
    /// <summary>Read-only verdict over the saved prefab: components, avatar, clips, tack, follow and shaders.</summary>
    public static void Verify() {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        if (prefab == null) {
            Debug.LogError("[Riding] VERIFY FAIL: prefab is missing at " + PrefabPath);
            return;
        }
        Debug.Log("[Riding] avatar=" + AvatarLabel(prefab.GetComponentInChildren<Animator>(true)));
        Report("prefab components, avatar, clips, tack, follow and URP shaders", prefab, true);
    }
    private static void Build(bool dryRun) {
        var modelFbx = AssetDatabase.LoadAssetAtPath<GameObject>(ModelFbx);
        var saddleFbx = AssetDatabase.LoadAssetAtPath<GameObject>(SaddleFbx);
        if (modelFbx == null || saddleFbx == null) {
            Debug.LogError("[Riding] missing pack asset: " + (modelFbx == null ? ModelFbx : SaddleFbx) + " (nothing written)");
            return;
        }
        if (dryRun) {
            DryRunReport(modelFbx, saddleFbx);
            return;
        }
        var shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) {
            Debug.LogError("[Riding] URP Lit shader not found; import the URP package first (nothing written)");
            return;
        }
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var root = existing != null ? PrefabUtility.LoadPrefabContents(PrefabPath) : new GameObject("Horse_LP");
        if (root == null) {
            Debug.LogError("[Riding] could not load or create " + PrefabPath);
            return;
        }
        try {
            ClearChildren(root.transform);
            var rideable = Ensure<RideableHorse>(root);
            var gait = Ensure<HorseGaitPlayer>(root);
            var audio = Ensure<HorseAudio>(root);
            var model = InstantiateModel(root);
            var saddle = BuildSaddle(root, model);
            AddShotCollider(root, model, rideable);
            WireRideable(rideable, saddle);
            WireGait(gait, model.GetComponentInChildren<Animator>(true));
            WireAudio(audio);
            AssignMaterials(model, saddle, LoadOrCreateMaterials(shader));
            EnsureAssetFolder(ResourcesFolder);
            var saved = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            if (saved != null) AssetDatabase.SaveAssetIfDirty(saved);
            var built = saved != null ? saved : root;
            Debug.Log("[Riding] avatar=" + AvatarLabel(built.GetComponentInChildren<Animator>(true)));
            Report("built " + PrefabPath + " clips=" + CountFoundClips() + "/5", built, true);
        }
        finally {
            if (existing != null) PrefabUtility.UnloadPrefabContents(root);
            else Object.DestroyImmediate(root);
        }
    }
    /// <summary>Instantiates the pack model and saddle and reports the measured avatar, bones, clips and bounds. Writes nothing.</summary>
    private static void DryRunReport(GameObject modelFbx, GameObject saddleFbx) {
        var model = Object.Instantiate(modelFbx) as GameObject;
        var saddle = Object.Instantiate(saddleFbx) as GameObject;
        try {
            var animator = model != null ? model.GetComponentInChildren<Animator>(true) : null;
            var bounds = model != null ? ComputeLocalBounds(model, model.transform).size.ToString("F2") : "n/a";
            var description = "model=" + (model != null) + " saddle=" + (saddle != null) +
                              " animator=" + (animator != null) + " avatar=" + AvatarLabel(animator) +
                              " anchor=" + (model != null && FindTransform(model.transform, AnchorBone) != null) +
                              " aim=" + (model != null && FindTransform(model.transform, AimBone) != null) +
                              " head=" + (model != null && FindTransform(model.transform, "Head") != null) +
                              " clips=" + CountFoundClips() + "/5 bounds=" + bounds;
            Debug.Log("[Riding] DRY RUN — writes nothing. " + description);
            Report("dry run: " + description, null, false);
        }
        finally {
            if (saddle != null) Object.DestroyImmediate(saddle);
            if (model != null) Object.DestroyImmediate(model);
        }
    }
    /// <summary>Instantiates the model as child Model: identity rotation (the pack faces +Z) and uniform 0.6778 scale.</summary>
    private static GameObject InstantiateModel(GameObject root) {
        var instance = PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(ModelFbx)) as GameObject;
        instance.name = ModelNode;
        instance.transform.SetParent(root.transform, false);
        instance.transform.localPosition = Vector3.zero;
        instance.transform.localRotation = Quaternion.identity;
        instance.transform.localScale = Vector3.one * ModelScale;
        var animator = instance.GetComponentInChildren<Animator>(true);
        if (animator == null) animator = instance.AddComponent<Animator>();
        animator.runtimeAnimatorController = null;
        animator.applyRootMotion = false;
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        return instance;
    }
    /// <summary>Child Saddle follows Chest_Pull and aims at Saddle_MCH_Back_end; its Saddle_English child uses the pack offset.</summary>
    private static GameObject BuildSaddle(GameObject root, GameObject model) {
        var saddle = new GameObject(SaddleNode);
        saddle.transform.SetParent(root.transform, false);
        var chest = FindTransform(model.transform, AnchorBone);
        var aim = FindTransform(model.transform, AimBone);
        if (chest != null && aim != null) {
            saddle.transform.position = chest.position;
            var forward = aim.position - chest.position;
            if (forward.sqrMagnitude > 1e-8f) saddle.transform.rotation = Quaternion.LookRotation(forward, root.transform.up);
        }
        var instance = PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(SaddleFbx)) as GameObject;
        instance.name = "Saddle_English";
        instance.transform.SetParent(saddle.transform, false);
        instance.transform.localPosition = new Vector3(0f, -1.76f, 0.27f) * ModelScale;
        // Saddle_Dark.prefab's Saddle_English local rotation, kept so the mesh faces as the pack authored it.
        instance.transform.localRotation = new Quaternion(-0.00036414198f, 0.97581387f, 0.21860285f, 0.000031623986f);
        instance.transform.localScale = Vector3.one * ModelScale;
        var follow = AddSaddleFollow(saddle.transform);
        WireFollow(follow, chest, aim);
        var bounds = ComputeLocalBounds(instance, root.transform);
        var seat = root.transform.InverseTransformPoint(saddle.transform.TransformPoint(CharacterBindPoint * ModelScale));
        Debug.Log("[Riding] seat=" + seat.ToString("F3") + " saddleMeshTop=" + bounds.max.y.ToString("F3") +
                  " chest=" + root.transform.InverseTransformPoint(saddle.transform.position).ToString("F3"));
        var head = FindTransform(model.transform, "Head");
        var headPoint = head != null
            ? root.transform.InverseTransformPoint(head.position)
            : new Vector3(0f, 1.7374f, 1.0272f);
        var rein = new Vector3(0f, headPoint.y, headPoint.z - 0.15f);
        AddTack(saddle.transform, root.transform, "Seat", seat).rotation = root.transform.rotation;
        AddTack(saddle.transform, root.transform, "Stirrup_L", seat + new Vector3(-StirrupSide, -StirrupDrop, 0f));
        AddTack(saddle.transform, root.transform, "Stirrup_R", seat + new Vector3(StirrupSide, -StirrupDrop, 0f));
        AddTack(saddle.transform, root.transform, "Rein_L", rein + new Vector3(-0.12f, 0f, 0f));
        AddTack(saddle.transform, root.transform, "Rein_R", rein + new Vector3(0.12f, 0f, 0f));
        return saddle;
    }
    private static Transform AddTack(Transform saddle, Transform root, string name, Vector3 rootPoint) {
        var tack = new GameObject(name);
        tack.transform.SetParent(saddle, false);
        tack.transform.position = root.TransformPoint(rootPoint);
        tack.transform.localRotation = Quaternion.identity;
        tack.transform.localScale = Vector3.one;
        return tack.transform;
    }
    private static Component AddSaddleFollow(Transform saddle) {
        var script = AssetDatabase.LoadAssetAtPath<MonoScript>(SaddleFollowScript);
        var type = script != null ? script.GetClass() : null;
        if (type == null) {
            Debug.LogError("[Riding] cannot resolve " + SaddleFollowScript + "; is HorseSaddleFollow compiled?");
            return null;
        }
        return saddle.GetComponent(type) ?? saddle.gameObject.AddComponent(type);
    }
    private static void WireFollow(Component follow, Transform anchor, Transform aim) {
        if (follow == null) return;
        var so = new SerializedObject(follow);
        SetObject(so, "_anchor", anchor);
        SetObject(so, "_aimAt", aim);
        so.ApplyModifiedPropertiesWithoutUndo();
    }
    /// <summary>One non-trigger BoxCollider on the root, on the shot layer, sized from the scaled model's renderer bounds.</summary>
    private static void AddShotCollider(GameObject root, GameObject model, RideableHorse rideable) {
        root.layer = ShotLayer;
        var bounds = ComputeLocalBounds(model, root.transform);
        var box = rideable.BodyBox;
        var hasBounds = bounds.size.sqrMagnitude > 0f;
        var existing = root.GetComponents<BoxCollider>();
        var collider = existing.Length > 0 ? existing[0] : root.AddComponent<BoxCollider>();
        for (var i = 1; i < existing.Length; i++) Object.DestroyImmediate(existing[i]);
        collider.center = hasBounds ? bounds.center : new Vector3(0f, box.CenterY, 0f);
        collider.size = hasBounds ? bounds.size : new Vector3(box.Width, box.Height, box.Length);
        collider.isTrigger = false;
        var obstacle = root.GetComponent<NavMeshObstacle>();
        if (obstacle != null) Object.DestroyImmediate(obstacle);
    }
    private static void WireRideable(RideableHorse rideable, GameObject saddle) {
        var so = new SerializedObject(rideable);
        SetObject(so, "_saddle", FindTransform(saddle.transform, SeatNode));
        SetObject(so, "_stirrupLeft", FindTransform(saddle.transform, "Stirrup_L"));
        SetObject(so, "_stirrupRight", FindTransform(saddle.transform, "Stirrup_R"));
        SetObject(so, "_reinLeft", FindTransform(saddle.transform, "Rein_L"));
        SetObject(so, "_reinRight", FindTransform(saddle.transform, "Rein_R"));
        for (var i = 0; i < RideSpeeds.Length; i++) SetFloat(so, RideSpeedProps[i], RideSpeeds[i]);
        so.ApplyModifiedPropertiesWithoutUndo();
    }
    private static void WireGait(HorseGaitPlayer gait, Animator animator) {
        var so = new SerializedObject(gait);
        SetObject(so, "_animator", animator);
        var clipProps = new[] { "_idleClip", "_walkClip", "_trotClip", "_canterClip", "_gallopClip" };
        for (var i = 0; i < clipProps.Length; i++)
            SetObject(so, clipProps[i], Load<AnimationClip>(ClipFolder + "/" + ClipNames[i] + ".anim"));
        for (var i = 0; i < GaitSpeeds.Length; i++) SetFloat(so, SpeedProps[i], GaitSpeeds[i]);
        so.ApplyModifiedPropertiesWithoutUndo();
    }
    private static void WireAudio(HorseAudio audio) {
        var so = new SerializedObject(audio);
        SetObject(so, "_footfallClip", Load<AudioClip>(SoundFolder + "ANIMAL_Horse_Walk_01_mono.wav"));
        SetObject(so, "_neighClip", Load<AudioClip>(SoundFolder + "ANIMAL_Horse_Neigh_01_Dry_mono.wav"));
        SetObject(so, "_snortClip", Load<AudioClip>(SoundFolder + "ANIMAL_Horse_Snort_01_Dry_mono.wav"));
        so.ApplyModifiedPropertiesWithoutUndo();
    }
    private static MaterialSet LoadOrCreateMaterials(Shader shader) {
        EnsureAssetFolder(MaterialFolder);
        return new MaterialSet {
            Body = LoadOrCreateMaterial("LPHorse_Body", shader, LoadTexture("Version_2_31/Horse3D/Textures/Horse_Body_BayWhite.png")),
            Eye = LoadOrCreateMaterial("LPHorse_Eye", shader, LoadTexture("Version_2_9/Textures/Eye/Eye_Blue_01.png")),
            Mouth = LoadOrCreateMaterial("LPHorse_Mouth", shader, LoadTexture("Version_2_9/Textures/Mouth/Horse_Mouth_01.png")),
            Saddle = LoadOrCreateMaterial("LPHorse_Saddle", shader, LoadTexture("Version_2_31/Saddle/Textures/Saddle_Pads_Red.png")),
            SaddlePad = LoadOrCreateMaterial("LPHorse_SaddlePad", shader, LoadTexture("Version_2_31/Saddle/Textures/Saddle_Pads_Red.png"))
        };
    }
    private static Material LoadOrCreateMaterial(string name, Shader shader, Texture2D baseMap) {
        var path = MaterialFolder + "/" + name + ".mat";
        var material = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (material == null) {
            material = new Material(shader) { name = name };
            AssetDatabase.CreateAsset(material, path);
        }
        material.shader = shader;
        material.SetTexture(BaseMapId, baseMap);
        material.SetFloat(SmoothnessId, 0.1f);
        material.SetFloat(MetallicId, 0f);
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssetIfDirty(material);
        return material;
    }
    private static void AssignMaterials(GameObject model, GameObject saddle, MaterialSet materials) {
        AssignRendererSlots(model, materials, false);
        AssignRendererSlots(saddle, materials, true);
    }
    /// <summary>Each slot is matched by the pack material the import remapped it to (Body_BayWhite,
    /// Horse_Eye_Blue_01, Horse_Mouth; Saddle_Main_Dark, Saddle_Pad_Red), so renderer and slot order do not matter.</summary>
    private static void AssignRendererSlots(GameObject target, MaterialSet materials, bool saddle) {
        foreach (var renderer in target.GetComponentsInChildren<Renderer>(true)) {
            var current = renderer.sharedMaterials;
            var assigned = new Material[current.Length];
            for (var i = 0; i < current.Length; i++)
                assigned[i] = PickMaterial(current[i] != null ? current[i].name : renderer.name, materials, saddle);
            renderer.sharedMaterials = assigned;
        }
    }
    private static Material PickMaterial(string slot, MaterialSet materials, bool saddle) {
        if (saddle) return Contains(slot, "Pad") ? materials.SaddlePad : materials.Saddle;
        if (Contains(slot, "Eye")) return materials.Eye;
        return Contains(slot, "Mouth") ? materials.Mouth : materials.Body;
    }
    private static Transform FindTransform(Transform root, string wanted) {
        foreach (var candidate in root.GetComponentsInChildren<Transform>(true))
            if (candidate.name == wanted) return candidate;
        return null;
    }
    private static Bounds ComputeLocalBounds(GameObject target, Transform root) {
        var bounds = new Bounds();
        var has = false;
        Renderer[] renderers = target.GetComponentsInChildren<SkinnedMeshRenderer>(true);
        if (renderers.Length == 0) renderers = target.GetComponentsInChildren<Renderer>(true);
        foreach (var renderer in renderers) {
            var min = renderer.bounds.min;
            var max = renderer.bounds.max;
            for (var corner = 0; corner < 8; corner++) {
                var local = root.InverseTransformPoint(Corner(min, max, corner));
                if (!has) bounds = new Bounds(local, Vector3.zero);
                else bounds.Encapsulate(local);
                has = true;
            }
        }
        return bounds;
    }
    private static Vector3 Corner(Vector3 min, Vector3 max, int corner) {
        return new Vector3((corner & 1) == 0 ? min.x : max.x, (corner & 2) == 0 ? min.y : max.y,
            (corner & 4) == 0 ? min.z : max.z);
    }
    private static void Report(string context, GameObject root, bool checkComponents) {
        var failures = new List<string>();
        if (root == null) {
            if (checkComponents) failures.Add("prefab root");
        }
        else if (checkComponents) {
            CollectPrefabFailures(root, failures);
            if (Resources.Load<GameObject>(ResourceName) == null) failures.Add("Resources " + ResourceName);
        }
        if (failures.Count > 0) {
            Debug.LogError("[Riding] VERIFY FAIL: " + string.Join(", ", failures));
            return;
        }
        Debug.Log("VERIFY PASS [BuildPackHorsePrefab] " + context);
    }
    private static void CollectPrefabFailures(GameObject prefab, List<string> failures) {
        var rideable = prefab.GetComponent<RideableHorse>();
        var gait = prefab.GetComponent<HorseGaitPlayer>();
        if (rideable == null) failures.Add("RideableHorse");
        if (gait == null) failures.Add("HorseGaitPlayer");
        if (prefab.GetComponent<HorseAudio>() == null) failures.Add("HorseAudio");
        var model = FindTransform(prefab.transform, ModelNode);
        var animator = prefab.GetComponentInChildren<Animator>(true);
        CollectAnimatorFailures(model, animator, failures);
        if (gait != null) CollectGaitFailures(gait, animator, failures);
        CollectTackFailures(prefab, rideable, failures);
        CollectColliderFailures(prefab, model, failures);
        CollectMaterialFailures(prefab, failures);
    }
    private static void CollectAnimatorFailures(Transform model, Animator animator, List<string> failures) {
        if (model == null) failures.Add("Model node");
        else if (Mathf.Abs(model.localScale.x - ModelScale) > ScaleTolerance ||
                 Mathf.Abs(model.localScale.y - ModelScale) > ScaleTolerance ||
                 Mathf.Abs(model.localScale.z - ModelScale) > ScaleTolerance)
            failures.Add("model scale " + model.localScale.ToString("F4"));
        if (animator == null) {
            failures.Add("Animator");
            return;
        }
        if (animator.runtimeAnimatorController != null) failures.Add("Animator controller");
        if (animator.applyRootMotion) failures.Add("applyRootMotion");
        if (animator.cullingMode != AnimatorCullingMode.AlwaysAnimate) failures.Add("cullingMode");
        if (animator.avatar == null) failures.Add("Animator avatar");
    }
    private static void CollectGaitFailures(HorseGaitPlayer gait, Animator animator, List<string> failures) {
        var so = new SerializedObject(gait);
        foreach (var property in GaitProps) CheckLinked(so, property, failures);
        for (var i = 0; i < GaitSpeeds.Length; i++) Check(so, SpeedProps[i], GaitSpeeds[i], failures);
        var animatorProperty = so.FindProperty("_animator");
        if (animatorProperty == null || animatorProperty.objectReferenceValue != animator) failures.Add("gait Animator link");
    }
    private static void CollectTackFailures(GameObject prefab, RideableHorse rideable, List<string> failures) {
        var saddle = FindTransform(prefab.transform, SaddleNode);
        if (saddle == null) {
            failures.Add("Saddle node");
            return;
        }
        var script = AssetDatabase.LoadAssetAtPath<MonoScript>(SaddleFollowScript);
        var follow = script != null && script.GetClass() != null ? saddle.GetComponent(script.GetClass()) : null;
        if (follow == null) failures.Add("HorseSaddleFollow");
        else {
            var followSo = new SerializedObject(follow);
            CheckBone(followSo, "_anchor", AnchorBone, failures);
            CheckBone(followSo, "_aimAt", AimBone, failures);
        }
        if (rideable == null) return;
        var so = new SerializedObject(rideable);
        Check(so, "_saddle", FindTransform(saddle, SeatNode), failures);
        var seatNode = FindTransform(saddle, SeatNode);
        if (seatNode == null || Vector3.Dot(seatNode.up, rideable.transform.up) < 0.9f) failures.Add("Seat not upright");
        Check(so, "_stirrupLeft", FindTransform(saddle, "Stirrup_L"), failures);
        Check(so, "_stirrupRight", FindTransform(saddle, "Stirrup_R"), failures);
        Check(so, "_reinLeft", FindTransform(saddle, "Rein_L"), failures);
        Check(so, "_reinRight", FindTransform(saddle, "Rein_R"), failures);
        for (var i = 0; i < RideSpeeds.Length; i++) Check(so, RideSpeedProps[i], RideSpeeds[i], failures);
    }
    private static void CollectColliderFailures(GameObject prefab, Transform model, List<string> failures) {
        var collider = prefab.GetComponent<BoxCollider>();
        if (collider == null) {
            failures.Add("BoxCollider");
            return;
        }
        if (collider.isTrigger) failures.Add("BoxCollider trigger");
        if (prefab.layer != ShotLayer) failures.Add("shot layer");
        if (prefab.GetComponent<NavMeshObstacle>() != null) failures.Add("NavMeshObstacle");
        if (model == null) return;
        var bounds = ComputeLocalBounds(model.gameObject, prefab.transform);
        if (bounds.size.sqrMagnitude <= 0f) return;
        if ((collider.center - bounds.center).sqrMagnitude > 0.0001f) failures.Add("BoxCollider center");
        if ((collider.size - bounds.size).sqrMagnitude > 0.0001f) failures.Add("BoxCollider size");
    }
    private static void CollectMaterialFailures(GameObject prefab, List<string> failures) {
        foreach (var renderer in prefab.GetComponentsInChildren<Renderer>(true)) {
            foreach (var material in renderer.sharedMaterials) {
                if (material == null) {
                    failures.Add("null material on " + renderer.name);
                    continue;
                }
                if (!material.shader.name.StartsWith("Universal Render Pipeline/", System.StringComparison.Ordinal))
                    failures.Add(renderer.name + " uses " + material.shader.name);
            }
        }
    }
    private static string AvatarLabel(Animator animator) {
        if (animator == null) return "<no animator>";
        return animator.avatar != null ? animator.avatar.name + " human=" + animator.avatar.isHuman : "<none>";
    }
    private static int CountFoundClips() {
        var count = 0;
        for (var i = 0; i < ClipNames.Length; i++)
            if (AssetDatabase.LoadAssetAtPath<AnimationClip>(ClipFolder + "/" + ClipNames[i] + ".anim") != null) count++;
        return count;
    }
    private static T Load<T>(string path) where T : Object {
        var asset = AssetDatabase.LoadAssetAtPath<T>(path);
        if (asset == null) Debug.LogWarning("[Riding] missing " + path);
        return asset;
    }
    private static Texture2D LoadTexture(string relative) {
        return Load<Texture2D>(TextureFolder + "/" + relative);
    }
    private static void EnsureAssetFolder(string folder) {
        if (AssetDatabase.IsValidFolder(folder)) return;
        var parent = Path.GetDirectoryName(folder)?.Replace('\\', '/');
        if (string.IsNullOrEmpty(parent)) return;
        EnsureAssetFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
    }
    private static void ClearChildren(Transform root) {
        for (var i = root.childCount - 1; i >= 0; i--) Object.DestroyImmediate(root.GetChild(i).gameObject);
    }
    private static T Ensure<T>(GameObject go) where T : Component {
        var component = go.GetComponent<T>();
        return component != null ? component : go.AddComponent<T>();
    }
    private static void SetObject(SerializedObject so, string property, Object value) {
        var found = so.FindProperty(property);
        if (found != null) found.objectReferenceValue = value;
    }
    private static void SetFloat(SerializedObject so, string property, float value) {
        var found = so.FindProperty(property);
        if (found != null) found.floatValue = value;
    }
    private static void Check(SerializedObject so, string property, Object expected, List<string> failures) {
        var found = so.FindProperty(property);
        if (found == null || found.objectReferenceValue != expected) failures.Add(property + " link");
    }
    private static void CheckLinked(SerializedObject so, string property, List<string> failures) {
        var found = so.FindProperty(property);
        if (found == null || found.objectReferenceValue == null) failures.Add(property + " link");
    }
    private static void Check(SerializedObject so, string property, float expected, List<string> failures) {
        var found = so.FindProperty(property);
        if (found == null || Mathf.Abs(found.floatValue - expected) > SpeedTolerance)
            failures.Add(property + " != " + expected.ToString("F4"));
    }
    private static void CheckBone(SerializedObject so, string property, string expectedName, List<string> failures) {
        var found = so.FindProperty(property);
        var bone = found != null ? found.objectReferenceValue as Transform : null;
        if (bone == null || bone.name != expectedName) failures.Add(property + " != " + expectedName);
    }
    private static bool Contains(string value, string part) {
        return value != null && value.IndexOf(part, System.StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
