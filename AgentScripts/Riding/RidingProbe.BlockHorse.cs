// R2C probe entry: a rigless block horse built from primitives at runtime, so mounting, riding and the
// saddle pose can be answered before Horse_Placeholder.fbx exists. No asset, no clips, no HorseGaitPlayer.
// Self-contained on purpose: run_script compiles one file, so this file does not call helpers from the
// other RidingProbe partials. Reset in RidingProbe.cs removes it by the shared "RidingProbeHorse" prefix.
using System;
using System.Reflection;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Characters.DirectControl;
using Zombera.World.Riding;

namespace AgentScripts
{
    public static partial class RidingProbe
    {
        private const string BlockHorseName = "RidingProbeHorse_Block";
        private const float BlockHorseDistance = 4f;
        private const float BlockHorseGroundRayHeight = 5f;
        private const float BlockHorseGroundRayLength = 20f;
        private const float BlockHorseMaxFlatness = 0.12f;
        private const float BlockHorseMaxSlopeDegrees = 8f;

        // Tack positions from artifacts/agent-bridge/riding/r2-blender-brief.md, in the horse's local
        // frame: withers 1.55 m, +Z forward, +X the horse's right. Stirrups sit 0.65 m below the saddle
        // and 0.42 m either side; reins 0.45 m ahead of it and 0.15 m above.
        private static readonly Vector3 SaddleLocal = new Vector3(0f, 1.56f, -0.15f);
        private static readonly Vector3 StirrupLeftLocal = new Vector3(-0.42f, 0.91f, -0.15f);
        private static readonly Vector3 StirrupRightLocal = new Vector3(0.42f, 0.91f, -0.15f);
        private static readonly Vector3 ReinLeftLocal = new Vector3(-0.18f, 1.71f, 0.30f);
        private static readonly Vector3 ReinRightLocal = new Vector3(0.18f, 1.71f, 0.30f);

        /// <summary>
        ///     Builds a stand-in horse with no asset at all at a flat point about 4 m from the directly
        ///     controlled unit. The root carries RideableHorse and the prefab builder's BoxCollider; every
        ///     primitive's own collider is removed. The tack transforms are assigned to the private
        ///     serialized fields by reflection, with each field name checked before anything is enabled.
        /// </summary>
        public static string SpawnBlockHorseNearPlayer()
        {
            if (!Application.isPlaying) return "[FAIL] not in play mode";

            var actor = DirectControlRegistry.Current;
            if (actor == null) return "[FAIL] no directly controlled unit";

            if (!TryFindFlatPoint(actor.transform.position, actor.transform.eulerAngles.y, out var point, out var flatness))
            {
                return "[FAIL] no flat ground within " + BlockHorseDistance.ToString("F1") + " m of '" +
                       actor.name + "' (need variation <= " + BlockHorseMaxFlatness.ToString("F2") + " m)";
            }

            RemoveBlockHorses();
            var root = BuildBlockHorse(point, actor.transform.eulerAngles.y, out var error);
            if (root == null) return "[FAIL] " + error;

            var distance = Vector3.Distance(actor.transform.position, point);
            return "spawned '" + BlockHorseName + "' at " + FormatBlock(point) + ", " + distance.ToString("F2") +
                   " m from '" + actor.name + "', ground variation " + flatness.ToString("F3") +
                   " m; tack wired, root BoxCollider, no clips/HorseGaitPlayer";
        }

        /// <summary>Destroys only this probe's block horses; kept separate so a slot can clean up without Reset.</summary>
        public static string RemoveBlockHorse()
        {
            var removed = RemoveBlockHorses();
            return "destroyed " + removed + " block horse(s) named '" + BlockHorseName + "'";
        }

