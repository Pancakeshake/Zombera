// GodotCharacterRigPool.cs — Manages the real UMA Player (garments + combat clips + Idle/Walk/Run
// + Character Creator draft DNA/outfit sync), Tier-0 animated Skeleton3D rig pool, and delegates
// distant crowds & 260+ stress zombies to GodotTier1CrowdPool (zero capsules, zero GC).

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotCharacterRigPool
    {
        private const int MaxTier0Slots = 16;
        private const int MaxHordeStressTier0Slots = 8;
        private const int MaxShowcaseTier0Zombies = 6;
        private const int PrewarmTier0Slots = 8;
        private const float Tier0RadiusSq = 44f * 44f;
        private const float SecondaryShadowCutoffSq = 26f * 26f;
        private const int RoleSquad = 1, RolePed = 2, RoleZombie = 3;

        private static readonly string[] PlayerGarments =
            { "G_Chest_Brown_Leather_Jacket", "G_Legs_Camo_Pants", "G_Feet_Black_Canvas_Shoes", "G_Hands_Black_Tactical_Gloves", "G_Cape_Backpack" };
        private static readonly string[] Tier0Garments =
            { "G_Chest_Denim_Jacket", "G_Legs_Police_Pants", "G_Feet_Black_Canvas_Shoes", "G_Cape_Backpack" };
        private static readonly Color[] JacketTints =
            { new(0.24f, 0.30f, 0.25f), new(0.20f, 0.22f, 0.26f), new(0.46f, 0.18f, 0.18f), new(0.32f, 0.26f, 0.20f) };

        private struct Tier0Candidate
        {
            public int Key, Role;
            public float DistSq, SortScore, X, Y, Z, Yaw, Speed;
            public bool IsFemale, FastFlag;
            public byte CombatState;
        }

        private sealed class SkinnedSlot
        {
            public Node3D Root;
            public Skeleton3D Skeleton;
            public AnimationPlayer Anim;
            public MeshInstance3D BodyMesh, BackpackMesh;
            public readonly List<MeshInstance3D> SecondaryGarments = new(6);
            public bool IsFemale, UsedThisFrame, HasPrevPos, SecondaryShadowsOn;
            public int AssignedKey, CurrentRole, OutfitVariant = -2;
            public float PrevX, PrevZ, SmoothSpeed, MoveHoldSec, VisualYaw;
            public string ActiveClip = "", LastDesiredClip = "";
        }

        private readonly GodotGarmentLibrary _garments = new();
        private readonly GodotTier1CrowdPool _tier1 = new();
        private readonly List<SkinnedSlot> _tier0Pool = new(MaxTier0Slots);
        private readonly Tier0Candidate[] _candidates = new Tier0Candidate[MaxTier0Slots];
        private readonly HashSet<int> _tier0ActiveKeys = new(MaxTier0Slots * 2);
        private readonly List<WorldSimBuildingMeta> _nearbyBuildings = new(24);
        private readonly List<MeshInstance3D> _playerGarments = new(8);
        private readonly string[] _playerOutfitScratch = new string[5];
        private readonly Dictionary<ulong, AnimationPlayer> _animCache = new(32);

        private Node3D _root, _templatesHost, _tier0Host, _playerRoot, _maleTemplate, _femaleTemplate;
        private Skeleton3D _playerSkeleton;
        private AnimationPlayer _playerAnim;
        private string _playerActiveClip = "", _playerLastDesiredClip = "";
        private MeshInstance3D _targetRing;
        private AnimationLibrary _combatLibrary, _zombieCombatLibrary;
        private Shader _modularShader;
        private ShaderMaterial _zombieBodyMat;

        private GodotSurvivorDraft _activeDraft;
        private Vector3 _playerScale = Vector3.One;
        private bool _playerIsFemale;

        public bool PlayerGlbLoaded { get; private set; }
        public Node3D PlayerRoot => _playerRoot;
        public int LoadedGarmentCount => _garments.LoadedTemplateCount;
        public int CombatClipCount { get; private set; }
        public int ActiveTier0Count { get; private set; }
        public int ActiveTier1Count => _tier1.ActiveCount;
        public bool SuppressTier0ForShowcase { get; set; }
        public void CopyRenderedZombieXZ(List<Vector2> dest) => _tier1.CopyZombieXZ(dest);

        public void Initialize(Node3D parent, ZomberaAssetPaths paths)
        {
            _root = new Node3D { Name = "RealCharacters" }; parent.AddChild(_root);
            _templatesHost = new Node3D { Name = "_RigTemplates", Visible = false, ProcessMode = Node.ProcessModeEnum.Disabled };
            _root.AddChild(_templatesHost);
            _tier0Host = new Node3D { Name = "Tier0SkinnedActors" }; _root.AddChild(_tier0Host);

            InitShaders();
            _garments.Initialize(paths);

            var rawMale = GodotGlbMeshExtractor.LoadScene(paths?.PlayerGlbPath);
            _tier1.Initialize(_root, rawMale, paths, _garments);
            ResolveAndLoadCombatLibraries(paths, rawMale);

            _playerRoot = BuildPlayerRig(rawMale);
            _root.AddChild(_playerRoot);
            _targetRing = CreateMoveTargetRing();
            _root.AddChild(_targetRing);

            PrepareRigTemplates(rawMale, paths?.FemaleGlbPath);
            PrewarmTier0Pool();
            if (_activeDraft != null) ApplySurvivorDraft(_activeDraft);
        }

        public void ApplySurvivorDraft(GodotSurvivorDraft draft)
        {
            if (draft == null) return;
            _activeDraft = draft;

            var hDna = draft.BodyDna != null && draft.BodyDna.Length > 0 ? draft.BodyDna[0] : 0.5f;
            var bDna = draft.BodyDna != null && draft.BodyDna.Length > 1 ? draft.BodyDna[1] : 0.5f;
            var sDna = draft.BodyDna != null && draft.BodyDna.Length > 2 ? draft.BodyDna[2] : 0.5f;
            var hScale = Math.Clamp(0.90f + hDna * 0.22f, 0.88f, 1.14f);
            var wScale = Math.Clamp(0.88f + (bDna * 0.6f + sDna * 0.4f) * 0.24f, 0.88f, 1.14f);
            _playerScale = new Vector3(wScale, hScale, wScale);
            if (_playerRoot == null) return;

            _playerRoot.Scale = _playerScale;
            if (draft.IsFemale != _playerIsFemale) TrySwapPlayerGenderRig(draft.IsFemale);
            ApplyPlayerOutfitAndTint(draft);
        }

        public void SyncAll(
            GameSimFrame frame, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface,
            IReadOnlyList<WorldSimBuildingMeta> buildings, float timeSec, int extraStressZombies,
            float dt = 0.016f, bool playerCrouched = false, bool oneShotActionActive = false)
        {
            if (frame == null) return;
            GodotTier1CrowdPool.CollectNearbyBuildings(buildings, frame.FocusX, frame.FocusZ, 52f, _nearbyBuildings);
            _tier1.BeginContactShadows();
            SyncPlayer(frame.Player, terrain, surface, dt, playerCrouched, oneShotActionActive);
            var candCount = CollectNearestTier0Candidates(frame, extraStressZombies, timeSec);
            SyncTier0Slots(candCount, frame.FocusX, frame.FocusZ, terrain, surface, dt);
            _tier1.SyncAll(frame, _tier0ActiveKeys, RoleSquad, RolePed, RoleZombie, terrain, surface, buildings, timeSec, extraStressZombies);
        }

        public Node3D InstantiateDressedShowcaseRig(
            string[] garmentNames, bool isZombie, Color? chestTint, out AnimationPlayer anim, bool isFemale = false)
        {
            anim = null;
            var template = (isFemale && _femaleTemplate != null) ? _femaleTemplate : _maleTemplate;
            if (template?.Duplicate() is not Node3D clone) return null;
            clone.Visible = true;
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(clone);
            if (skel != null)
            {
                StripGarmentChildren(skel);
                GodotCharacterHairBuilder.StripHairAttachment(skel);
                var attached = new List<MeshInstance3D>(8);
                _garments.AttachOutfit(skel, isFemale, garmentNames, attached);
                if (chestTint.HasValue) TintChestGarments(attached, chestTint.Value);
                GodotCharacterHairBuilder.EnsureUndershirtAttached(skel, _garments, isFemale, attached);
                var hairCol = isFemale ? new Color(0.28f, 0.16f, 0.12f) : new Color(0.18f, 0.14f, 0.10f);
                GodotCharacterHairBuilder.AttachHairToSkeleton(skel, isFemale, isZombie ? hairCol.Darkened(0.22f) : hairCol, out var hMat);
                StyleNaturalHairMaterial(hMat, isZombie ? hairCol.Darkened(0.22f) : hairCol);
            }
            if (isZombie) ApplyZombieBodyMaterial(clone, _zombieBodyMat);
            else TintBodySkinMeshes(clone, DefaultSkinTint);
            ApplyRigShadowPolicy(clone, castPrimaryShadow: true);
            anim = GetCachedAnim(clone);
            if (anim != null)
            {
                anim.Active = true;
                if (!isFemale && _combatLibrary != null && !anim.HasAnimationLibrary("combat")) anim.AddAnimationLibrary("combat", _combatLibrary);
                if (!isFemale && _zombieCombatLibrary != null && !anim.HasAnimationLibrary("zcombat")) anim.AddAnimationLibrary("zcombat", _zombieCombatLibrary);
            }
            return clone;
        }

        private void TrySwapPlayerGenderRig(bool isFemale)
        {
            var src = (isFemale && _femaleTemplate != null) ? _femaleTemplate : _maleTemplate;
            if (src?.Duplicate() is not Node3D clone) return;
            for (var i = _playerRoot.GetChildCount() - 1; i >= 0; i--) { var ch = _playerRoot.GetChild(i); _playerRoot.RemoveChild(ch); ch.QueueFree(); }
            clone.Name = isFemale ? "PlayerFemaleRig" : "PlayerMaleRig";
            clone.Visible = true;
            _playerRoot.AddChild(clone);
            _playerIsFemale = isFemale;
            _playerSkeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(clone);
            BindPlayerAnimation(clone);
        }

        private void ApplyPlayerOutfitAndTint(GodotSurvivorDraft draft)
        {
            var jacketTint = JacketTints[Math.Abs(draft.JacketIdx) % JacketTints.Length];
            if (_playerSkeleton != null)
            {
                StripGarmentChildren(_playerSkeleton);
                _playerGarments.Clear();
                _playerOutfitScratch[0] = _garments.PickSlotMesh(draft.IsFemale, "Chest", draft.JacketIdx) ?? PlayerGarments[0];
                _playerOutfitScratch[1] = _garments.PickSlotMesh(draft.IsFemale, "Legs", draft.PantsIdx) ?? PlayerGarments[1];
                _playerOutfitScratch[2] = PlayerGarments[2]; _playerOutfitScratch[3] = PlayerGarments[3]; _playerOutfitScratch[4] = PlayerGarments[4];
                _garments.AttachOutfit(_playerSkeleton, draft.IsFemale, _playerOutfitScratch, _playerGarments);
                TintChestGarments(_playerGarments, jacketTint);
                ApplyPlayerOutfitPolish(draft);
                return;
            }
            if (_playerRoot.GetNodeOrNull<MeshInstance3D>("FallbackPlayer")?.MaterialOverride is StandardMaterial3D fm) fm.AlbedoColor = jacketTint;
        }

        private static void StripGarmentChildren(Skeleton3D skel)
        {
            for (var i = skel.GetChildCount() - 1; i >= 0; i--)
                if (skel.GetChild(i) is MeshInstance3D ch && ch.Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase)) { skel.RemoveChild(ch); ch.QueueFree(); }
        }

        private static void TintChestGarments(List<MeshInstance3D> attached, Color tint)
        {
            for (var i = 0; i < attached.Count; i++)
            {
                var mi = attached[i];
                if (GodotCharacterHairBuilder.IsUndershirtMesh(mi)) continue;
                if (!mi.Name.ToString().StartsWith("G_Chest", StringComparison.OrdinalIgnoreCase) || mi.Mesh == null || mi.Mesh.GetSurfaceCount() == 0) continue;
                if ((mi.GetSurfaceOverrideMaterial(0) ?? mi.GetActiveMaterial(0)) is StandardMaterial3D sm)
                {
                    var clone = (StandardMaterial3D)sm.Duplicate();
                    clone.AlbedoColor = Colors.White.Lerp(tint, 0.55f);
                    mi.SetSurfaceOverrideMaterial(0, clone);
                }
            }
        }

        private void InitShaders()
        {
            _modularShader = ResourceLoader.Exists("res://shaders/modular_character.gdshader")
                ? GD.Load<Shader>("res://shaders/modular_character.gdshader") : null;
            _zombieBodyMat = CreateModularMaterial(new Color(0.68f, 0.73f, 0.64f), 0.84f, 0.78f, 0.34f, 0.10f, 1u | 2u | 8u | 16u);
        }

        private ShaderMaterial CreateModularMaterial(Color baseColor, float roughness, float infected, float blood, float wetness, uint hideMask)
        {
            if (_modularShader == null) return null;
            var mat = new ShaderMaterial { Shader = _modularShader };
            mat.SetShaderParameter("base_color", baseColor); mat.SetShaderParameter("roughness_val", roughness);
            mat.SetShaderParameter("infected_progress", infected); mat.SetShaderParameter("blood_amount", blood);
            mat.SetShaderParameter("wetness", wetness); mat.SetShaderParameter("use_body_hide", hideMask != 0u);
            mat.SetShaderParameter("body_hide_mask", hideMask); mat.SetShaderParameter("severed_zone_mask", 0u);
            return mat;
        }

        private static readonly string[] SurvivorCombatPackFiles =
            { "clips_ual_combat.glb", "clips_ki_melee.glb", "clips_ki_ranged.glb" };

        private void ResolveAndLoadCombatLibraries(ZomberaAssetPaths paths, Node3D rawMale)
        {
            if (string.IsNullOrWhiteSpace(paths?.CombatAssetsDir)) return;
            var skel = rawMale != null ? GodotGlbMeshExtractor.FindFirst<Skeleton3D>(rawMale) : null;
            var skelPrefix = ResolveSkeletonTrackPrefix(rawMale);
            var merged = new AnimationLibrary();
            for (var i = 0; i < SurvivorCombatPackFiles.Length; i++)
            {
                var pack = GodotGlbMeshExtractor.ExtractAnimationClips(Path.Combine(paths.CombatAssetsDir, SurvivorCombatPackFiles[i]), skelPrefix, skel);
                if (pack == null) continue;
                foreach (var clipName in pack.GetAnimationList())
                    if (!merged.HasAnimation(clipName)) merged.AddAnimation(clipName, pack.GetAnimation(clipName));
            }
            var survCount = merged.GetAnimationList().Count;
            if (survCount > 0) { _combatLibrary = merged; CombatClipCount += survCount; }
            _zombieCombatLibrary = GodotGlbMeshExtractor.ExtractAnimationClips(Path.Combine(paths.CombatAssetsDir, "clips_zombie_combat.glb"), skelPrefix, skel);
            if (_zombieCombatLibrary != null) CombatClipCount += _zombieCombatLibrary.GetAnimationList().Count;
        }

        private static string ResolveSkeletonTrackPrefix(Node3D model)
        {
            var anim = model != null ? GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(model) : null;
            if (anim != null)
            {
                var names = anim.GetAnimationList();
                for (var i = 0; i < names.Length; i++)
                {
                    var clip = anim.GetAnimation(names[i]);
                    if (clip == null || clip.GetTrackCount() == 0) continue;
                    var path = clip.TrackGetPath(0).ToString();
                    var colon = path.IndexOf(':');
                    if (colon > 0) return path.Substring(0, colon);
                }
            }
            return "UMA_Male_Rig/Skeleton3D";
        }

        private Node3D BuildPlayerRig(Node3D rawMale)
        {
            var root = new Node3D { Name = "PlayerActor" };
            var model = rawMale?.Duplicate() as Node3D;
            if (model == null)
            {
                root.AddChild(new MeshInstance3D { Name = "FallbackPlayer", Mesh = GodotTier1CrowdPool.BuildFallbackBoxHumanoid(out _), MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.78f, 0.95f), Roughness = 0.5f } });
                return root;
            }
            root.AddChild(model); PlayerGlbLoaded = true;
            _playerSkeleton = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(model);
            if (_playerSkeleton != null) { _garments.AttachOutfit(_playerSkeleton, isFemale: false, PlayerGarments, _playerGarments); ApplyPlayerOutfitPolish(null, model); }
            ApplyRigShadowPolicy(model, castPrimaryShadow: true);
            BindPlayerAnimation(model);
            return root;
        }

        private AnimationPlayer GetCachedAnim(Node root)
        {
            if (root == null) return null;
            var id = root.GetInstanceId();
            if (_animCache.TryGetValue(id, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
            var found = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(root);
            if (found != null) _animCache[id] = found;
            return found;
        }

        private void BindPlayerAnimation(Node3D model)
        {
            _playerActiveClip = ""; _playerLastDesiredClip = ""; _playerAnim = GetCachedAnim(model);
            if (_playerAnim == null) return;
            _playerAnim.Active = true;
            var combatLib = ResolveCombatLibraryForPlayer(_playerAnim, _playerIsFemale);
            if (combatLib != null && !_playerAnim.HasAnimationLibrary("combat")) _playerAnim.AddAnimationLibrary("combat", combatLib);
            ConfigureLocomotionLoops(_playerAnim);
            PlayClipIfExists(_playerAnim, "Idle", ref _playerActiveClip, 0f);
        }

        private void PrepareRigTemplates(Node3D rawMale, string femaleGlbPath)
        {
            _maleTemplate = FinalizeRigTemplate(rawMale, isFemale: false, "TemplateMale");
            _femaleTemplate = FinalizeRigTemplate(GodotGlbMeshExtractor.LoadScene(femaleGlbPath), isFemale: true, "TemplateFemale") ?? _maleTemplate;
        }

        private Node3D FinalizeRigTemplate(Node3D model, bool isFemale, string name)
        {
            if (model == null) return null;
            model.Name = name;
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(model);
            if (skel != null) _garments.AttachOutfit(skel, isFemale, Tier0Garments);
            ApplyRigShadowPolicy(model, castPrimaryShadow: true);
            var anim = GetCachedAnim(model);
            if (anim != null) { ConfigureLocomotionLoops(anim); anim.Active = false; }
            _templatesHost.AddChild(model);
            return model;
        }

        private void PrewarmTier0Pool()
        {
            if (_maleTemplate == null) return;
            for (var i = 0; i < PrewarmTier0Slots; i++) CreateTier0Slot(isFemale: (i & 1) == 1);
        }

        private SkinnedSlot CreateTier0Slot(bool isFemale)
        {
            var src = (isFemale && _femaleTemplate != null) ? _femaleTemplate : _maleTemplate;
            if (src?.Duplicate() is not Node3D clone) return null;
            clone.Name = $"Tier0Actor_{_tier0Pool.Count}"; clone.Visible = false; _tier0Host.AddChild(clone);
            var anim = GetCachedAnim(clone);
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(clone);
            if (anim != null)
            {
                anim.Active = false;
                var zLib = ResolveZombieCombatLibraryForSlot(anim, isFemale, skel);
                if (zLib != null && !anim.HasAnimationLibrary("zcombat")) anim.AddAnimationLibrary("zcombat", zLib);
                ConfigureLocomotionLoops(anim);
            }
            var meshes = new List<MeshInstance3D>(8);
            GodotGlbMeshExtractor.CollectAll(clone, meshes);
            var slot = new SkinnedSlot { Root = clone, Skeleton = skel, Anim = anim, IsFemale = isFemale, AssignedKey = -1 };
            for (var i = 0; i < meshes.Count; i++)
            {
                var n = meshes[i].Name.ToString();
                if (n.Contains("Backpack", StringComparison.OrdinalIgnoreCase)) slot.BackpackMesh = meshes[i];
                if (n.StartsWith("G_", StringComparison.OrdinalIgnoreCase) || IsMinorShadowSkipPart(n))
                {
                    meshes[i].CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                    if (n.StartsWith("G_", StringComparison.OrdinalIgnoreCase)) slot.SecondaryGarments.Add(meshes[i]);
                }
                else if (slot.BodyMesh == null) { slot.BodyMesh = meshes[i]; meshes[i].CastShadow = GeometryInstance3D.ShadowCastingSetting.On; }
            }
            _tier0Pool.Add(slot);
            return slot;
        }

        private void SyncPlayer(GameSimPlayerDto p, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float dt, bool playerCrouched, bool oneShotActionActive)
        {
            if (p == null || _playerRoot == null) return;
            UpdatePlayerLocomotion(p, dt, playerCrouched, oneShotActionActive, out var procCrouch);
            var y = SampleWalkableY(terrain, surface, p.X, p.Z, p.Y);
            _playerRoot.GlobalPosition = new Vector3(p.X, y, p.Z);
            _playerRoot.Rotation = new Vector3(procCrouch ? Mathf.DegToRad(15f) : 0f, -p.Yaw, 0f);
            _playerRoot.Scale = procCrouch
                ? new Vector3(_playerScale.X * 1.03f, _playerScale.Y * 0.78f, _playerScale.Z * 1.03f)
                : _playerScale;
            if (_targetRing == null) return;
            var showRing = p.Moving && p.TargetX.HasValue && p.TargetZ.HasValue;
            _targetRing.Visible = showRing;
            if (showRing)
                _targetRing.GlobalPosition = new Vector3(p.TargetX.Value, SampleWalkableY(terrain, surface, p.TargetX.Value, p.TargetZ.Value, y) + 0.12f, p.TargetZ.Value);
        }

        private void TryInsertCandidate(
            ref int count, int slotLimit, int key, int role, float distSq, bool isFemale,
            float x, float y, float z, float yaw, float speed, bool fastFlag, byte combatState = 0)
        {
            var sortScore = role == RoleZombie ? distSq : distSq * 0.45f;
            var slotIdx = count;
            if (count >= slotLimit)
            {
                var worstIdx = 0; var worstScore = _candidates[0].SortScore;
                for (var i = 1; i < slotLimit; i++)
                    if (_candidates[i].SortScore > worstScore) { worstScore = _candidates[i].SortScore; worstIdx = i; }
                if (sortScore >= worstScore) return;
                slotIdx = worstIdx;
            }
            else count++;
            _candidates[slotIdx] = new Tier0Candidate { Key = key, Role = role, DistSq = distSq, SortScore = sortScore, IsFemale = isFemale, X = x, Y = y, Z = z, Yaw = yaw, Speed = speed, FastFlag = fastFlag, CombatState = combatState };
        }

        private void SyncTier0Slots(int candCount, float focusX, float focusZ, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float dt)
        {
            _tier0ActiveKeys.Clear();
            _tier0PlacedCount = 0;
            for (var i = 0; i < _tier0Pool.Count; i++) _tier0Pool[i].UsedThisFrame = false;
            var active = 0;
            for (var c = 0; c < candCount; c++)
            {
                ref readonly var cand = ref _candidates[c];
                var slot = AcquireSlotForCandidate(in cand);
                if (slot == null) continue;
                var switched = slot.AssignedKey != cand.Key;
                slot.UsedThisFrame = true; slot.AssignedKey = cand.Key;
                ApplyCandidateToSlot(slot, in cand, focusX, focusZ, switched, terrain, surface, dt);
                _tier0ActiveKeys.Add(cand.Key); active++;
            }
            for (var i = 0; i < _tier0Pool.Count; i++)
                if (!_tier0Pool[i].UsedThisFrame)
                {
                    var idle = _tier0Pool[i];
                    idle.Root.Visible = false; idle.AssignedKey = -1; idle.HasPrevPos = false;
                    if (idle.Anim != null && idle.Anim.Active) idle.Anim.Active = false;
                }
            ActiveTier0Count = active;
        }

        private SkinnedSlot AcquireSlotForCandidate(in Tier0Candidate cand)
        {
            for (var i = 0; i < _tier0Pool.Count; i++) if (!_tier0Pool[i].UsedThisFrame && _tier0Pool[i].AssignedKey == cand.Key) return _tier0Pool[i];
            for (var i = 0; i < _tier0Pool.Count; i++) if (!_tier0Pool[i].UsedThisFrame && _tier0Pool[i].IsFemale == cand.IsFemale) return _tier0Pool[i];
            if (_tier0Pool.Count < MaxTier0Slots) return CreateTier0Slot(cand.IsFemale);
            for (var i = 0; i < _tier0Pool.Count; i++) if (!_tier0Pool[i].UsedThisFrame) return _tier0Pool[i];
            return null;
        }

        private void ApplyCandidateToSlot(SkinnedSlot slot, in Tier0Candidate cand, float focusX, float focusZ, bool switched, WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float dt)
        {
            var cx = cand.X; var cz = cand.Z;
            GodotTier1CrowdPool.TryPushOutsideBuildings(_nearbyBuildings, ref cx, ref cz, 2.0f, cand.Key);
            EnforceTier0ShowcaseAndRepulsion(ref cx, ref cz, focusX, focusZ, cand.Key);
            surface?.TryNudgeOffElevatedPaint(terrain, _nearbyBuildings, _tier0PlacedXZ, _tier0PlacedCount, ref cx, ref cz, focusX, focusZ, SuppressTier0ForShowcase ? 6.6f : 0f, SuppressTier0ForShowcase ? 0.005f : 0.055f);
            if (_tier0PlacedCount < _tier0PlacedXZ.Length) _tier0PlacedXZ[_tier0PlacedCount++] = new Vector2(cx, cz);
            var y = SampleWalkableY(terrain, surface, cx, cz, cand.Y);
            var visualYaw = ResolveTier0FacingYaw(slot, in cand, cx, cz, switched, dt);
            slot.Root.GlobalPosition = new Vector3(cx, y, cz);
            slot.Root.Rotation = new Vector3(0f, visualYaw, 0f);
            slot.Root.Visible = true;
            if (slot.Anim != null && !slot.Anim.Active) slot.Anim.Active = true;
            _tier1.AppendContactShadow(cx, y, cz, visualYaw, 1.12f);
            ApplyTier0RoleOutfit(slot, cand.Role, cand.Key);
            slot.CurrentRole = cand.Role;
            if (slot.BackpackMesh != null) slot.BackpackMesh.Visible = cand.Role == RoleSquad;
            UpdateSlotSecondaryShadows(slot, cand.DistSq <= SecondaryShadowCutoffSq);
            UpdateTier0SlotAnimation(slot, in cand, cx, cz, switched, dt);
        }

        private static void UpdateSlotSecondaryShadows(SkinnedSlot slot, bool enableNearShadows)
        {
            if (slot.SecondaryShadowsOn == enableNearShadows) return;
            slot.SecondaryShadowsOn = enableNearShadows;
            var mode = enableNearShadows ? GeometryInstance3D.ShadowCastingSetting.On : GeometryInstance3D.ShadowCastingSetting.Off;
            for (var i = 0; i < slot.SecondaryGarments.Count; i++)
            {
                var mi = slot.SecondaryGarments[i];
                if (mi == null || !GodotObject.IsInstanceValid(mi)) continue;
                var n = mi.Name.ToString();
                var isSmallAcc = n.Contains("Feet", StringComparison.OrdinalIgnoreCase) || n.Contains("Hands", StringComparison.OrdinalIgnoreCase) || n.Contains("Backpack", StringComparison.OrdinalIgnoreCase) || n.Contains("Hair", StringComparison.OrdinalIgnoreCase);
                mi.CastShadow = isSmallAcc ? GeometryInstance3D.ShadowCastingSetting.Off : mode;
            }
        }

        private static MeshInstance3D CreateMoveTargetRing() => new()
        {
            Name = "MoveTargetRing", Visible = false, Mesh = new CylinderMesh { TopRadius = 0.7f, BottomRadius = 0.7f, Height = 0.08f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.22f, 0.22f), EmissionEnabled = true, Emission = new Color(0.95f, 0.22f, 0.22f), EmissionEnergyMultiplier = 1.6f }
        };

        private static float SampleWalkableY(WorldTerrainSampler terrain, GodotWalkableSurfaceSampler surface, float x, float z, float fallbackY) =>
            surface != null ? surface.SampleActorGroundY(terrain, x, z) : (terrain != null ? terrain.Sample(x, z) : fallbackY);

        private static int PackKey(int role, int id) => (role << 24) | (id & 0x00FFFFFF);
        private static float DistSq(float x1, float z1, float x2, float z2) { var dx = x1 - x2; var dz = z1 - z2; return dx * dx + dz * dz; }
        private static bool IsFemaleSex(string sex) => string.Equals(sex, "female", StringComparison.OrdinalIgnoreCase);
    }
}
