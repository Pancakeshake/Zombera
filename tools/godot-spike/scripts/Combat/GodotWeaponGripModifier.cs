// GodotWeaponGripModifier.cs — Godot 4.7 SkeletonModifier3D procedural finger-curl post-pass
// implementing validated m1-round-51 Pistol trigger-finger & Polearm lead/rear shaft wraps,
// plus flexible BoneAttachment3D weapon GLB mounting across UMA and Mixamo rigs.

using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public enum GripStyle { OneHandBlade = 0, TwoHandBlade = 1, Pistol = 2, Polearm = 3, Rifle = 4, Bow = 5, Shield = 6 }

    /// <summary>
    /// Measured per-GLB local orientation mapping any raw weapon GLB into Zombera's unified
    /// canonical weapon space: Origin = palm grip center, +Y = barrel/shaft forward to muzzle/tip,
    /// +X = top-of-slide/optic rail (firearms), cutting blade edge (melee), or front face (bow/shield).
    /// </summary>
    public readonly struct WeaponAxisCalibration
    {
        public readonly Vector3 RawLongAxis;
        public readonly Vector3 RawEdgeOrUpAxis;
        public readonly Vector3 RawGripOrigin;
        public readonly Vector3 MuzzleOrTipSocket;
        public readonly Vector3 BladeBaseSocket;
        public readonly bool HasMuzzle;
        public readonly bool HasBlade;

        public WeaponAxisCalibration(
            Vector3 rawLongAxis, Vector3 rawEdgeOrUpAxis, Vector3 rawGripOrigin,
            Vector3 muzzleOrTipSocket, Vector3 bladeBaseSocket, bool hasMuzzle, bool hasBlade)
        {
            RawLongAxis = rawLongAxis;
            RawEdgeOrUpAxis = rawEdgeOrUpAxis;
            RawGripOrigin = rawGripOrigin;
            MuzzleOrTipSocket = muzzleOrTipSocket;
            BladeBaseSocket = bladeBaseSocket;
            HasMuzzle = hasMuzzle;
            HasBlade = hasBlade;
        }
    }

    /// <summary>Godot 4.7 <see cref="SkeletonModifier3D"/> applying zero-alloc procedural finger curls.</summary>
    public partial class GodotWeaponGripModifier : SkeletonModifier3D
    {
        private readonly struct FingerCurlSpec
        {
            public readonly string Uma, Mixamo;
            public readonly Vector3 Axis;
            public readonly float A1, A2, A3;

            public FingerCurlSpec(string uma, string mixamo, Vector3 axis, float a1, float a2, float a3)
            {
                Uma = uma; Mixamo = mixamo; Axis = axis.Normalized(); A1 = a1; A2 = a2; A3 = a3;
            }
        }

        private readonly struct ResolvedFingerBone
        {
            public readonly int BoneIdx;
            public readonly Quaternion Delta;
            public ResolvedFingerBone(int boneIdx, Quaternion delta) { BoneIdx = boneIdx; Delta = delta; }
        }

        // Exact m1-round-51 PISTOL_GRIP_SPEC: right index (-2.05, -0.82, 0.12 rad) inside open trigger guard.
        private static readonly FingerCurlSpec[] PistolSpecs =
        {
            new("RightHandFinger01", "RightHandPinky", Vector3.Right, 0.84f, 0.84f, 1.08f),
            new("RightHandFinger02", "RightHandRing", Vector3.Right, 0.12f, 0.08f, 0.06f),
            new("RightHandFinger03", "RightHandMiddle", Vector3.Right, 0.14f, 0.08f, 0.06f),
            new("RightHandFinger04", "RightHandIndex", Vector3.Right, -2.05f, -0.82f, 0.12f),
            new("RightHandFinger05", "RightHandThumb", Vector3.Left, 0.48f, 0.56f, 0.42f)
        };

        // Exact m1-round-51 POLE_REAR_CURL_SPEC (right) + POLE_LEAD_CURL_SPEC (left) 2.4 cm shaft wraps.
        private static readonly FingerCurlSpec[] PolearmSpecs =
        {
            new("RightHandFinger01", "RightHandPinky", Vector3.Right, 0.48f, 1.14f, 1.14f),
            new("RightHandFinger02", "RightHandRing", Vector3.Right, 0.28f, 0.72f, 0.72f),
            new("RightHandFinger03", "RightHandMiddle", Vector3.Right, 0.16f, 0.55f, 0.55f),
            new("RightHandFinger04", "RightHandIndex", Vector3.Right, 0.32f, 0.55f, 0.48f),
            new("RightHandFinger05", "RightHandThumb", Vector3.Left, 0.48f, 0.62f, 0.48f),
            new("LeftHandFinger01", "LeftHandPinky", Vector3.Right, 0.50f, 1.22f, 1.22f),
            new("LeftHandFinger02", "LeftHandRing", Vector3.Right, 0.16f, 0.22f, 0.22f),
            new("LeftHandFinger03", "LeftHandMiddle", Vector3.Right, 0.14f, 0.34f, 0.34f),
            new("LeftHandFinger04", "LeftHandIndex", Vector3.Right, 0.54f, 1.28f, 1.20f),
            new("LeftHandFinger05", "LeftHandThumb", Vector3.Left, 0.46f, 0.56f, 0.46f)
        };

        // Exact m1-round-51 RIFLE_FIRE_SPEC (right) + SUPPORT_CRADLE_SPEC (left).
        private static readonly FingerCurlSpec[] RifleSpecs =
        {
            new("RightHandFinger01", "RightHandPinky", new Vector3(0.35f, 0f, 0.94f), 0.55f, 0.75f, 0.60f),
            new("RightHandFinger02", "RightHandRing", new Vector3(0.35f, 0f, 0.94f), 0.58f, 0.78f, 0.62f),
            new("RightHandFinger03", "RightHandMiddle", new Vector3(0.35f, 0f, 0.94f), 0.62f, 0.82f, 0.65f),
            new("RightHandFinger04", "RightHandIndex", new Vector3(0.35f, 0f, 0.94f), 0.72f, 0.88f, 0.70f),
            new("RightHandFinger05", "RightHandThumb", Vector3.Left, 0.42f, 0.52f, 0.45f),
            new("LeftHandFinger01", "LeftHandPinky", Vector3.Right, -0.26f, -0.36f, -0.28f),
            new("LeftHandFinger02", "LeftHandRing", Vector3.Right, -0.30f, -0.40f, -0.30f),
            new("LeftHandFinger03", "LeftHandMiddle", Vector3.Right, -0.34f, -0.44f, -0.34f),
            new("LeftHandFinger04", "LeftHandIndex", Vector3.Right, -0.30f, -0.40f, -0.30f),
            new("LeftHandFinger05", "LeftHandThumb", Vector3.Left, 0.52f, 0.38f, 0.28f)
        };

        private static readonly FingerCurlSpec[] OneHandBladeSpecs =
        {
            new("RightHandFinger01", "RightHandPinky", Vector3.Right, 0.78f, 1.05f, 0.92f),
            new("RightHandFinger02", "RightHandRing", Vector3.Right, 0.80f, 1.08f, 0.94f),
            new("RightHandFinger03", "RightHandMiddle", Vector3.Right, 0.82f, 1.10f, 0.95f),
            new("RightHandFinger04", "RightHandIndex", Vector3.Right, 0.74f, 1.02f, 0.88f),
            new("RightHandFinger05", "RightHandThumb", Vector3.Left, 0.46f, 0.54f, 0.40f)
        };

        private static readonly FingerCurlSpec[] TwoHandBladeSpecs =
        {
            new("RightHandFinger01", "RightHandPinky", Vector3.Right, 0.78f, 1.05f, 0.92f),
            new("RightHandFinger02", "RightHandRing", Vector3.Right, 0.80f, 1.08f, 0.94f),
            new("RightHandFinger03", "RightHandMiddle", Vector3.Right, 0.82f, 1.10f, 0.95f),
            new("RightHandFinger04", "RightHandIndex", Vector3.Right, 0.74f, 1.02f, 0.88f),
            new("RightHandFinger05", "RightHandThumb", Vector3.Left, 0.46f, 0.54f, 0.40f),
            new("LeftHandFinger01", "LeftHandPinky", Vector3.Right, 0.76f, 1.04f, 0.90f),
            new("LeftHandFinger02", "LeftHandRing", Vector3.Right, 0.78f, 1.06f, 0.92f),
            new("LeftHandFinger03", "LeftHandMiddle", Vector3.Right, 0.80f, 1.08f, 0.94f),
            new("LeftHandFinger04", "LeftHandIndex", Vector3.Right, 0.74f, 1.02f, 0.88f),
            new("LeftHandFinger05", "LeftHandThumb", Vector3.Left, 0.44f, 0.52f, 0.40f)
        };

        private static readonly FingerCurlSpec[] BowSpecs =
        {
            new("LeftHandFinger01", "LeftHandPinky", Vector3.Right, 0.72f, 0.96f, 0.82f),
            new("LeftHandFinger02", "LeftHandRing", Vector3.Right, 0.74f, 0.98f, 0.84f),
            new("LeftHandFinger03", "LeftHandMiddle", Vector3.Right, 0.76f, 1.00f, 0.86f),
            new("LeftHandFinger04", "LeftHandIndex", Vector3.Right, 0.68f, 0.92f, 0.78f),
            new("LeftHandFinger05", "LeftHandThumb", Vector3.Left, 0.40f, 0.48f, 0.36f),
            new("RightHandFinger02", "RightHandRing", Vector3.Right, 0.55f, 0.95f, 0.85f),
            new("RightHandFinger03", "RightHandMiddle", Vector3.Right, 0.58f, 0.98f, 0.88f),
            new("RightHandFinger04", "RightHandIndex", Vector3.Right, 0.52f, 0.92f, 0.82f)
        };

        private static readonly FingerCurlSpec[] ShieldSpecs =
        {
            new("LeftHandFinger01", "LeftHandPinky", Vector3.Right, 0.78f, 1.05f, 0.90f),
            new("LeftHandFinger02", "LeftHandRing", Vector3.Right, 0.80f, 1.08f, 0.92f),
            new("LeftHandFinger03", "LeftHandMiddle", Vector3.Right, 0.82f, 1.10f, 0.94f),
            new("LeftHandFinger04", "LeftHandIndex", Vector3.Right, 0.74f, 1.02f, 0.88f),
            new("LeftHandFinger05", "LeftHandThumb", Vector3.Left, 0.44f, 0.52f, 0.38f)
        };

        private static readonly string[] RightHandBoneAliases =
            { "RightHand", "mixamorig:RightHand", "mixamorig_RightHand", "Hand_R", "hand_r", "Bip01_R_Hand" };
        private static readonly string[] LeftHandBoneAliases =
            { "LeftHand", "mixamorig:LeftHand", "mixamorig_LeftHand", "Hand_L", "hand_l", "Bip01_L_Hand" };

        private GripStyle _style = GripStyle.OneHandBlade;
        private ResolvedFingerBone[] _resolvedBones = Array.Empty<ResolvedFingerBone>();
        private bool _cacheDirty = true;

        public GripStyle Style
        {
            get => _style;
            set { if (_style == value) return; _style = value; _cacheDirty = true; }
        }

        public override void _SkeletonChanged(Skeleton3D oldSkeleton, Skeleton3D newSkeleton) => _cacheDirty = true;

        public override void _ProcessModificationWithDelta(double delta)
        {
            var skel = GetSkeleton();
            if (skel == null) return;
            if (_cacheDirty) RebuildBoneCache(skel);

            var w = Mathf.Clamp(Influence, 0f, 1f);
            if (w <= 0.001f || _resolvedBones.Length == 0) return;

            for (var i = 0; i < _resolvedBones.Length; i++)
            {
                var entry = _resolvedBones[i];
                var cur = skel.GetBonePoseRotation(entry.BoneIdx);
                var qDelta = w >= 0.999f ? entry.Delta : Quaternion.Identity.Slerp(entry.Delta, w);
                skel.SetBonePoseRotation(entry.BoneIdx, (cur * qDelta).Normalized());
            }
        }

        public static BoneAttachment3D AttachWeaponToSkeleton(
            Skeleton3D skel, string weaponGlbPath, GripStyle style, Vector3? gripOffset = null, Vector3? gripDir = null)
        {
            if (skel == null) return null;
            var isOffhand = style == GripStyle.Shield || style == GripStyle.Bow;
            var handIdx = isOffhand ? FindLeftHandBone(skel) : FindRightHandBone(skel);
            if (handIdx < 0) return null;

            var attach = FindOrCreateAttachment(skel, handIdx, isOffhand);
            ClearChildren(attach);
            var invScale = ComputeArmatureInverseScale(skel);
            var metric = new Node3D { Name = "WeaponMetricScaleRoot", Scale = new Vector3(invScale, invScale, invScale) };
            attach.AddChild(metric);

            var weaponId = !string.IsNullOrEmpty(weaponGlbPath) ? Path.GetFileNameWithoutExtension(weaponGlbPath) : "";
            var calibrated = !string.IsNullOrEmpty(weaponId)
                ? GodotOrchWeaponCatalog.ComputeHandGripTransform(weaponId)
                : GodotOrchWeaponCatalog.ComputeHandGripTransformForStyle(style);
            var holder = new Node3D { Name = "WeaponGripHolder", Transform = calibrated };
            if (gripOffset.HasValue && string.IsNullOrEmpty(weaponId)) holder.Position = gripOffset.Value;
            if (gripDir.HasValue && gripDir.Value.LengthSquared() > 0.01f && string.IsNullOrEmpty(weaponId))
                holder.Basis = BuildRightHandGripBasis(gripDir.Value.Normalized(), Vector3.Up);
            holder.AddChild(LoadWeaponGlbOrFallback(weaponGlbPath, weaponId, style));
            AttachGripSockets(holder, weaponId, style);
            metric.AddChild(holder);

            var mod = FindOrCreateModifier(skel);
            mod.Style = style;
            mod.Influence = 1f;
            mod.Active = true;
            return attach;
        }

        /// <summary>
        /// Builds a proper right-handed rotation (det=+1) mapping raw GLB axes
        /// (rawLongAxis -> canonical +Y, rawEdgeOrUpAxis -> canonical +X) into unified canonical weapon space.
        /// </summary>
        public static Basis BuildRawToCanonicalBasis(Vector3 rawLongAxis, Vector3 rawEdgeOrUpAxis)
        {
            var yRaw = rawLongAxis.LengthSquared() > 1e-6f ? rawLongAxis.Normalized() : Vector3.Up;
            var h = rawEdgeOrUpAxis.LengthSquared() > 1e-6f ? rawEdgeOrUpAxis.Normalized() : Vector3.Right;
            if (MathF.Abs(yRaw.Dot(h)) > 0.96f) h = MathF.Abs(yRaw.X) < 0.9f ? Vector3.Right : Vector3.Forward;
            var zRaw = h.Cross(yRaw).Normalized();
            var xRaw = yRaw.Cross(zRaw).Normalized();
            return new Basis(xRaw, yRaw, zRaw).Transposed();
        }

        /// <summary>
        /// Wraps a raw loaded GLB scene inside a canonical-space Node3D whose child carries the exact
        /// per-weapon axis normalization, metric scale, and grip-origin offset, plus exact Marker3D sockets.
        /// </summary>
        public static Node3D WrapCanonicalWeapon(Node3D rawScene, string wrapperName, WeaponAxisCalibration cal, float uniformScale = 1f)
        {
            var wrapper = new Node3D { Name = wrapperName };
            if (rawScene != null)
            {
                var rot = BuildRawToCanonicalBasis(cal.RawLongAxis, cal.RawEdgeOrUpAxis);
                var s = uniformScale > 1e-4f ? uniformScale : 1f;
                var basis = rot * Basis.FromScale(new Vector3(s, s, s));
                rawScene.Transform = new Transform3D(basis, -(basis * cal.RawGripOrigin));
                wrapper.AddChild(rawScene);
            }
            AttachCalibratedSockets(wrapper, cal);
            return wrapper;
        }

        public static void AttachCalibratedSockets(Node3D root, WeaponAxisCalibration cal)
        {
            if (root == null) return;
            if (cal.HasMuzzle && root.GetNodeOrNull<Marker3D>("MuzzleSocket") is null)
                root.AddChild(new Marker3D { Name = "MuzzleSocket", Position = cal.MuzzleOrTipSocket });
            if (cal.HasBlade)
            {
                if (root.GetNodeOrNull<Marker3D>("BladeBaseSocket") is null)
                    root.AddChild(new Marker3D { Name = "BladeBaseSocket", Position = cal.BladeBaseSocket });
                if (root.GetNodeOrNull<Marker3D>("BladeTipSocket") is null)
                    root.AddChild(new Marker3D { Name = "BladeTipSocket", Position = cal.MuzzleOrTipSocket });
            }
        }

        public static int FindRightHandBone(Skeleton3D skel) => FindHandBone(skel, RightHandBoneAliases, "RightHand");

        public static int FindLeftHandBone(Skeleton3D skel) => FindHandBone(skel, LeftHandBoneAliases, "LeftHand");

        public static float ComputeArmatureInverseScale(Skeleton3D skel, Node stopAt = null)
        {
            var acc = 1f;
            for (Node cur = skel; cur != null && cur != stopAt; cur = cur.GetParent())
                if (cur is Node3D n3) acc *= MathF.Max(1e-4f, MathF.Abs(n3.Scale.Y));
            return acc < 0.5f ? (1f / acc) : 1f;
        }

        /// <summary>Builds a right-handed orthonormal Basis (det=+1) aligning weapon +Y along shaftDir and +X blade plane toward edgeHint.</summary>
        public static Basis BuildRightHandGripBasis(Vector3 shaftDir, Vector3 edgeHint)
        {
            var y = shaftDir.LengthSquared() > 1e-6f ? shaftDir.Normalized() : Vector3.Up;
            var h = edgeHint.LengthSquared() > 1e-6f ? edgeHint.Normalized() : Vector3.Up;
            if (MathF.Abs(y.Dot(h)) > 0.96f) h = MathF.Abs(y.X) < 0.9f ? Vector3.Right : Vector3.Forward;
            var z = h.Cross(y).Normalized();
            var x = y.Cross(z).Normalized();
            return new Basis(x, y, z);
        }

        private static int FindHandBone(Skeleton3D skel, string[] aliases, string fallbackToken)
        {
            if (skel == null) return -1;
            for (var i = 0; i < aliases.Length; i++)
            {
                var idx = skel.FindBone(aliases[i]);
                if (idx >= 0) return idx;
            }
            for (var i = 0; i < skel.GetBoneCount(); i++)
            {
                var name = skel.GetBoneName(i);
                if (name.Contains(fallbackToken, StringComparison.OrdinalIgnoreCase) && !name.Contains("Finger", StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private void RebuildBoneCache(Skeleton3D skel)
        {
            _cacheDirty = false;
            var specs = SelectSpecs(_style);
            var list = new List<ResolvedFingerBone>(specs.Length * 3);
            for (var i = 0; i < specs.Length; i++)
            {
                var s = specs[i];
                TryAddFingerJoint(skel, list, s.Uma, s.Mixamo, 1, s.Axis, s.A1);
                TryAddFingerJoint(skel, list, s.Uma, s.Mixamo, 2, s.Axis, s.A2);
                TryAddFingerJoint(skel, list, s.Uma, s.Mixamo, 3, s.Axis, s.A3);
            }
            _resolvedBones = list.ToArray();
        }

        private static void TryAddFingerJoint(Skeleton3D skel, List<ResolvedFingerBone> list, string uma, string mixamo, int j, Vector3 axis, float rad)
        {
            var idx = skel.FindBone($"{uma}_0{j}");
            if (idx < 0) idx = skel.FindBone($"{mixamo}{j}");
            if (idx < 0) idx = skel.FindBone($"mixamorig:{mixamo}{j}");
            if (idx >= 0) list.Add(new ResolvedFingerBone(idx, new Quaternion(axis, rad)));
        }

        private static FingerCurlSpec[] SelectSpecs(GripStyle style) => style switch
        {
            GripStyle.Pistol => PistolSpecs, GripStyle.Polearm => PolearmSpecs, GripStyle.Rifle => RifleSpecs,
            GripStyle.TwoHandBlade => TwoHandBladeSpecs, GripStyle.Bow => BowSpecs, GripStyle.Shield => ShieldSpecs, _ => OneHandBladeSpecs
        };

        private static BoneAttachment3D FindOrCreateAttachment(Skeleton3D skel, int handIdx, bool isOffhand = false)
        {
            var name = isOffhand ? "ZomberaLeftHandWeapon" : "ZomberaRightHandWeapon";
            if (skel.GetNodeOrNull<BoneAttachment3D>(name) is { } existing) { existing.BoneIdx = handIdx; return existing; }
            var created = new BoneAttachment3D { Name = name, BoneIdx = handIdx };
            skel.AddChild(created);
            return created;
        }

        private static GodotWeaponGripModifier FindOrCreateModifier(Skeleton3D skel)
        {
            const string name = "ZomberaWeaponGripModifier";
            if (skel.GetNodeOrNull<GodotWeaponGripModifier>(name) is { } existing) return existing;
            var created = new GodotWeaponGripModifier { Name = name, Active = true, Influence = 1f };
            skel.AddChild(created);
            return created;
        }

        /// <summary>Weapon-local socket offsets in canonical weapon space (+Y forward/shaft,
        /// +X slide-up/blade-edge). Calibrated against actual measured GLB vertex bounds.</summary>
        public static (string Name, Vector3 Offset)[] GripSocketOffsets(GripStyle style) => style switch
        {
            GripStyle.Pistol => new[] { ("MuzzleSocket", new Vector3(0.090f, 0.218f, 0f)) },
            GripStyle.Rifle => new[] { ("MuzzleSocket", new Vector3(0.080f, 0.733f, 0f)) },
            GripStyle.Bow => new[] { ("MuzzleSocket", new Vector3(0.040f, 0.060f, 0f)) },
            GripStyle.Polearm => new[]
            {
                ("BladeBaseSocket", new Vector3(0f, 0.830f, 0f)),
                ("BladeTipSocket", new Vector3(0f, 1.198f, 0f)),
            },
            GripStyle.TwoHandBlade => new[]
            {
                ("BladeBaseSocket", new Vector3(0f, 0.383f, 0f)),
                ("BladeTipSocket", new Vector3(0.165f, 0.651f, 0f)),
            },
            GripStyle.OneHandBlade => new[]
            {
                ("BladeBaseSocket", new Vector3(0f, 0.153f, 0f)),
                ("BladeTipSocket", new Vector3(0f, 0.791f, 0f)),
            },
            _ => Array.Empty<(string, Vector3)>(),
        };

        private static void AttachGripSockets(Node3D holder, string weaponId, GripStyle style)
        {
            if (!string.IsNullOrEmpty(weaponId) && GodotOrchWeaponCatalog.TryGetCalibration(weaponId, out var cal))
            {
                AttachCalibratedSockets(holder, cal);
                return;
            }
            foreach (var (name, offset) in GripSocketOffsets(style))
            {
                if (holder.GetNodeOrNull<Marker3D>(name) is not null) continue;
                holder.AddChild(new Marker3D { Name = name, Position = offset });
            }
        }

        private static Node3D LoadWeaponGlbOrFallback(string path, string weaponId, GripStyle style)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var doc = new GltfDocument();
                var state = new GltfState();
                if (doc.AppendFromFile(path, state) == Error.Ok && doc.GenerateScene(state) is Node3D loaded)
                {
                    var key = string.IsNullOrEmpty(weaponId) ? Path.GetFileNameWithoutExtension(path) : weaponId;
                    GodotOrchWeaponCatalog.ApplyWeaponPbrMaterials(loaded, key);
                    if (GodotOrchWeaponCatalog.TryGetCalibration(key, out var cal))
                        return WrapCanonicalWeapon(loaded, $"CanonWpn_{key}", cal, 1f);
                    return loaded;
                }
            }
            var len = style == GripStyle.Polearm ? 1.55f : (style == GripStyle.Pistol ? 0.26f : 0.90f);
            return new MeshInstance3D
            {
                Name = "FallbackWeaponMesh", Mesh = new BoxMesh { Size = new Vector3(0.04f, len, 0.05f) },
                Position = new Vector3(0f, len * 0.5f, 0f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.28f, 0.31f, 0.36f), Metallic = 0.78f, Roughness = 0.34f }
            };
        }

        private static void ClearChildren(Node node)
        {
            for (var i = node.GetChildCount() - 1; i >= 0; i--) { var ch = node.GetChild(i); node.RemoveChild(ch); ch.QueueFree(); }
        }
    }
}