        private static GameObject BuildBlockHorse(Vector3 point, float yaw, out string error)
        {
            error = null;
            var root = new GameObject(BlockHorseName);
            root.SetActive(false);
            root.transform.SetPositionAndRotation(point, Quaternion.Euler(0f, yaw, 0f));

            // Add the component while inactive: Awake runs on the first enable, after the tack is wired.
            var horse = root.AddComponent<RideableHorse>();
            var body = root.transform;

            AddCube(body, "Body", new Vector3(0f, 0.95f, 0f), new Vector3(0.5f, 1.2f, 2.1f), Quaternion.identity);
            AddCube(body, "Neck", new Vector3(0f, 1.55f, 1.10f), new Vector3(0.26f, 0.85f, 0.28f),
                Quaternion.Euler(35f, 0f, 0f));
            AddCube(body, "Head", new Vector3(0f, 1.95f, 1.47f), new Vector3(0.24f, 0.26f, 0.55f),
                Quaternion.Euler(-8f, 0f, 0f));
            AddCube(body, "Ear_L", new Vector3(-0.08f, 2.12f, 1.34f), new Vector3(0.06f, 0.14f, 0.06f), Quaternion.identity);
            AddCube(body, "Ear_R", new Vector3(0.08f, 2.12f, 1.34f), new Vector3(0.06f, 0.14f, 0.06f), Quaternion.identity);
            AddCube(body, "Tail", new Vector3(0f, 1.20f, -1.20f), new Vector3(0.10f, 0.55f, 0.12f),
                Quaternion.Euler(-25f, 0f, 0f));

            AddCube(body, "Leg_FL", new Vector3(-0.17f, 0.175f, 0.72f), new Vector3(0.16f, 0.35f, 0.18f), Quaternion.identity);
            AddCube(body, "Leg_FR", new Vector3(0.17f, 0.175f, 0.72f), new Vector3(0.16f, 0.35f, 0.18f), Quaternion.identity);
            AddCube(body, "Leg_BL", new Vector3(-0.17f, 0.175f, -0.72f), new Vector3(0.16f, 0.35f, 0.18f), Quaternion.identity);
            AddCube(body, "Leg_BR", new Vector3(0.17f, 0.175f, -0.72f), new Vector3(0.16f, 0.35f, 0.18f), Quaternion.identity);

            AddTack(body, "Saddle", SaddleLocal);
            AddTack(body, "Stirrup_L", StirrupLeftLocal);
            AddTack(body, "Stirrup_R", StirrupRightLocal);
            AddTack(body, "Rein_L", ReinLeftLocal);
            AddTack(body, "Rein_R", ReinRightLocal);

            // Same footprint collider the prefab builder adds: the default half extents and body height.
            var box = horse.BodyBox;
            var collider = root.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, box.CenterY, 0f);
            collider.size = new Vector3(box.Width, box.Height, box.Length);
            collider.isTrigger = false;
            root.layer = 0;

            if (!AssignTack(horse, body, out error))
            {
                UnityEngine.Object.DestroyImmediate(root);
                return null;
            }

            root.SetActive(true);
            return root;
        }

        private static void AddCube(Transform parent, string name, Vector3 localPosition, Vector3 scale, Quaternion rotation)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            var collider = cube.GetComponent<Collider>();
            if (collider != null) UnityEngine.Object.DestroyImmediate(collider);

