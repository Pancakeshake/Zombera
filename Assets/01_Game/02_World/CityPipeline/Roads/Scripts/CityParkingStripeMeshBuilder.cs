using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Turns the world-space XZ stall-stripe rects emitted by
    ///     <see cref="CityCommercialParkingStripes"/> into ONE merged quad mesh per car park.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY GEOMETRY AND NOT A SPLATMAP. A stripe is
    ///         <see cref="CityCommercialParkingStripes.StripeWidthMeters"/> (0.55 m) wide against a
    ///         splatmap texel of roughly 1.95 m — about 3.5x narrower than one texel. The old
    ///         <c>ParkingStripe</c> sub-zones asked the alphamap to resolve a feature smaller than its
    ///         own sample spacing, which is not a tuning problem and cannot be fixed by raising
    ///         resolution (that was already tried and reverted: it dominated Lot Terrain
    ///         Get/SetAlphamap time). Only geometry can carry the paint.
    ///     </para>
    ///     <para>
    ///         VISUAL ONLY — no collider. The terrain already carries the ground collider, parking
    ///         paint has no gameplay role, and a mesh sitting a few centimetres proud of the asphalt
    ///         would be a lip for raycasts and NavMesh queries to snag on.
    ///     </para>
    ///     <para>
    ///         ONE MESH PER CAR PARK, NOT ONE OBJECT PER STRIPE. This project already carries
    ///         ~51,000 fence renderers, so a stripe per GameObject would repeat a known budget
    ///         mistake. The material is a single shared instance for the same reason: see the remarks
    ///         on <c>CityNamedAreaMarker.ShowAreaFillGizmo</c>, where a <c>new Material(...)</c> per
    ///         area became 473 materials — 68% of the scene's distinct materials — for 0.2% of its
    ///         renderers.
    ///     </para>
    ///     <para>
    ///         HEIGHT. Stripes follow the sampled terrain surface rather than a single flat plane,
    ///         because the city footprint is flattened to a target Y only across the arterial core and
    ///         blends toward natural ground at the outer footprint — a lot near that blend sits on a
    ///         gradient, and a flat plane would clip through it. Terrain under a lot IS the asphalt
    ///         (the parking surface is a splatmap layer, not a mesh), so the lift is measured from
    ///         bare ground, not from a road stack.
    ///     </para>
    /// </remarks>
    public static class CityParkingStripeMeshBuilder
    {
        /// <summary>
        ///     Name of the host GameObject, and the key that makes regeneration idempotent — a
        ///     rebuild finds the previous host by this name and refills its mesh in place.
        /// </summary>
        /// <remarks>
        ///     DO NOT RENAME THIS TO ANYTHING CONTAINING <c>_Driveway</c>, <c>_BuildingPad</c>,
        ///     <c>_Footpath</c>, <c>_CommercialWalkway</c> or <c>_CommercialParking</c>.
        ///     <c>CityPrefabRoadNetworkBuilder.StripHardscapeOverlayMeshes</c> walks the named-areas
        ///     hierarchy and <c>DestroyImmediate</c>s every MeshFilter-bearing object whose name
        ///     <c>Contains</c> one of those substrings, to clear overlay quads from an earlier Lot
        ///     Terrain approach. "ParkingStripes" deliberately matches none of them (each needs the
        ///     leading underscore), so stripes survive that sweep.
        /// </remarks>
        public const string StripeObjectName = "ParkingStripes";

        private const string MarkingMaterialName = "ParkingStripeMarking";

        /// <summary>
        ///     Lift applied to the sampled terrain height so the paint sits ON the asphalt instead of
        ///     z-fighting with it. The same idea as <c>RoadSurfaceLiftMeters</c> (0.05 m), a little
        ///     tighter because paint is thinner than a carriageway.
        /// </summary>
        public const float StripeLiftMeters = 0.03f;

        private const string LitShaderName = "Universal Render Pipeline/Lit";
        private const string UnlitShaderName = "Universal Render Pipeline/Unlit";
        private const string StandardShaderName = "Standard";

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int LegacyColorId = Shader.PropertyToID("_Color");
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int LegacyGlossinessId = Shader.PropertyToID("_Glossiness");
        private static readonly int MetallicId = Shader.PropertyToID("_Metallic");

        /// <summary>
        ///     One material for every car park in the scene. A static, so a regeneration pass within a
        ///     session reuses it; across a domain reload the host's own serialized material is reused
        ///     instead (see <see cref="Build"/>), so the count stays at one either way.
        /// </summary>
        private static Material _markingMaterial;

        /// <summary>
        ///     Builds (or rebuilds) the merged stripe mesh for one car park under
        ///     <paramref name="parent"/>.
        /// </summary>
        /// <param name="parent">
        ///     Owner of the mesh. The host is created as a direct child named
        ///     <see cref="StripeObjectName"/> and replaced on every rebuild, so a lot that is
        ///     regenerated does not accumulate stripe objects.
        /// </param>
        /// <param name="rects">
        ///     World-space XZ stripe rects from
        ///     <see cref="CityCommercialParkingStripes.AppendStripeRects"/>. Empty destroys the host.
        /// </param>
        /// <param name="groundY">
        ///     Fallback world Y used only where terrain cannot be sampled (no terrain over that XZ).
        /// </param>
        /// <returns>The host GameObject, or null when there is nothing to draw.</returns>
        public static GameObject Build(
            Transform parent, List<Rect> rects, float groundY = 0f)
        {
            if (parent == null)
                return null;

            var host = parent.Find(StripeObjectName);

            // Vertices are authored in world space and converted into the host's local frame, so the
            // mesh lands correctly wherever the lot sits, whatever its rotation.
            if (!TryBuildGeometry(rects, parent.worldToLocalMatrix, groundY,
                    out var vertices, out var normals, out var uvs, out var triangles))
            {
                DestroyHost(host);
                return null;
            }

            if (host == null)
                host = CreateHost(parent);

            var filter = host.GetComponent<MeshFilter>();
            if (filter == null)
                filter = host.gameObject.AddComponent<MeshFilter>();

            var mesh = filter.sharedMesh;
            if (mesh == null)
            {
                mesh = new Mesh { name = StripeObjectName + "Mesh" };
                filter.sharedMesh = mesh;
            }

            // Refilled in place rather than replaced, so a rebuild never orphans a mesh.
            mesh.Clear();
            mesh.vertices = vertices;
            mesh.normals = normals;
            mesh.uv = uvs;
            mesh.triangles = triangles;
            mesh.RecalculateBounds();

            var renderer = host.GetComponent<MeshRenderer>();
            if (renderer == null)
                renderer = host.gameObject.AddComponent<MeshRenderer>();

            // Reuse whatever is already serialized on the host before falling back to the shared
            // static — this is what keeps the material count at one across a domain reload.
            if (renderer.sharedMaterial == null)
                renderer.sharedMaterial = MarkingMaterial;

            return host.gameObject;
        }

        private static Transform CreateHost(Transform parent)
        {
            var go = new GameObject(StripeObjectName);
            go.transform.SetParent(parent, worldPositionStays: false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;

            var renderer = go.AddComponent<MeshRenderer>();
            // Flat paint on the ground: casting shadows from it is pure waste and can stripe the
            // asphalt with self-shadow acne, but it should still RECEIVE them.
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = true;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            return go.transform;
        }

        private static void DestroyHost(Transform host)
        {
            if (host == null)
                return;

            // Destroying the GameObject does not destroy a mesh assigned to its filter, so the mesh
            // is released explicitly to avoid leaking one per emptied car park.
            var filter = host.GetComponent<MeshFilter>();
            var mesh = filter != null ? filter.sharedMesh : null;

            DestroySafely(host.gameObject);
            if (mesh != null)
                DestroySafely(mesh);
        }

        private static void DestroySafely(Object target)
        {
            if (target == null)
                return;

            if (Application.isPlaying)
                Object.Destroy(target);
            else
                Object.DestroyImmediate(target);
        }

        /// <summary>
        ///     Lays out one quad per stripe rect. Returns false when nothing survives the minimum-size
        ///     guard, so callers can skip creating an empty renderer.
        /// </summary>
        private static bool TryBuildGeometry(
            List<Rect> rects, Matrix4x4 worldToLocal, float groundY,
            out Vector3[] vertices, out Vector3[] normals, out Vector2[] uvs, out int[] triangles)
        {
            vertices = null;
            normals = null;
            uvs = null;
            triangles = null;

            if (rects == null || rects.Count == 0)
                return false;

            // Guarded at the source too, but re-checked here because a merged builder will happily
            // emit a degenerate quad from a zero-area rect.
            var min = CityCommercialParkingStripes.MinStripeMeters;
            var kept = 0;
            for (var i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                if (r.width >= min && r.height >= min)
                    kept++;
            }

            if (kept == 0)
                return false;

            vertices = new Vector3[kept * 4];
            normals = new Vector3[kept * 4];
            uvs = new Vector2[kept * 4];
            triangles = new int[kept * 6];

            var quad = 0;
            for (var i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                if (r.width < min || r.height < min)
                    continue;

                var v = quad * 4;
                vertices[v] = GroundPoint(r.xMin, r.yMin, worldToLocal, groundY);
                vertices[v + 1] = GroundPoint(r.xMax, r.yMin, worldToLocal, groundY);
                vertices[v + 2] = GroundPoint(r.xMax, r.yMax, worldToLocal, groundY);
                vertices[v + 3] = GroundPoint(r.xMin, r.yMax, worldToLocal, groundY);

                normals[v] = Vector3.up;
                normals[v + 1] = Vector3.up;
                normals[v + 2] = Vector3.up;
                normals[v + 3] = Vector3.up;

                uvs[v] = new Vector2(0f, 0f);
                uvs[v + 1] = new Vector2(1f, 0f);
                uvs[v + 2] = new Vector2(1f, 1f);
                uvs[v + 3] = new Vector2(0f, 1f);

                // Unity front-faces a triangle whose vertices read CLOCKWISE from the viewing side,
                // and its normal is the LEFT-handed cross of (b-a, c-a). For a quad seen from +Y that
                // puts v0 -> v2 -> v1 and v0 -> v3 -> v2 as the two up-facing windings. Emitting the
                // xMin/zMin -> xMax/zMin -> xMax/zMax order instead would face the paint DOWN and
                // back-face cull it, which reads on screen as "the stripes were never generated".
                var t = quad * 6;
                triangles[t] = v;
                triangles[t + 1] = v + 2;
                triangles[t + 2] = v + 1;
                triangles[t + 3] = v;
                triangles[t + 4] = v + 3;
                triangles[t + 5] = v + 2;

                quad++;
            }

            return true;
        }

        private static Vector3 GroundPoint(
            float x, float z, Matrix4x4 worldToLocal, float groundY)
        {
            var y = CityTerrainFootprintFlattener.SampleTerrainHeightmap(
                new Vector2(x, z), groundY) + StripeLiftMeters;

            return worldToLocal.MultiplyPoint3x4(new Vector3(x, y, z));
        }

        private static Material MarkingMaterial
        {
            get
            {
                if (_markingMaterial != null)
                    return _markingMaterial;

                var shader = Shader.Find(LitShaderName);
                if (shader == null)
                    shader = Shader.Find(UnlitShaderName);
                if (shader == null)
                    shader = Shader.Find(StandardShaderName);
                if (shader == null)
                    return null;

                var material = new Material(shader) { name = MarkingMaterialName };

                // URP/Lit uses _BaseColor; the built-in Standard fallback uses _Color.
                if (material.HasProperty(BaseColorId))
                    material.SetColor(BaseColorId, Color.white);
                else if (material.HasProperty(LegacyColorId))
                    material.SetColor(LegacyColorId, Color.white);

                // Road paint is matt, not plastic — a default 0.5 smoothness reads as wet tarmac
                // highlights across a whole car park.
                if (material.HasProperty(SmoothnessId))
                    material.SetFloat(SmoothnessId, 0.1f);
                else if (material.HasProperty(LegacyGlossinessId))
                    material.SetFloat(LegacyGlossinessId, 0.1f);

                if (material.HasProperty(MetallicId))
                    material.SetFloat(MetallicId, 0f);

                _markingMaterial = material;
                return _markingMaterial;
            }
        }
    }
}
