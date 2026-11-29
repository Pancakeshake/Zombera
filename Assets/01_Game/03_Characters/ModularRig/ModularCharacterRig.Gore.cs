// ModularCharacterRig.Gore.cs
// Frame-0 5-zone dismemberment (Head, LeftArm, RightArm, LeftLeg, RightLeg), gore stump caps,
// garment sleeve/trouser sever clipping, severed limb spawning, and VfxQualityState.GoreLevel gating.

using System;
using UnityEngine;
using Zombera.Vfx;

namespace Zombera.Characters.Modular
{
    public sealed partial class ModularCharacterRig
    {
        private DismemberZone _severedZones = DismemberZone.None;

        public DismemberZone SeveredZones => _severedZones;
        public bool IsDecapitated => (_severedZones & DismemberZone.Head) != 0;

        /// <summary>Raised synchronously when a zone is severed (e.g. for weapon drop or instant kill).</summary>
        public event Action<DismemberZone> ZoneSevered;

        public bool IsZoneSevered(DismemberZone zone)
        {
            return zone != DismemberZone.None && (_severedZones & zone) == zone;
        }

        /// <summary>
        ///     Severs a single anatomical zone synchronously on the hit frame.
        ///     Returns false if already severed, invalid, or suppressed by <see cref="VfxQualityState.GoreLevel"/>.
        /// </summary>
        public bool TrySever(DismemberZone zone, Vector3 impulse, bool bypassGoreSetting = false)
        {
            EnsureInitialized();
            if (!IsSingleZone(zone)) return false;
            if ((_severedZones & zone) != 0) return false;
            if (!bypassGoreSetting && VfxQualityState.GoreLevel <= 0) return false;

            _severedZones |= zone;

            var bodyPart = GetBodyPartRenderer(zone);
            if (bodyPart != null) bodyPart.enabled = false;

            var stump = GetStumpRenderer(zone);
            if (stump != null) stump.enabled = true;

            SpawnSeveredLimb(zone, impulse);
            SpawnSeverBloodBurst(zone);

            // Bump local blood level slightly on sever for visceral feedback
            if (_bloodAmount < 0.45f)
                _bloodAmount = 0.45f;

            PushBodyShaderProperties();
            UpdateAllGarmentsVisibilityAndProps();
            RecomputeBodyHideMask();

            ZoneSevered?.Invoke(zone);
            return true;
        }

        /// <summary>Restores all 5 zones, hides stumps, and clears garment sever masks (for pooling & dojo).</summary>
        public void ResetGore()
        {
            EnsureInitialized();
            _severedZones = DismemberZone.None;

            for (var i = 0; i < _allBodyParts.Count; i++)
                _allBodyParts[i].enabled = true;

            SetAllStumpsVisible(false);
            PushBodyShaderProperties();
            UpdateAllGarmentsVisibilityAndProps();
            RecomputeBodyHideMask();
        }

        private void SpawnSeveredLimb(DismemberZone zone, Vector3 impulse)
        {
            if (!Application.isPlaying) return;

            var prefab = GetSeveredLimbPrefab(zone);
            if (prefab == null) return;

            var mount = ResolveSeverMountTransform(zone);
            var spawned = Instantiate(prefab, mount.position, mount.rotation);
            spawned.transform.localScale = transform.localScale;

            var limb = spawned.GetComponent<SeveredLimbBehaviour>();
            if (limb == null) limb = spawned.AddComponent<SeveredLimbBehaviour>();

            if (zone == DismemberZone.Head)
                AttachHeadwearClones(limb.AccessoryMount, mount);

            limb.SetRendererPropertyBlock(_bodyPropBlock);
            limb.Launch(impulse);
        }

        private void AttachHeadwearClones(Transform mountTarget, Transform sourceMount)
        {
            if (mountTarget == null || sourceMount == null) return;

            foreach (var kv in _equippedBySlot)
            {
                var inst = kv.Value;
                if (inst.Definition == null || !inst.Definition.AttachToSeveredHead) continue;

                for (var i = 0; i < inst.Renderers.Count; i++)
                {
                    var smr = inst.Renderers[i];
                    if (smr == null || smr.sharedMesh == null) continue;

                    var baked = new Mesh();
                    smr.BakeMesh(baked, true);

                    var clone = new GameObject($"SeveredAccessory_{smr.name}");
                    clone.transform.SetPositionAndRotation(smr.transform.position, smr.transform.rotation);
                    clone.transform.SetParent(mountTarget, true);

                    var mf = clone.AddComponent<MeshFilter>();
                    mf.sharedMesh = baked;
                    var mr = clone.AddComponent<MeshRenderer>();
                    mr.sharedMaterials = smr.sharedMaterials;
                }
            }
        }

        private void SpawnSeverBloodBurst(DismemberZone zone)
        {
            if (!Application.isPlaying || _severBloodBurstPrefab == null) return;

            var mount = ResolveSeverMountTransform(zone);
            var fx = Instantiate(_severBloodBurstPrefab, mount.position, mount.rotation);
            Destroy(fx, 4f);
        }

        private Transform ResolveSeverMountTransform(DismemberZone zone)
        {
            var boneName = ModularRigRules.GetMountBoneName(zone);
            if (TryGetBone(boneName, out var bone)) return bone;
            return _skeletonRoot != null ? _skeletonRoot : transform;
        }

        private SkinnedMeshRenderer GetBodyPartRenderer(DismemberZone zone)
        {
            return zone switch
            {
                DismemberZone.Head => _bodyHead,
                DismemberZone.LeftArm => _bodyLeftArm,
                DismemberZone.RightArm => _bodyRightArm,
                DismemberZone.LeftLeg => _bodyLeftLeg,
                DismemberZone.RightLeg => _bodyRightLeg,
                _ => null
            };
        }

        private SkinnedMeshRenderer GetStumpRenderer(DismemberZone zone)
        {
            return zone switch
            {
                DismemberZone.Head => _stumpHead,
                DismemberZone.LeftArm => _stumpLeftArm,
                DismemberZone.RightArm => _stumpRightArm,
                DismemberZone.LeftLeg => _stumpLeftLeg,
                DismemberZone.RightLeg => _stumpRightLeg,
                _ => null
            };
        }

        private GameObject GetSeveredLimbPrefab(DismemberZone zone)
        {
            return zone switch
            {
                DismemberZone.Head => _severedHeadPrefab,
                DismemberZone.LeftArm => _severedLeftArmPrefab,
                DismemberZone.RightArm => _severedRightArmPrefab,
                DismemberZone.LeftLeg => _severedLeftLegPrefab,
                DismemberZone.RightLeg => _severedRightLegPrefab,
                _ => null
            };
        }

        private static bool IsSingleZone(DismemberZone zone)
        {
            var bits = (byte)zone;
            return bits != 0 && (bits & (bits - 1)) == 0 && (zone & DismemberZone.All) == zone;
        }
    }
}