            var transform = cube.transform;
            transform.SetParent(parent, false);
            transform.localPosition = localPosition;
            transform.localRotation = rotation;
            transform.localScale = scale;
        }

        private static void AddTack(Transform parent, string name, Vector3 localPosition)
        {
            var tack = new GameObject(name).transform;
            tack.SetParent(parent, false);
            tack.localPosition = localPosition;
            tack.localRotation = Quaternion.identity;
            tack.localScale = Vector3.one;
        }

        private static bool AssignTack(RideableHorse horse, Transform root, out string error)
        {
            if (!SetTack(horse, "_saddle", root.Find("Saddle"), out error)) return false;
            if (!SetTack(horse, "_stirrupLeft", root.Find("Stirrup_L"), out error)) return false;
            if (!SetTack(horse, "_stirrupRight", root.Find("Stirrup_R"), out error)) return false;
            if (!SetTack(horse, "_reinLeft", root.Find("Rein_L"), out error)) return false;
            if (!SetTack(horse, "_reinRight", root.Find("Rein_R"), out error)) return false;
            return true;
        }

        /// <summary>
        ///     Assigns one private serialized Transform. A renamed field is reported with the field names the
        ///     component actually has, so the failure names the mismatch instead of leaving a null tack.
        /// </summary>
        private static bool SetTack(RideableHorse horse, string fieldName, Transform value, out string error)
        {
            error = null;
            if (value == null)
            {
                error = "tack transform for field '" + fieldName + "' is missing under the block horse";
                return false;
            }

            var field = typeof(RideableHorse).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null || field.FieldType != typeof(Transform))
            {
                error = "RideableHorse has no private Transform field '" + fieldName + "'. Transform fields: " +
                        TransformFieldNames();
                return false;
            }

            field.SetValue(horse, value);
            return true;
        }

        private static string TransformFieldNames()
        {
            var sb = new StringBuilder(128);
            var fields = typeof(RideableHorse).GetFields(BindingFlags.Instance | BindingFlags.NonPublic);
            for (var i = 0; i < fields.Length; i++)
            {
                if (fields[i].FieldType != typeof(Transform)) continue;
                sb.Append(fields[i].Name).Append(' ');
            }

            return sb.Length > 0 ? sb.ToString().TrimEnd() : "<none>";
        }

        private static bool TryFindFlatPoint(Vector3 origin, float yaw, out Vector3 point, out float flatness)
        {
            point = origin;
            flatness = float.MaxValue;
            var best = float.MaxValue;
            var found = false;

            // Forward first, then both diagonals, the sides and the rear. Keep the flattest candidate, so a
            // slope or a kerb in front does not decide the spawn.
            var angles = new[] { 0f, 45f, -45f, 90f, -90f, 135f, -135f, 180f };
            for (var i = 0; i < angles.Length; i++)
            {
                var direction = Quaternion.Euler(0f, yaw + angles[i], 0f) * Vector3.forward;
                var candidate = origin + (direction * BlockHorseDistance);
                if (!TrySampleFlatGround(candidate, yaw, out var ground, out var variation, out _, out _)) continue;

                found = true;
                if (variation >= best) continue;

                best = variation;
                point = ground;
                flatness = variation;
            }

            return found && best <= BlockHorseMaxFlatness;
        }

        private static bool TrySampleFlatGround(
            Vector3 candidate,
            float yaw,
            out Vector3 point,
            out float variation,
            out Collider surface,
            out Vector3 surfaceNormal)
        {
            point = candidate;
            variation = float.MaxValue;
            surface = null;
            surfaceNormal = Vector3.up;
            if (!Physics.Raycast(candidate + (Vector3.up * BlockHorseGroundRayHeight), Vector3.down,
                    out var center, BlockHorseGroundRayLength, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
            {
                return false;
            }

            if (Vector3.Angle(center.normal, Vector3.up) > BlockHorseMaxSlopeDegrees) return false;

            surface = center.collider;
            surfaceNormal = center.normal;
            var min = center.point.y;
            var max = min;
            var rotation = Quaternion.Euler(0f, yaw, 0f);
            var corners = new[]
            {
                rotation * new Vector3(-0.45f, 0f, -1.05f),
                rotation * new Vector3(0.45f, 0f, -1.05f),
                rotation * new Vector3(-0.45f, 0f, 1.05f),
                rotation * new Vector3(0.45f, 0f, 1.05f)
            };

            for (var i = 0; i < corners.Length; i++)
            {
                var sample = center.point + corners[i];
                if (!Physics.Raycast(sample + (Vector3.up * BlockHorseGroundRayHeight), Vector3.down,
                        out var hit, BlockHorseGroundRayLength, Physics.DefaultRaycastLayers,
                        QueryTriggerInteraction.Ignore))
                {
                    return false;
                }

                if (Vector3.Angle(hit.normal, Vector3.up) > BlockHorseMaxSlopeDegrees) return false;

                min = Mathf.Min(min, hit.point.y);
                max = Mathf.Max(max, hit.point.y);
            }

            point = center.point;
            variation = max - min;
            return true;
        }

        private static int RemoveBlockHorses()
        {
            var removed = 0;
            for (var i = RideableHorseRegistry.Count - 1; i >= 0; i--)
            {
                if (!RideableHorseRegistry.TryGetAt(i, out var horse) || horse == null) continue;
                if (horse.name == null || !horse.name.StartsWith(BlockHorseName, StringComparison.Ordinal)) continue;

                var target = horse.gameObject;
                target.SetActive(false);
                if (Application.isPlaying) UnityEngine.Object.Destroy(target);
                else UnityEngine.Object.DestroyImmediate(target);
                removed++;
            }

            return removed;
        }

        private static string FormatBlock(Vector3 value) => value.ToString("F2");
    }
}
