// Base Building's Unity-side perception host (PLAN §6.5-§6.6, coordination.md "Stealth FINAL").
//
// Owns three seams and nothing else:
//   * work noise      -> CoreEventBus.PublishGlobal(NoiseEvent{ Work, radius }) at most once per second per builder;
//   * structure roots -> StructureOccluder + StructurePointLight, using the piece def's occluder/light facts;
//   * vandalism      -> exactly one witness report per piece inside a non-player house footprint.
// Construction hosts call the static Publish*/Attach*/Report* helpers; the host auto-creates itself once if a scene
// instance is absent, and never runs in MainMenu.

using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.Building;
using Zombera.BuildingSystem;
using Zombera.Characters;
using Zombera.Core;
using Zombera.Interiors;

namespace Zombera.World.Building
{
    /// <summary>Scene-visible host for structure perception seams. One per world.</summary>
    [DisallowMultipleComponent]
    public sealed class StructurePerceptionHost : MonoBehaviour
    {
        private const float DefaultBuildNoiseRadiusMeters = 15f;
        private static bool _autoCreateLogged;
        private static StructurePerceptionHost _instance;

        [Header("Work noise")]
        [SerializeField] [Min(0.1f)] private float _workNoiseIntervalSeconds = 1f;

        [SerializeField] [Min(0f)] private float _demolitionNoiseRadiusMeters = 30f;
        [SerializeField] [Min(0f)] private float _breachNoiseRadiusMeters = 25f;

        [Header("Lights (piece ids; built-in defaults apply when empty)")]
        [SerializeField] private LightPieceRule[] _lightRules = Array.Empty<LightPieceRule>();

        private readonly Dictionary<int, float> _lastWorkPulseByBuilder = new(32);
        private readonly IVandalismReporter _defaultReporter = new PerceptionVandalismReporter();

        /// <summary>The live host, or null before the world creates one.</summary>
        public static StructurePerceptionHost Instance => _instance;

        /// <summary>Injected reporter (tests / alternate witness sinks); null falls back to the no-op.</summary>
        public IVandalismReporter VandalismReporter { get; set; }

        /// <summary>Idempotent one-time auto-add for hosts that cannot hold a scene reference.</summary>
        public static StructurePerceptionHost EnsureInstance()
        {
            if (_instance != null) return _instance;
            return BuildingHostState.CreateHost<StructurePerceptionHost>("[StructurePerceptionHost]", ref _autoCreateLogged);
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Debug.LogWarning("[StructurePerceptionHost] duplicate host ignored; one per world is expected.", this);
                enabled = false;
                return;
            }

            _instance = this;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            _lastWorkPulseByBuilder.Clear();
        }

        // ---------------------------------------------------------------- work noise

        /// <summary>Publishes one Work pulse, rate-limited to one per builder per interval.</summary>
        public void PulseWork(GameObject builder, Vector3 position, float radiusMeters)
        {
            if (radiusMeters <= 0f || !BuildingHostState.IsWorldLive()) return;

            var builderKey = builder != null ? builder.GetInstanceID() : 0;
            var now = Time.time;
            if (_lastWorkPulseByBuilder.TryGetValue(builderKey, out var last) &&
                now - last < _workNoiseIntervalSeconds) return;

            _lastWorkPulseByBuilder[builderKey] = now;
            PublishWork(builder, position, radiusMeters);
        }

        /// <summary>Build/repair/upgrade tick noise; the radius is the piece's def value (hammer 15, saw 10).</summary>
        public static void PublishBuildWork(GameObject builder, Vector3 position, BuildPieceDef def)
        {
            var host = EnsureInstance();
            if (host == null) return;

            var radius = def != null ? def.NoiseRadiusMeters : DefaultBuildNoiseRadiusMeters;
            host.PulseWork(builder, position, radius);
        }

        /// <summary>Deconstruct tick noise (demolition, 30 m).</summary>
        public static void PublishDemolitionNoise(GameObject builder, Vector3 position)
        {
            var host = EnsureInstance();
            if (host == null) return;
            host.PulseWork(builder, position, host._demolitionNoiseRadiusMeters);
        }

        /// <summary>Breach noise (25 m, PLAN §7.5 step 3); keyed on the broken structure.</summary>
        public static void PublishBreachNoise(GameObject source, Vector3 position)
        {
            var host = EnsureInstance();
            if (host == null) return;
            host.PulseWork(source, position, host._breachNoiseRadiusMeters);
        }

        private static void PublishWork(GameObject source, Vector3 position, float radiusMeters)
        {
            CoreEventBus.PublishGlobal(new NoiseEvent
            {
                Position = position,
                Radius = radiusMeters,
                NoiseType = NoiseType.Work,
                Source = source
            });
        }

        // ---------------------------------------------------------------- structure attachment

