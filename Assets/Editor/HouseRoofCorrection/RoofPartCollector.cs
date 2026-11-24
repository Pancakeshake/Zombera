#if UNITY_EDITOR
// Live hierarchy to RoofPart adapter: the BuildWriter mapping over outermost kit-prefab instances.
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using LayoutKitPlacement = Zombera.Editor.ModularSingleLevelHouseGeneratorTool.LayoutKitPlacement;

namespace Zombera.Editor
{
    internal static class RoofPartCollector
    {
        // shortcut: cached for the editor session; reload the domain after editing kit meshes.
        private static readonly Dictionary<string, PrefabBox> _boxes =
            new Dictionary<string, PrefabBox>(StringComparer.Ordinal);
        private static readonly double[] _one = { 1.0, 1.0, 1.0 };

        public static List<RoofPart> Collect(GameObject root, IReadOnlyList<LayoutKitPlacement> shell,
            out List<Transform> transforms)
        {
            var instances = new List<Transform>();
            CollectInstances(root.transform, instances);
            var paths = new List<string>(instances.Count);
            foreach (var instance in instances)
                paths.Add(PathOf(instance, root.transform));
            RoofPartTemplateMath.AssignIds(paths);

            var byId = new Dictionary<string, Transform>(StringComparer.Ordinal);
            var parts = new List<RoofPart>(instances.Count);
            for (var i = 0; i < instances.Count; i++)
            {
                var instance = instances[i];
                var key = PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(instance.gameObject);
                parts.Add(BuildPart(instance, paths[i], key, PlacementOf(instance, shell)));
                byId[paths[i]] = instance;
            }

            RoofPartTemplateMath.SortByIdOrdinal(parts);
            transforms = new List<Transform>(parts.Count);
            foreach (var part in parts)
                transforms.Add(byId[part.Id]);
            return parts;
        }

        private static void CollectInstances(Transform root, List<Transform> instances)
        {
            foreach (var transform in root.GetComponentsInChildren<Transform>(true))
            {
                if (transform == root) continue;
                var go = transform.gameObject;
                if (PrefabUtility.GetOutermostPrefabInstanceRoot(go) != go) continue;
                if (string.IsNullOrEmpty(PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(go))) continue;
                instances.Add(transform);
            }
        }

        private static LayoutKitPlacement PlacementOf(Transform instance, IReadOnlyList<LayoutKitPlacement> shell)
        {
            if (shell == null) return null;
            foreach (var placement in shell)
                if (placement.Name == instance.name)
                    return placement;
            return null;
        }

        private static RoofPart BuildPart(Transform instance, string id, string key,
            LayoutKitPlacement placement)
        {
            var entry = Entry(key);
            var localScale = instance.localScale;
            var scale = new[] { (double)localScale.x, (double)localScale.y, (double)localScale.z };
            var position = instance.position;
            var rotation = instance.rotation;
            var pos = new[] { (double)position.x, (double)position.y, (double)position.z };
            var rot = new[]
            {
                (double)rotation.x, (double)rotation.y, (double)rotation.z, (double)rotation.w
            };
            var hasBox = BoxOf(placement, entry, scale, out var size, out var pivot);
            return new RoofPart
            {
                Id = id,
                Key = key,
                Family = RoofPartTemplateMath.FamilyOf(instance.name, key),
                Box = new RoofBox { Size = size, Pivot = pivot },
                Scale = scale,
                Pos = pos,
                Rot = rot,
                Bounds = hasBox
                    ? RoofPartTemplateMath.BoxBounds(size, pivot, _one, pos, rot)
                    : WorldBounds(instance.gameObject),
                Profile = ProfileOf(placement),
                Clip = ClipOf(placement, entry),
                Roof = RoofOf(placement)
            };
        }

        private static bool BoxOf(LayoutKitPlacement placement, PrefabBox entry, double[] scale,
            out double[] size, out double[] pivot)
        {
            if (placement != null && placement.HasBox)
            {
                size = Vector(placement.BoxSize);
                pivot = Vector(placement.BoxPivot);
                return true;
            }

            if (entry != null)
            {
                size = ScaleAbs(entry.Size, scale);
                pivot = Scale(entry.Pivot, scale);
                return true;
            }

            size = new double[3];
            pivot = new double[3];
            return false;
        }

        private static List<double[]> ProfileOf(LayoutKitPlacement placement)
        {
            if (placement == null || placement.Profile == null) return null;
            var profile = new List<double[]>(placement.Profile.Count);
            foreach (var point in placement.Profile)
                profile.Add(new[] { (double)point.x, (double)point.y });
            return profile;
        }

