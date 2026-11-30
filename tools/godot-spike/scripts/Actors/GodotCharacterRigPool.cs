// GodotCharacterRigPool.cs — Manages the real UMA Player (garments + combat clips + Idle/Walk/Run),
// Tier-0 animated Skeleton3D rig pool (<= 45 m, up to 36 nearest squad/peds/zombies), and delegates
// distant > 45 m crowds & 260+ stress zombies to GodotTier1CrowdPool (zero capsules, zero GC).

using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed class GodotCharacterRigPool
    {
        private const int MaxTier0Slots = 36;
        private const int PrewarmTier0Slots = 8;
        private const float Tier0RadiusSq = 45f * 45f;

        private const int RoleSquad = 1;
        private const int RolePed = 2;
        private const int RoleZombie = 3;

        private static readonly string[] PlayerGarments =
        {
            "G_Chest_Brown_Leather_Jacket",
            "G_Legs_Camo_Pants",
            "G_Feet_Black_Canvas_Shoes",
            "G_Hands_Black_Tactical_Gloves",
            "G_Cape_Backpack"
        };

        private static readonly string[] Tier0Garments =
        {
            "G_Chest_Denim_Jacket",
            "G_Legs_Police_Pants",
            "G_Feet_Black_Canvas_Shoes",
            "G_Cape_Backpack"
        };

        private struct Tier0Candidate
        {
            public int Key, Role;
            public float DistSq, X, Y, Z, Yaw, Speed;
            public bool IsFemale, FastFlag;
        }

        private sealed class SkinnedSlot
        {
            public Node3D Root;
            public AnimationPlayer Anim;
            public MeshInstance3D BodyMesh;
            public MeshInstance3D BackpackMesh;
            public bool IsFemale, UsedThisFrame;
            public int AssignedKey, CurrentRole;
            public string ActiveClip = "";
        }

        private readonly GodotGarmentLibrary _garments = new();
        private readonly GodotTier1CrowdPool _tier1 = new();
        private readonly List<SkinnedSlot> _tier0Pool = new(MaxTier0Slots);
        private readonly Tier0Candidate[] _candidates = new Tier0Candidate[MaxTier0Slots];
        private readonly HashSet<int> _tier0ActiveKeys = new(MaxTier0Slots * 2);

        private Node3D _root;
        private Node3D _templatesHost;
        private Node3D _tier0Host;
        private Node3D _playerRoot;
        private AnimationPlayer _playerAnim;
        private string _playerActiveClip = "";
        private MeshInstance3D _targetRing;

        private Node3D _maleTemplate;
        private Node3D _femaleTemplate;
        private AnimationLibrary _combatLibrary;
        private AnimationLibrary _zombieCombatLibrary;

        private Shader _modularShader;
        private ShaderMaterial _humanBodyMat;
        private ShaderMaterial _squadBodyMat;
        private ShaderMaterial _zombieBodyMat;

        public bool PlayerGlbLoaded { get; private set; }
        public Node3D PlayerRoot => _playerRoot;
        public int LoadedGarmentCount => _garments.LoadedTemplateCount;
        public int CombatClipCount { get; private set; }
        public int ActiveTier0Count { get; private set; }
        public int ActiveTier1Count => _tier1.ActiveCount;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths)
        {
            _root = new Node3D { Name = "RealCharacters" };
            parent.AddChild(_root);

            _templatesHost = new Node3D { Name = "_RigTemplates", Visible = false, ProcessMode = Node.ProcessModeEnum.Disabled };
            _root.AddChild(_templatesHost);

            _tier0Host = new Node3D { Name = "Tier0SkinnedActors" };
            _root.AddChild(_tier0Host);

            InitShaders();
            _garments.Initialize(paths);

            var rawMale = GodotGlbMeshExtractor.LoadScene(paths?.PlayerGlbPath);
            _tier1.Initialize(_root, rawMale, paths, _humanBodyMat, _squadBodyMat, _zombieBodyMat);
            ResolveAndLoadCombatLibraries(paths, rawMale);

            _playerRoot = BuildPlayerRig(rawMale);
            _root.AddChild(_playerRoot);
            _targetRing = CreateMoveTargetRing();
            _root.AddChild(_targetRing);

            PrepareRigTemplates(rawMale, paths?.FemaleGlbPath);
            PrewarmTier0Pool();
        }

        public void SyncAll(GameSimFrame frame, WorldTerrainSampler terrain, float timeSec, int extraStressZombies)
        {
            if (frame == null) return;
            SyncPlayer(frame.Player, terrain);
            var candCount = CollectNearestTier0Candidates(frame);
            SyncTier0Slots(candCount, terrain);
            _tier1.SyncAll(frame, _tier0ActiveKeys, RoleSquad, RolePed, RoleZombie, terrain, timeSec, extraStressZombies);
        }

        private void InitShaders()
        {
            _modularShader = ResourceLoader.Exists("res://shaders/modular_character.gdshader")
                ? GD.Load<Shader>("res://shaders/modular_character.gdshader")
                : null;

            _humanBodyMat = CreateModularMaterial(new Color(0.92f, 0.90f, 0.88f), 0.68f, 0f, 0f, 0.08f, 0u);
            _squadBodyMat = CreateModularMaterial(new Color(0.84f, 0.94f, 1.0f), 0.62f, 0f, 0.05f, 0.08f, 0u);
            _zombieBodyMat = CreateModularMaterial(new Color(0.76f, 0.82f, 0.72f), 0.76f, 0.78f, 0.34f, 0.14f, 0u);
        }

        private ShaderMaterial CreateModularMaterial(
            Color baseColor, float roughness, float infected, float blood, float wetness, uint hideMask)
        {
            if (_modularShader == null) return null;
            var mat = new ShaderMaterial { Shader = _modularShader };
            mat.SetShaderParameter("base_color", baseColor);
            mat.SetShaderParameter("roughness_val", roughness);
            mat.SetShaderParameter("infected_progress", infected);
            mat.SetShaderParameter("blood_amount", blood);
            mat.SetShaderParameter("wetness", wetness);
            mat.SetShaderParameter("use_body_hide", hideMask != 0u);
            mat.SetShaderParameter("body_hide_mask", hideMask);
            mat.SetShaderParameter("severed_zone_mask", 0u);
            return mat;
        }

        private void ResolveAndLoadCombatLibraries(ZomberaAssetPaths paths, Node3D rawMale)
        {
            if (string.IsNullOrWhiteSpace(paths?.CombatAssetsDir)) return;

            var skel = rawMale != null ? GodotGlbMeshExtractor.FindFirst<Skeleton3D>(rawMale) : null;
            var skelPrefix = ResolveSkeletonTrackPrefix(rawMale);

            var ualPath = Path.Combine(paths.CombatAssetsDir, "clips_ual_combat.glb");
            _combatLibrary = GodotGlbMeshExtractor.ExtractAnimationClips(ualPath, skelPrefix, skel);
            if (_combatLibrary != null) CombatClipCount += _combatLibrary.GetAnimationList().Count;

            var zPath = Path.Combine(paths.CombatAssetsDir, "clips_zombie_combat.glb");
            _zombieCombatLibrary = GodotGlbMeshExtractor.ExtractAnimationClips(zPath, skelPrefix, skel);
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
                root.AddChild(new MeshInstance3D
                {
                    Name = "FallbackPlayer",
                    Mesh = GodotTier1CrowdPool.BuildFallbackBoxHumanoid(out _),
                    MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.18f, 0.78f, 0.95f), Roughness = 0.5f }
                });
                return root;
            }

            root.AddChild(model);
            PlayerGlbLoaded = true;

            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(model);
            if (skel != null) _garments.AttachOutfit(skel, isFemale: false, PlayerGarments);

            _playerAnim = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(model);
            if (_playerAnim != null)
            {
                ConfigureLocomotionLoops(_playerAnim);
                if (_combatLibrary != null && !_playerAnim.HasAnimationLibrary("combat"))
                    _playerAnim.AddAnimationLibrary("combat", _combatLibrary);
                PlayClipIfExists(_playerAnim, "Idle", ref _playerActiveClip, 0f);
            }
            return root;
        }

        private void PrepareRigTemplates(Node3D rawMale, string femaleGlbPath)
        {
            _maleTemplate = FinalizeRigTemplate(rawMale, isFemale: false, "TemplateMale");
            var rawFemale = GodotGlbMeshExtractor.LoadScene(femaleGlbPath);
            _femaleTemplate = FinalizeRigTemplate(rawFemale, isFemale: true, "TemplateFemale") ?? _maleTemplate;
        }

        private Node3D FinalizeRigTemplate(Node3D model, bool isFemale, string name)
        {
            if (model == null) return null;

            model.Name = name;
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(model);
            if (skel != null) _garments.AttachOutfit(skel, isFemale, Tier0Garments);

            var anim = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(model);
            if (anim != null)
            {
                ConfigureLocomotionLoops(anim);
                anim.Active = false;
            }
            _templatesHost.AddChild(model);
            return model;
        }

        private void PrewarmTier0Pool()
        {
            if (_maleTemplate == null) return;
            for (var i = 0; i < PrewarmTier0Slots; i++)
                CreateTier0Slot(isFemale: (i & 1) == 1);
        }

        private SkinnedSlot CreateTier0Slot(bool isFemale)
        {
            var src = (isFemale && _femaleTemplate != null) ? _femaleTemplate : _maleTemplate;
            if (src?.Duplicate() is not Node3D clone) return null;

            clone.Name = $"Tier0Actor_{_tier0Pool.Count}";
            clone.Visible = false;
            _tier0Host.AddChild(clone);

            var anim = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(clone);
            if (anim != null)
            {
                anim.Active = true;
                if (!isFemale && _zombieCombatLibrary != null && !anim.HasAnimationLibrary("zcombat"))
                    anim.AddAnimationLibrary("zcombat", _zombieCombatLibrary);
            }

            var meshes = new List<MeshInstance3D>(8);
            GodotGlbMeshExtractor.CollectAll(clone, meshes);
            MeshInstance3D bodyMesh = null, backpack = null;
            for (var i = 0; i < meshes.Count; i++)
            {
                var n = meshes[i].Name.ToString();
                if (n.Contains("Backpack", StringComparison.OrdinalIgnoreCase)) backpack = meshes[i];
                else if (!n.StartsWith("G_", StringComparison.OrdinalIgnoreCase) && bodyMesh == null) bodyMesh = meshes[i];
            }

            var slot = new SkinnedSlot
            {
                Root = clone, Anim = anim, BodyMesh = bodyMesh, BackpackMesh = backpack,
                IsFemale = isFemale, AssignedKey = -1, CurrentRole = 0
            };
            _tier0Pool.Add(slot);
            return slot;
        }

        private void SyncPlayer(GameSimPlayerDto p, WorldTerrainSampler terrain)
        {
            if (p == null || _playerRoot == null) return;

            var y = terrain != null ? terrain.Sample(p.X, p.Z) : p.Y;
            _playerRoot.GlobalPosition = new Vector3(p.X, y, p.Z);
            _playerRoot.Rotation = new Vector3(0f, -p.Yaw, 0f);

            if (_playerAnim != null)
            {
                var desired = !p.Moving ? "Idle" : (p.Speed > 4.6f ? "Sprint" : (p.Speed > 2.4f ? "Jog" : "Walk"));
                PlayClipIfExists(_playerAnim, desired, ref _playerActiveClip, 0.14f);
            }

            if (_targetRing == null) return;
            var showRing = p.Moving && p.TargetX.HasValue && p.TargetZ.HasValue;
            _targetRing.Visible = showRing;
            if (showRing)
            {
                var ty = terrain != null ? terrain.Sample(p.TargetX.Value, p.TargetZ.Value) + 0.12f : y + 0.12f;
                _targetRing.GlobalPosition = new Vector3(p.TargetX.Value, ty, p.TargetZ.Value);
            }
        }

        private int CollectNearestTier0Candidates(GameSimFrame frame)
        {
            if (_maleTemplate == null) return 0;
            var count = 0;
            var fx = frame.FocusX;
            var fz = frame.FocusZ;

            if (frame.Squad != null)
                for (var i = 0; i < frame.Squad.Count; i++)
                {
                    var s = frame.Squad[i];
                    var dSq = DistSq(s.X, s.Z, fx, fz);
                    if (dSq <= Tier0RadiusSq)
                        TryInsertCandidate(ref count, PackKey(RoleSquad, s.Id), RoleSquad, dSq, IsFemaleSex(s.Sex), s.X, s.Y, s.Z, s.Yaw, s.Speed, s.Speed > 2.4f);
                }

            if (frame.Pedestrians != null)
                for (var i = 0; i < frame.Pedestrians.Count; i++)
                {
                    var p = frame.Pedestrians[i];
                    var dSq = DistSq(p.X, p.Z, fx, fz);
                    if (dSq <= Tier0RadiusSq)
                        TryInsertCandidate(ref count, PackKey(RolePed, p.Id), RolePed, dSq, IsFemaleSex(p.Sex), p.X, p.Y, p.Z, p.Yaw, p.Speed, p.Fleeing);
                }

            if (frame.Zombies != null)
                for (var i = 0; i < frame.Zombies.Count; i++)
                {
                    var z = frame.Zombies[i];
                    var dSq = DistSq(z.X, z.Z, fx, fz);
                    if (dSq <= Tier0RadiusSq)
                    {
                        var chasing = string.Equals(z.State, "chasing", StringComparison.OrdinalIgnoreCase);
                        TryInsertCandidate(ref count, PackKey(RoleZombie, z.Id), RoleZombie, dSq, IsFemaleSex(z.Sex), z.X, z.Y, z.Z, z.Yaw, z.Speed, chasing);
                    }
                }

            return count;
        }

        private void TryInsertCandidate(
            ref int count, int key, int role, float distSq, bool isFemale,
            float x, float y, float z, float yaw, float speed, bool fastFlag)
        {
            var slotIdx = count;
            if (count >= MaxTier0Slots)
            {
                var worstIdx = 0;
                var worstDist = _candidates[0].DistSq;
                for (var i = 1; i < MaxTier0Slots; i++)
                {
                    if (_candidates[i].DistSq <= worstDist) continue;
                    worstDist = _candidates[i].DistSq;
                    worstIdx = i;
                }
                if (distSq >= worstDist) return;
                slotIdx = worstIdx;
            }
            else count++;

            _candidates[slotIdx] = new Tier0Candidate
            {
                Key = key, Role = role, DistSq = distSq, IsFemale = isFemale,
                X = x, Y = y, Z = z, Yaw = yaw, Speed = speed, FastFlag = fastFlag
            };
        }

        private void SyncTier0Slots(int candCount, WorldTerrainSampler terrain)
        {
            _tier0ActiveKeys.Clear();
            for (var i = 0; i < _tier0Pool.Count; i++) _tier0Pool[i].UsedThisFrame = false;

            var active = 0;
            for (var c = 0; c < candCount; c++)
            {
                ref readonly var cand = ref _candidates[c];
                var slot = AcquireSlotForCandidate(in cand);
                if (slot == null) continue;

                slot.UsedThisFrame = true;
                slot.AssignedKey = cand.Key;
                ApplyCandidateToSlot(slot, in cand, terrain);
                _tier0ActiveKeys.Add(cand.Key);
                active++;
            }

            for (var i = 0; i < _tier0Pool.Count; i++)
            {
                if (_tier0Pool[i].UsedThisFrame) continue;
                _tier0Pool[i].Root.Visible = false;
                _tier0Pool[i].AssignedKey = -1;
            }
            ActiveTier0Count = active;
        }

        private SkinnedSlot AcquireSlotForCandidate(in Tier0Candidate cand)
        {
            for (var i = 0; i < _tier0Pool.Count; i++)
                if (!_tier0Pool[i].UsedThisFrame && _tier0Pool[i].AssignedKey == cand.Key) return _tier0Pool[i];

            for (var i = 0; i < _tier0Pool.Count; i++)
                if (!_tier0Pool[i].UsedThisFrame && _tier0Pool[i].IsFemale == cand.IsFemale) return _tier0Pool[i];

            if (_tier0Pool.Count < MaxTier0Slots) return CreateTier0Slot(cand.IsFemale);

            for (var i = 0; i < _tier0Pool.Count; i++)
                if (!_tier0Pool[i].UsedThisFrame) return _tier0Pool[i];
            return null;
        }

        private void ApplyCandidateToSlot(SkinnedSlot slot, in Tier0Candidate cand, WorldTerrainSampler terrain)
        {
            var y = terrain != null ? terrain.Sample(cand.X, cand.Z) : cand.Y;
            slot.Root.GlobalPosition = new Vector3(cand.X, y, cand.Z);
            slot.Root.Rotation = new Vector3(0f, -cand.Yaw, 0f);
            slot.Root.Visible = true;

            if (slot.CurrentRole != cand.Role)
            {
                slot.CurrentRole = cand.Role;
                if (slot.BodyMesh != null)
                    slot.BodyMesh.MaterialOverride = cand.Role == RoleZombie ? _zombieBodyMat : (cand.Role == RoleSquad ? _squadBodyMat : null);
                if (slot.BackpackMesh != null) slot.BackpackMesh.Visible = cand.Role == RoleSquad;
            }

            if (slot.Anim != null)
                PlayClipIfExists(slot.Anim, SelectAnimationClip(cand.Role, cand.Speed, cand.FastFlag), ref slot.ActiveClip, 0.16f);
        }

        private static string SelectAnimationClip(int role, float speed, bool fastFlag)
        {
            if (role == RoleZombie) return fastFlag || speed > 2.2f ? "ZombieRun" : (speed > 0.15f ? "ZombieWalk" : "ZombieIdle");
            if (role == RolePed) return fastFlag || speed > 3.2f ? "Sprint" : (speed > 0.15f ? "Walk" : "Idle");
            return fastFlag || speed > 2.4f ? "Jog" : (speed > 0.15f ? "Walk" : "Idle");
        }

        private static void ConfigureLocomotionLoops(AnimationPlayer anim)
        {
            var list = anim.GetAnimationList();
            for (var i = 0; i < list.Length; i++)
            {
                var n = list[i];
                var a = anim.GetAnimation(n);
                if (a != null && (n.Contains("Idle", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Walk", StringComparison.OrdinalIgnoreCase) || n.Contains("Jog", StringComparison.OrdinalIgnoreCase)
                    || n.Contains("Run", StringComparison.OrdinalIgnoreCase) || n.Contains("Sprint", StringComparison.OrdinalIgnoreCase)))
                    a.LoopMode = Animation.LoopModeEnum.Linear;
            }
        }

        private static void PlayClipIfExists(AnimationPlayer anim, string clip, ref string activeClip, float blendSec)
        {
            if (activeClip == clip || string.IsNullOrEmpty(clip)) return;
            if (anim.HasAnimation(clip)) { anim.Play(clip, blendSec); activeClip = clip; return; }
            if (anim.HasAnimation("Idle") && activeClip != "Idle") { anim.Play("Idle", blendSec); activeClip = "Idle"; }
        }

        private static MeshInstance3D CreateMoveTargetRing() => new MeshInstance3D
        {
            Name = "MoveTargetRing", Visible = false,
            Mesh = new CylinderMesh { TopRadius = 0.7f, BottomRadius = 0.7f, Height = 0.08f },
            MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.95f, 0.22f, 0.22f), EmissionEnabled = true, Emission = new Color(0.95f, 0.22f, 0.22f), EmissionEnergyMultiplier = 1.6f }
        };

        private static int PackKey(int role, int id) => (role << 24) | (id & 0x00FFFFFF);
        private static float DistSq(float x1, float z1, float x2, float z2) { var dx = x1 - x2; var dz = z1 - z2; return dx * dx + dz * dz; }
        private static bool IsFemaleSex(string sex) => string.Equals(sex, "female", StringComparison.OrdinalIgnoreCase);
    }
}