        /// <summary>
        ///     Adds/updates the occluder (and, for campfire/fireplace/lamp/floodlight, the point light) on a
        ///     structure root. Call on complete/upgrade; idempotent for a re-attach. Returns the occluder or null
        ///     outside the world.
        /// </summary>
        public StructureOccluder AttachStructure(GameObject root, BuildPieceDef def, StructureHealth health = null)
        {
            if (root == null || def == null || !BuildingHostState.IsWorldLive()) return null;

            var occluder = root.GetComponent<StructureOccluder>();
            if (occluder == null) occluder = root.AddComponent<StructureOccluder>();
            occluder.Configure(def.Occluder, IsGate(def.Id));
            if (health != null) occluder.Bind(health);

            AttachLight(root, def.Id);
            return occluder;
        }

        /// <summary>Detach path for destroy/tile unload; the light unregisters in its own OnDisable.</summary>
        public void DetachStructure(GameObject root)
        {
            if (root == null) return;

            var light = root.GetComponent<StructurePointLight>();
            if (light != null) Destroy(light);

            var occluder = root.GetComponent<StructureOccluder>();
            if (occluder != null) Destroy(occluder);
        }

        /// <summary>Static convenience for construction hosts; null when the world is not live.</summary>
        public static StructureOccluder AttachToPiece(GameObject root, BuildPieceDef def, StructureHealth health = null)
        {
            var host = EnsureInstance();
            return host != null ? host.AttachStructure(root, def, health) : null;
        }

        private void AttachLight(GameObject root, string pieceId)
        {
            if (!TryGetLightRule(pieceId, out var rule)) return;

            var light = root.GetComponent<StructurePointLight>();
            if (light == null) light = root.AddComponent<StructurePointLight>();
            light.Configure(
                0, rule.RadiusMeters, rule.Intensity01, rule.HeightOffsetMeters,
                StructureLitLightRules.NeedsLit(pieceId));
        }

        private bool TryGetLightRule(string pieceId, out LightPieceRule rule)
        {
            if (string.IsNullOrEmpty(pieceId))
            {
                rule = default;
                return false;
            }

            if (_lightRules != null)
            {
                for (var i = 0; i < _lightRules.Length; i++)
                {
                    if (!string.Equals(_lightRules[i].PieceId, pieceId, StringComparison.Ordinal)) continue;
                    rule = _lightRules[i];
                    return true;
                }
            }

            return TryGetDefaultLightRule(pieceId, out rule);
        }

        private static bool TryGetDefaultLightRule(string pieceId, out LightPieceRule rule)
        {
            switch (pieceId)
            {
                case "campfire":
                    rule = new LightPieceRule("campfire", 6f, 0.7f, 0.45f);
                    return true;
                case "fireplace":
                    rule = new LightPieceRule("fireplace", 6f, 0.7f, 0.6f);
                    return true;
                case "lamp":
                    rule = new LightPieceRule("lamp", 8f, 0.85f, 2.2f);
                    return true;
                case "floodlight":
                    rule = new LightPieceRule("floodlight", 16f, 1f, 3.2f);
                    return true;
                default:
                    rule = default;
                    return false;
            }
        }

        private static bool IsGate(string pieceId) =>
            !string.IsNullOrEmpty(pieceId) &&
            pieceId.StartsWith("gate_", StringComparison.Ordinal);

        // ---------------------------------------------------------------- vandalism

        /// <summary>
        ///     Raises one Vandalism witness for a placed/completed piece inside a house footprint whose owner is not
        ///     the player. A marker component makes the second call (place then complete) a no-op. Returns the witness
        ///     count; 0 also means "not reportable" (no house, player-owned, already reported, no perception host).
        /// </summary>
        public int ReportPlacementVandalism(Unit actor, Vector3 position, GameObject pieceRoot)
        {
            if (actor == null || pieceRoot == null || !BuildingHostState.IsWorldLive()) return 0;
            if (pieceRoot.GetComponent<StructureVandalismMarker>() != null) return 0;
            if (!HouseRegistry.TryGetHouseAt(position, out var house)) return 0;
            if (HouseRegistry.GetOwner(house.Id) == HouseOwner.Player) return 0;

            pieceRoot.AddComponent<StructureVandalismMarker>();
            var reporter = VandalismReporter ?? _defaultReporter;
            return reporter.Report(actor, position, house.Id);
        }

        /// <summary>Static convenience; returns the witness count (0 when nothing was reported).</summary>
        public static int ReportVandalism(Unit actor, Vector3 position, GameObject pieceRoot)
        {
            var host = EnsureInstance();
            return host != null ? host.ReportPlacementVandalism(actor, position, pieceRoot) : 0;
        }

        /// <summary>One serialized light rule, so B3 can tune a lamp without touching code.</summary>
        [Serializable]
        public struct LightPieceRule
        {
            public string PieceId;
            public float RadiusMeters;
            public float Intensity01;
            public float HeightOffsetMeters;

            public LightPieceRule(string pieceId, float radiusMeters, float intensity01, float heightOffsetMeters)
            {
                PieceId = pieceId;
                RadiusMeters = radiusMeters;
                Intensity01 = intensity01;
                HeightOffsetMeters = heightOffsetMeters;
            }
        }
    }
}