        private static List<double[]> ClipOf(LayoutKitPlacement placement, PrefabBox entry)
        {
            if (placement != null && placement.Clip != null)
            {
                var clip = new List<double[]>(placement.Clip.Count);
                foreach (var point in placement.Clip)
                    clip.Add(new[] { (double)point.x, (double)point.y });
                return clip;
            }

            return entry == null ? null : entry.Clip;
        }

        private static RoofInfo RoofOf(LayoutKitPlacement placement)
        {
            if (placement == null || !placement.HasRoof) return null;
            return new RoofInfo
            {
                Pitch = new[] { (double)placement.PitchRise, (double)placement.PitchRun },
                LowEdge = new List<double[]>
                {
                    Vector(placement.LowEdgeA), Vector(placement.LowEdgeB)
                }
            };
        }

        private static PrefabBox Entry(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (_boxes.TryGetValue(key, out var cached)) return cached;
            var entry = Describe(key);
            _boxes[key] = entry;
            return entry;
        }

        // CatalogWriter.Describe mesh AABB in the prefab root's frame.
        private static PrefabBox Describe(string key)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(key);
            if (prefab == null) return null;
            var root = prefab.transform;
            var bounds = default(Bounds);
            var found = false;
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (mesh == null) continue;
                var vertices = mesh.vertices;
                if (vertices.Length > 0)
                {
                    foreach (var vertex in vertices)
                        Encapsulate(root, filter.transform, vertex, ref bounds, ref found);
                }
                else
                {
                    var local = mesh.bounds;
                    for (var i = 0; i < 8; i++)
                    {
                        var corner = new Vector3(
                            (i & 1) == 0 ? local.min.x : local.max.x,
                            (i & 2) == 0 ? local.min.y : local.max.y,
                            (i & 4) == 0 ? local.min.z : local.max.z);
                        Encapsulate(root, filter.transform, corner, ref bounds, ref found);
                    }
                }
            }

            return new PrefabBox
            {
                Size = found ? Vector(bounds.size) : new double[3],
                Pivot = found ? Vector(-bounds.min) : new double[3],
                Clip = null
            };
        }

        private static void Encapsulate(Transform root, Transform mesh, Vector3 point, ref Bounds bounds,
            ref bool found)
        {
            var local = root.InverseTransformPoint(mesh.TransformPoint(point));
            if (!found)
            {
                bounds = new Bounds(local, Vector3.zero);
                found = true;
            }
            else
            {
                bounds.Encapsulate(local);
            }
        }

        // TemplateParts.WorldBounds: MeshRenderer AABB, zeroes when there is none.
        private static double[] WorldBounds(GameObject go)
        {
            var bounds = default(Bounds);
            var found = false;
            foreach (var renderer in go.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer is MeshRenderer == false) continue;
                if (!found)
                {
                    bounds = renderer.bounds;
                    found = true;
                }
                else
                {
                    bounds.Encapsulate(renderer.bounds);
                }
            }

            if (!found) return new double[6];
            return new[]
            {
                RoofPartTemplateMath.Round(bounds.min.x), RoofPartTemplateMath.Round(bounds.min.y),
                RoofPartTemplateMath.Round(bounds.min.z), RoofPartTemplateMath.Round(bounds.max.x),
                RoofPartTemplateMath.Round(bounds.max.y), RoofPartTemplateMath.Round(bounds.max.z)
            };
        }

        private static string PathOf(Transform transform, Transform root)
        {
            var segments = new List<string>();
            while (transform != null && transform != root)
            {
                segments.Add(SiblingName(transform));
                transform = transform.parent;
            }

            segments.Reverse();
            return string.Join("/", segments);
        }

        private static string SiblingName(Transform transform)
        {
            var parent = transform.parent;
            if (parent == null) return transform.name;
            var index = 0;
            var seen = 0;
            for (var i = 0; i < parent.childCount; i++)
            {
                var child = parent.GetChild(i);
                if (!string.Equals(child.name, transform.name, StringComparison.Ordinal)) continue;
                if (child == transform)
                {
                    index = seen;
                    break;
                }

                seen++;
            }

            return seen == 0 ? transform.name : transform.name + "#" + index;
        }

        private static double[] Vector(Vector3 value) =>
            new[] { (double)value.x, (double)value.y, (double)value.z };

        private static double[] ScaleAbs(double[] values, double[] scale)
        {
            var result = new double[3];
            for (var i = 0; i < 3; i++) result[i] = values[i] * Math.Abs(scale[i]);
            return result;
        }

        private static double[] Scale(double[] values, double[] scale)
        {
            var result = new double[3];
            for (var i = 0; i < 3; i++) result[i] = values[i] * scale[i];
            return result;
        }

        private sealed class PrefabBox
        {
            public double[] Size;
            public double[] Pivot;
            public List<double[]> Clip; // theoretical entries only; prefab assets carry no clip
        }
    }
}
#endif
