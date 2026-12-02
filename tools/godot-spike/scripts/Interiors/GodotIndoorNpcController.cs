// GodotIndoorNpcController.cs — Wave 4 Lane L-INT1: Living clothed, hair-styled, animated indoor UMA NPCs
// executing typed house/shop/clinic actions (SitIdle, SitTalk, Work, Sleep, Consume, IdleTalk, CrouchIdle).
// Lazy pool (<= 6 rigs, 0 ms startup & 0 draw calls when outside buildings), CastShadow = Off, zero GC ticks.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public readonly record struct ScheduledIndoorNpc(
        GodotResolvedNpcSocket Socket, string PrimaryClip, string FallbackClip, bool IsSupineSleep);

    public readonly record struct IndoorNpcSelfTestResult(
        bool Pass, int DayHouseCount, int NightHouseCount, int DayShopCount, int NightShopCount, bool OutbreakCrouchOk,
        bool OwnedHomeEmptyOk = true);

    public sealed class GodotIndoorNpcController : IDisposable
    {
        public const int MaxIndoorNpcs = 6;
        private const float DayStartHour = 6.5f, DayEndHour = 20.5f, OutbreakAlertThreshold = 0.40f, MattressLiftM = 0.42f;

        private static readonly Color[] SkinTints = { new(0.90f, 0.75f, 0.64f), new(0.86f, 0.69f, 0.56f), new(0.79f, 0.62f, 0.48f), new(0.69f, 0.50f, 0.37f), new(0.51f, 0.35f, 0.25f) };
        private static readonly Color[] HairTints = { new(0.14f, 0.10f, 0.08f), new(0.30f, 0.19f, 0.12f), new(0.54f, 0.42f, 0.25f), new(0.44f, 0.21f, 0.13f), new(0.20f, 0.17f, 0.15f), new(0.38f, 0.36f, 0.34f) };
        private static readonly Color[] CivilianShirtTints = { new(0.24f, 0.33f, 0.45f), new(0.38f, 0.26f, 0.22f), new(0.25f, 0.36f, 0.28f), new(0.46f, 0.39f, 0.28f), new(0.30f, 0.28f, 0.34f), new(0.48f, 0.22f, 0.24f) };
        private static readonly string[][] CivilianOutfits =
        {
            new[] { "G_Chest_Denim_Jacket", "G_Legs_Police_Pants", "G_Feet_Black_Canvas_Shoes" },
            new[] { "G_Chest_Brown_Leather_Jacket", "G_Legs_Camo_Pants", "G_Feet_Black_Canvas_Shoes" }
        };

        private sealed class IndoorNpcSlot
        {
            public Node3D Root; public AnimationPlayer Anim;
            public bool IsFemale, InUse; public string ActiveClip = "";
        }

        private readonly GodotGarmentLibrary _garments = new();
        private readonly List<IndoorNpcSlot> _pool = new(MaxIndoorNpcs);
        private readonly List<ScheduledIndoorNpc> _scheduleBuf = new(MaxIndoorNpcs);
        private readonly List<MeshInstance3D> _meshScratch = new(16);

        private ZomberaMain _host;
        private ZomberaAssetPaths _paths;
        private Node3D _npcRoot, _templatesHost, _maleTemplate, _femaleTemplate;
        private bool _templatesLoaded, _garmentsReady;
        private int _warmupStage, _warmupTickGate, _pendingCursor, _pendingBuildingIdx = -1;
        private int _lastBuildingIdx = -1, _lastScheduleBucket = -1, _lastMaxFloor = -1, _lastOwnedHomeIdx = -1;

        private const int WarmupStageCount = 3 + MaxIndoorNpcs;

        public int ActiveIndoorNpcCount { get; private set; }
        public int PooledRigCount => _pool.Count;
        public bool HasPendingSpawns => _pendingCursor < _scheduleBuf.Count && _pendingBuildingIdx >= 0;
        public bool IsWarmupComplete => _warmupStage >= WarmupStageCount;

        public void Initialize(Node3D parent, ZomberaAssetPaths paths, ZomberaMain host = null)
        {
            if (host != null) _host = host;
            if (parent == null || _npcRoot != null) return;
            _paths = paths;
            _npcRoot = new Node3D { Name = "LivingIndoorNpcs", Visible = false };
            parent.AddChild(_npcRoot);
        }

        // Amortized idle warmup (1 lightweight step per idle frame after boot settle: garments, M/F templates,
        // and all 6 pooled hidden rigs => 0 draw calls outside and < 1 ms cutaway frame-1 NPC activation).
        public void StepFrame()
        {
            if (_npcRoot == null || !GodotObject.IsInstanceValid(_npcRoot)) return;
            if (HasPendingSpawns)
            {
                if (!_templatesLoaded) { ExecuteWarmupStage(_warmupStage < 3 ? _warmupStage++ : 2); return; }
                DrainScheduledSpawns(maxNewRigs: 1);
                return;
            }
            if (_warmupStage >= WarmupStageCount || Engine.GetProcessFrames() < 10) return;
            if ((++_warmupTickGate & 1) != 0) return;
            ExecuteWarmupStage(_warmupStage++);
        }

        public void SyncSockets(
            IReadOnlyList<GodotResolvedNpcSocket> sockets, int buildingIdx, string buildingUse,
            float simHours, float outbreakLevel, int maxFloor = 0)
        {
            var ownedIdx = ResolveOwnedHomeBuildingIndex(_host);
            var bucket = ComputeScheduleBucket(simHours, outbreakLevel);
            if (IsPlayerOwnedHome(_host, buildingIdx) || sockets == null || sockets.Count == 0)
            {
                HideAll();
                _lastBuildingIdx = buildingIdx; _lastMaxFloor = maxFloor; _lastScheduleBucket = bucket; _lastOwnedHomeIdx = ownedIdx;
                return;
            }
            _lastBuildingIdx = buildingIdx; _lastMaxFloor = maxFloor; _lastScheduleBucket = bucket; _lastOwnedHomeIdx = ownedIdx;

            _scheduleBuf.Clear(); _pendingCursor = 0; _pendingBuildingIdx = buildingIdx;
            SelectScheduledSockets(sockets, buildingIdx, buildingUse, simHours, outbreakLevel, maxFloor, _scheduleBuf, ownedIdx);
            if (_scheduleBuf.Count == 0) { HideAll(); return; }

            for (var i = 0; i < _pool.Count; i++) _pool[i].InUse = false;
            ActiveIndoorNpcCount = 0;
            // Zero synchronous GLB load or rig allocation on cutaway frame 1 (guarantees < 15 ms cutaway transition!).
            DrainScheduledSpawns(maxNewRigs: 0);
            for (var i = 0; i < _pool.Count; i++) if (!_pool[i].InUse) DeactivateSlot(_pool[i]);
        }

        private void ExecuteWarmupStage(int stage)
        {
            EnsureTemplatesHost();
            if (stage == 0) { EnsureGarmentsReady(); return; }
            if (stage == 1) { if (_maleTemplate == null) { _maleTemplate = GodotGlbMeshExtractor.LoadScene(_paths?.PlayerGlbPath); if (_maleTemplate != null) _templatesHost.AddChild(_maleTemplate); } return; }
            if (stage == 2) { if (_femaleTemplate == null) { _femaleTemplate = GodotGlbMeshExtractor.LoadScene(_paths?.FemaleGlbPath); if (_femaleTemplate != null) _templatesHost.AddChild(_femaleTemplate); } _templatesLoaded = _maleTemplate != null || _femaleTemplate != null; return; }
            if (_pool.Count < MaxIndoorNpcs && (_maleTemplate != null || _femaleTemplate != null))
                CreateSlot(isFemale: (stage & 1) == 0, seed: stage * 13 + 7);
        }

        private void DrainScheduledSpawns(int maxNewRigs)
        {
            if (!_templatesLoaded)
            {
                if (maxNewRigs <= 0) return; // Never synchronously LoadScene on cutaway frame 1; StepFrame drains it.
                EnsureTemplatesHost(); EnsureGarmentsReady();
                if (_maleTemplate == null) { _maleTemplate = GodotGlbMeshExtractor.LoadScene(_paths?.PlayerGlbPath); if (_maleTemplate != null) _templatesHost.AddChild(_maleTemplate); }
                if (_femaleTemplate == null) { _femaleTemplate = GodotGlbMeshExtractor.LoadScene(_paths?.FemaleGlbPath); if (_femaleTemplate != null) _templatesHost.AddChild(_femaleTemplate); }
                _templatesLoaded = _maleTemplate != null || _femaleTemplate != null;
                if (!_templatesLoaded) { _pendingCursor = _scheduleBuf.Count; return; }
            }
            var created = 0;
            while (_pendingCursor < _scheduleBuf.Count && ActiveIndoorNpcCount < MaxIndoorNpcs)
            {
                var i = _pendingCursor;
                var item = _scheduleBuf[i];
                var isFemale = ResolveFemaleSex(item.Socket.Sex, _pendingBuildingIdx, i);
                var seed = Math.Abs(_pendingBuildingIdx * 31 + i * 17 + (int)item.Socket.SocketType * 7);
                var slot = FindIdlePoolSlot(isFemale);
                if (slot == null)
                {
                    if (_pool.Count >= MaxIndoorNpcs || maxNewRigs <= 0) slot = FindIdlePoolSlot(!isFemale);
                    if (slot == null && _pool.Count < MaxIndoorNpcs && created < maxNewRigs) { slot = CreateSlot(isFemale, seed); created++; }
                    if (slot == null) break; // Defer remaining cold rig creations to next frame (< 15 ms cutaway budget).
                }
                _pendingCursor++;
                slot.InUse = true;
                PlaceAndAnimateSlot(slot, in item, seed);
                ActiveIndoorNpcCount++;
            }
            if (_npcRoot != null && GodotObject.IsInstanceValid(_npcRoot)) _npcRoot.Visible = ActiveIndoorNpcCount > 0;
        }

        private IndoorNpcSlot FindIdlePoolSlot(bool isFemale)
        {
            for (var i = 0; i < _pool.Count; i++) if (!_pool[i].InUse && _pool[i].IsFemale == isFemale) return _pool[i];
            return null;
        }

        private void EnsureTemplatesHost()
        {
            if (_templatesHost != null || _npcRoot == null) return;
            _templatesHost = new Node3D { Name = "_IndoorNpcTemplates", Visible = false, ProcessMode = Node.ProcessModeEnum.Disabled };
            _npcRoot.AddChild(_templatesHost);
        }

        private void EnsureGarmentsReady() { if (_garmentsReady) return; _garmentsReady = true; _garments.Initialize(_paths); }

        public void RefreshScheduleIfChanged(
            IReadOnlyList<GodotResolvedNpcSocket> sockets, int buildingIdx, string buildingUse,
            float simHours, float outbreakLevel, int maxFloor = 0)
        {
            var bucket = ComputeScheduleBucket(simHours, outbreakLevel);
            var ownedIdx = ResolveOwnedHomeBuildingIndex(_host);
            if (buildingIdx == _lastBuildingIdx && bucket == _lastScheduleBucket && maxFloor == _lastMaxFloor && ownedIdx == _lastOwnedHomeIdx) return;
            SyncSockets(sockets, buildingIdx, buildingUse, simHours, outbreakLevel, maxFloor);
        }

        public void HideAll()
        {
            for (var i = 0; i < _pool.Count; i++) DeactivateSlot(_pool[i]);
            ActiveIndoorNpcCount = 0; _lastBuildingIdx = -1; _lastScheduleBucket = -1; _pendingBuildingIdx = -1; _pendingCursor = _scheduleBuf.Count;
            if (_npcRoot != null && GodotObject.IsInstanceValid(_npcRoot)) _npcRoot.Visible = false;
        }

        public void Dispose()
        {
            HideAll(); _pool.Clear(); _scheduleBuf.Clear();
            if (_templatesHost != null && GodotObject.IsInstanceValid(_templatesHost)) _templatesHost.QueueFree();
            if (_npcRoot != null && GodotObject.IsInstanceValid(_npcRoot)) _npcRoot.QueueFree();
            _templatesHost = null; _maleTemplate = null; _femaleTemplate = null; _npcRoot = null; _templatesLoaded = false; _garmentsReady = false; _warmupStage = 0;
        }

        public static int ResolveOwnedHomeBuildingIndex(ZomberaMain host) =>
            host?.GameStartApplier?.ActiveGameStart is { OwnsHome: true, OwnedBuildingIndex: >= 0 } st ? st.OwnedBuildingIndex : -1;

        public static bool IsPlayerOwnedHome(ZomberaMain host, int buildingIdx)
        {
            var ownedIdx = ResolveOwnedHomeBuildingIndex(host);
            if (ownedIdx < 0 || buildingIdx < 0) return false;
            if (ownedIdx == buildingIdx) return true;
            var bldgs = host?.WorldScene?.Buildings;
            return bldgs != null && buildingIdx < bldgs.Count && bldgs[buildingIdx].BuildingIdx == ownedIdx;
        }

        public static void SelectScheduledSockets(
            IReadOnlyList<GodotResolvedNpcSocket> sockets, int buildingIdx, string buildingUse,
            float simHours, float outbreakLevel, int maxFloor, List<ScheduledIndoorNpc> outList, int ownedHomeBuildingIdx = -1)
        {
            outList.Clear();
            if (sockets == null || sockets.Count == 0 || (ownedHomeBuildingIdx >= 0 && buildingIdx == ownedHomeBuildingIdx)) return;

            var hour = ((simHours % 24f) + 24f) % 24f;
            var isDay = hour >= DayStartHour && hour < DayEndHour;
            var outbreakAlert = outbreakLevel >= OutbreakAlertThreshold;
            var isCommercial = IsCommercialUse(buildingUse, sockets);

            // Shops & offices are closed and empty at night (0 clerks at 2 AM).
            if (isCommercial && !isDay) return;

            if (!isCommercial && !isDay)
            {
                SelectNightHouseSockets(sockets, maxFloor, outbreakAlert, outList);
                return;
            }

            var start = sockets.Count > 1 ? Math.Abs(buildingIdx) % sockets.Count : 0;
            for (var n = 0; n < sockets.Count && outList.Count < MaxIndoorNpcs; n++)
            {
                var s = sockets[(start + n) % sockets.Count];
                if (s == null || s.FloorLevel > maxFloor) continue;
                if (s.SocketType == GodotInteriorSocketType.Sleep_Supine) continue; // Never sleep during daytime.

                var (primary, fallback) = ResolveDaytimeClip(s.SocketType, isCommercial, outbreakAlert);
                outList.Add(new ScheduledIndoorNpc(s, primary, fallback, IsSupineSleep: false));
            }
        }

        private static void SelectNightHouseSockets(
            IReadOnlyList<GodotResolvedNpcSocket> sockets, int maxFloor, bool outbreakAlert, List<ScheduledIndoorNpc> outList)
        {
            for (var i = 0; i < sockets.Count && outList.Count < MaxIndoorNpcs; i++)
            {
                var s = sockets[i];
                if (s == null || s.FloorLevel > maxFloor || s.SocketType != GodotInteriorSocketType.Sleep_Supine) continue;
                var clip = outbreakAlert ? "CrouchIdle" : "Sleep";
                outList.Add(new ScheduledIndoorNpc(s, clip, "Idle", IsSupineSleep: !outbreakAlert));
            }

            var tvAdded = 0;
            for (var i = 0; i < sockets.Count && outList.Count < MaxIndoorNpcs && tvAdded < 1; i++)
            {
                var s = sockets[i];
                if (s == null || s.FloorLevel > maxFloor || s.SocketType != GodotInteriorSocketType.Sit_WatchTV) continue;
                var clip = outbreakAlert ? "CrouchIdle" : "SitIdle";
                outList.Add(new ScheduledIndoorNpc(s, clip, "Idle", IsSupineSleep: false));
                tvAdded++;
            }
        }

        private static (string primary, string fallback) ResolveDaytimeClip(
            GodotInteriorSocketType type, bool isCommercial, bool outbreakAlert)
        {
            if (outbreakAlert) return ("CrouchIdle", "Idle");
            return type switch
            {
                GodotInteriorSocketType.BehindCounter_Clerk => ("IdleTalk", "Idle"),
                GodotInteriorSocketType.BehindCounter_Receptionist => ("IdleTalk", "Idle"),
                GodotInteriorSocketType.FrontCounter_Customer => ("IdleTalk", "Idle"),
                GodotInteriorSocketType.Browse_Shelf => ("Idle", "IdleTalk"),
                GodotInteriorSocketType.Waiting_Seated => ("SitIdle", "Idle"),
                GodotInteriorSocketType.Sit_WatchTV => ("SitIdle", "SitTalk"),
                GodotInteriorSocketType.Sit_Eat => ("Consume", "SitTalk"),
                GodotInteriorSocketType.Sit_DeskWork => ("Work", "SitIdle"),
                GodotInteriorSocketType.Kitchen_Fridge => ("Consume", "IdleTalk"),
                GodotInteriorSocketType.Gym_Exercise => ("Exercise", "Idle"),
                GodotInteriorSocketType.Bank_Queue => ("Idle", "IdleTalk"),
                _ => (isCommercial ? "Idle" : "IdleTalk", "Idle")
            };
        }

        private IndoorNpcSlot CreateSlot(bool isFemale, int seed)
        {
            var src = isFemale && _femaleTemplate != null ? _femaleTemplate : (_maleTemplate ?? _femaleTemplate);
            if (src?.Duplicate() is not Node3D model) return null;
            var root = new Node3D { Name = $"IndoorNpc_{_pool.Count}", Visible = false };
            root.AddChild(model); _npcRoot.AddChild(root);
            DressCivilianRig(model, isFemale, seed);
            DisableShadowsRecursive(root);
            var anim = GodotGlbMeshExtractor.FindFirst<AnimationPlayer>(model);
            if (anim != null) anim.Active = false;
            var slot = new IndoorNpcSlot { Root = root, Anim = anim, IsFemale = isFemale };
            _pool.Add(slot);
            return slot;
        }

        private void DressCivilianRig(Node3D model, bool isFemale, int seed)
        {
            var skel = GodotGlbMeshExtractor.FindFirst<Skeleton3D>(model);
            if (skel != null)
            {
                var attached = new List<MeshInstance3D>(6);
                var preset = CivilianOutfits[seed % CivilianOutfits.Length];
                var count = _garments.AttachOutfit(skel, isFemale, preset, attached);
                if (count == 0) AttachFallbackSlotOutfit(skel, isFemale, seed, attached);
                GodotCharacterHairBuilder.EnsureUndershirtAttached(skel, _garments, isFemale, attached);
                TintChestGarments(attached, CivilianShirtTints[seed % CivilianShirtTints.Length]);
                GodotCharacterHairBuilder.AttachHairToSkeleton(skel, isFemale, HairTints[seed % HairTints.Length], out _);
            }

            var hideMask = GodotCharacterHairBuilder.ComputeBodyHideMask(model);
            var skin = SkinTints[seed % SkinTints.Length];
            _meshScratch.Clear();
            GodotGlbMeshExtractor.CollectAll(model, _meshScratch);
            for (var i = 0; i < _meshScratch.Count; i++)
                if (!_meshScratch[i].Name.ToString().StartsWith("G_", StringComparison.OrdinalIgnoreCase))
                    GodotCharacterHairBuilder.ApplyBodySkin(_meshScratch[i], skin, hideMask);
        }

        private void AttachFallbackSlotOutfit(Skeleton3D skel, bool isFemale, int seed, List<MeshInstance3D> attached)
        {
            var chest = _garments.PickSlotMesh(isFemale, "Chest", seed);
            var legs = _garments.PickSlotMesh(isFemale, "Legs", seed);
            var feet = _garments.PickSlotMesh(isFemale, "Feet", seed);
            var names = new List<string>(3);
            if (!string.IsNullOrEmpty(chest)) names.Add(chest);
            if (!string.IsNullOrEmpty(legs)) names.Add(legs);
            if (!string.IsNullOrEmpty(feet)) names.Add(feet);
            if (names.Count > 0) _garments.AttachOutfit(skel, isFemale, names.ToArray(), attached);
        }

        private void PlaceAndAnimateSlot(IndoorNpcSlot slot, in ScheduledIndoorNpc item, int seed)
        {
            var fwd = item.Socket.WorldForward;
            var yaw = fwd.LengthSquared() > 1e-4f ? MathF.Atan2(fwd.X, fwd.Z) : 0f;
            var pos = item.IsSupineSleep ? item.Socket.WorldPosition + Vector3.Up * MattressLiftM : item.Socket.WorldPosition;

            slot.Root.GlobalPosition = pos;
            var played = PlayMatchingClip(slot, item.PrimaryClip, item.FallbackClip, seed);
            var needsFallbackTilt = item.IsSupineSleep && !played.Contains("Sleep", StringComparison.OrdinalIgnoreCase);
            slot.Root.Rotation = new Vector3(needsFallbackTilt ? Mathf.Pi * 0.5f : 0f, yaw, 0f);
            slot.Root.Visible = true;
        }

        private static string PlayMatchingClip(IndoorNpcSlot slot, string primary, string fallback, int seed)
        {
            var anim = slot.Anim;
            if (anim == null) return "";
            var resolved = ResolveClipName(anim, primary) ?? ResolveClipName(anim, fallback) ?? ResolveClipName(anim, "Idle");
            if (string.IsNullOrEmpty(resolved)) return "";

            if (!anim.Active) anim.Active = true;
            var clip = anim.GetAnimation(resolved);
            if (clip != null) clip.LoopMode = Animation.LoopModeEnum.Linear;

            if (!string.Equals(slot.ActiveClip, resolved, StringComparison.Ordinal))
            {
                slot.ActiveClip = resolved;
                anim.Play(resolved, customBlend: 0.15f);
                if (clip != null && clip.Length > 0.25f)
                    anim.Seek((seed % 11) * (clip.Length / 11f), true);
            }
            return resolved;
        }

        private static string ResolveClipName(AnimationPlayer anim, string wanted)
        {
            if (anim == null || string.IsNullOrWhiteSpace(wanted)) return null;
            var list = anim.GetAnimationList();
            for (var i = 0; i < list.Length; i++)
            {
                var name = list[i];
                if (name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) return name;
                var slash = name.LastIndexOf('/');
                if (slash >= 0 && name.AsSpan(slash + 1).Equals(wanted, StringComparison.OrdinalIgnoreCase)) return name;
            }
            return null;
        }

        private static void DeactivateSlot(IndoorNpcSlot slot)
        {
            slot.InUse = false;
            slot.ActiveClip = "";
            if (slot.Root != null && GodotObject.IsInstanceValid(slot.Root)) slot.Root.Visible = false;
            if (slot.Anim != null && GodotObject.IsInstanceValid(slot.Anim) && slot.Anim.Active) slot.Anim.Active = false;
        }

        private void DisableShadowsRecursive(Node node)
        {
            _meshScratch.Clear();
            GodotGlbMeshExtractor.CollectAll(node, _meshScratch);
            for (var i = 0; i < _meshScratch.Count; i++)
                _meshScratch[i].CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
        }

        private static void TintChestGarments(List<MeshInstance3D> attached, Color tint)
        {
            for (var i = 0; i < attached.Count; i++)
            {
                var mi = attached[i];
                if (GodotCharacterHairBuilder.IsUndershirtMesh(mi) || mi?.Mesh == null || mi.Mesh.GetSurfaceCount() == 0) continue;
                if (!mi.Name.ToString().StartsWith("G_Chest", StringComparison.OrdinalIgnoreCase)) continue;
                if ((mi.GetSurfaceOverrideMaterial(0) ?? mi.GetActiveMaterial(0)) is StandardMaterial3D sm)
                {
                    var clone = (StandardMaterial3D)sm.Duplicate();
                    clone.AlbedoColor = Colors.White.Lerp(tint, 0.55f);
                    mi.SetSurfaceOverrideMaterial(0, clone);
                }
            }
        }

        private static bool IsCommercialUse(string use, IReadOnlyList<GodotResolvedNpcSocket> sockets)
        {
            if (!string.IsNullOrWhiteSpace(use))
            {
                if (HasAny(use, "house", "resid", "home", "apt", "cabin")) return false;
                if (HasAny(use, "shop", "store", "retail", "clinic", "office", "commerc", "bakery", "market", "chemist", "cafe", "bank", "hotel")) return true;
            }
            for (var i = 0; i < sockets.Count; i++)
                if (sockets[i]?.SocketType is GodotInteriorSocketType.BehindCounter_Clerk or GodotInteriorSocketType.BehindCounter_Receptionist or GodotInteriorSocketType.Browse_Shelf)
                    return true;
            return false;
        }

        public static float ResolveSimHours(ZomberaMain host) =>
            host?.LastFrame?.SimHours ?? (host != null ? host.GetPerfSnapshot().SimHours : 12.0f);

        public static float ResolveOutbreakLevel(ZomberaMain host)
        {
            var raw = host?.LastFrame?.Outbreak ?? 0f;
            var phase = (host?.LastFrame?.OutbreakPhase ?? "").ToLowerInvariant() switch
            {
                "apocalypse" => 1.0f, "collapse" => 0.80f, "crisis" => 0.55f, "spread" => 0.35f, _ => 0.15f
            };
            return MathF.Max(raw, phase);
        }

        private static bool HasAny(string s, params string[] terms)
        {
            for (var i = 0; i < terms.Length; i++) if (s.Contains(terms[i], StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static bool ResolveFemaleSex(string rawSex, int buildingIdx, int slotIdx) =>
            string.Equals(rawSex, "female", StringComparison.OrdinalIgnoreCase)
            || (!string.Equals(rawSex, "male", StringComparison.OrdinalIgnoreCase) && ((buildingIdx + slotIdx) & 1) == 1);

        private static int ComputeScheduleBucket(float simHours, float outbreakLevel)
        {
            var h = ((simHours % 24f) + 24f) % 24f;
            return ((h >= DayStartHour && h < DayEndHour) ? 1 : 0) | (outbreakLevel >= OutbreakAlertThreshold ? 2 : 0);
        }

        public static IndoorNpcSelfTestResult RunSelfTest()
        {
            var house = new List<GodotResolvedNpcSocket>
            {
                new() { SocketType = GodotInteriorSocketType.Sleep_Supine, Sex = "female", WorldForward = Vector3.Forward },
                new() { SocketType = GodotInteriorSocketType.Sit_WatchTV, Sex = "male", WorldForward = Vector3.Back },
                new() { SocketType = GodotInteriorSocketType.Sit_Eat, Sex = "female", WorldForward = Vector3.Right },
                new() { SocketType = GodotInteriorSocketType.Sit_DeskWork, Sex = "male", WorldForward = Vector3.Left }
            };
            var shop = new List<GodotResolvedNpcSocket>
            {
                new() { SocketType = GodotInteriorSocketType.BehindCounter_Clerk, Sex = "male", WorldForward = Vector3.Back },
                new() { SocketType = GodotInteriorSocketType.Browse_Shelf, Sex = "female", WorldForward = Vector3.Forward },
                new() { SocketType = GodotInteriorSocketType.Waiting_Seated, Sex = "male", WorldForward = Vector3.Right }
            };

            var buf = new List<ScheduledIndoorNpc>(MaxIndoorNpcs);
            SelectScheduledSockets(house, 78, "house", 13f, 0.15f, 0, buf);
            int dHouse = buf.Count;
            bool dHouseOk = dHouse == 3 && !buf.Exists(x => x.Socket.SocketType == GodotInteriorSocketType.Sleep_Supine) && buf.Exists(x => x.PrimaryClip == "SitIdle") && buf.Exists(x => x.PrimaryClip == "Consume");

            SelectScheduledSockets(house, 78, "house", 23f, 0.15f, 0, buf);
            int nHouse = buf.Count;
            bool nHouseOk = nHouse == 2 && buf[0].PrimaryClip == "Sleep" && buf[0].IsSupineSleep && buf[1].PrimaryClip == "SitIdle";

            SelectScheduledSockets(shop, 12, "corner-shop", 13f, 0.15f, 0, buf);
            int dShop = buf.Count;
            bool dShopOk = dShop == 3 && buf.Exists(x => x.PrimaryClip == "IdleTalk") && buf.Exists(x => x.PrimaryClip == "SitIdle");

            SelectScheduledSockets(shop, 12, "corner-shop", 2f, 0.15f, 0, buf);
            int nShop = buf.Count;
            bool nShopOk = nShop == 0;

            SelectScheduledSockets(house, 78, "house", 13f, 0.55f, 0, buf);
            bool crouchOk = buf.Count > 0 && buf.TrueForAll(x => x.PrimaryClip == "CrouchIdle" && !x.IsSupineSleep);

            SelectScheduledSockets(house, 28, "house", 13f, 0.15f, 0, buf, ownedHomeBuildingIdx: 28);
            var ownedDay = buf.Count;
            SelectScheduledSockets(house, 28, "house", 23f, 0.15f, 0, buf, ownedHomeBuildingIdx: 28);
            var ownedNight = buf.Count;
            SelectScheduledSockets(house, 28, "house", 13f, 0.55f, 0, buf, ownedHomeBuildingIdx: 28);
            bool ownedEmptyOk = ownedDay == 0 && ownedNight == 0 && buf.Count == 0;
            return new IndoorNpcSelfTestResult(dHouseOk && nHouseOk && dShopOk && nShopOk && crouchOk && ownedEmptyOk, dHouse, nHouse, dShop, nShop, crouchOk, ownedEmptyOk);
        }
    }
}
