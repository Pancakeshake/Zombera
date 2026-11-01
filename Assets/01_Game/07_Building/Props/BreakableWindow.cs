#region

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Zombera.Building;
using Zombera.Interiors;

#endregion

// ReSharper disable Unity.PerformanceCriticalCodeInvocation
// ReSharper disable Unity.PerformanceCriticalCodeNullComparison
// ReSharper disable MemberCanBePrivate.Global

namespace Zombera.BuildingSystem
{
    /// <summary>
    ///     Makes a window breakable, and makes the broken window an opening a character can walk through.
    ///     Attach to the kit window piece root (the object that also carries the window's MeshCollider).
    /// </summary>
    /// <remarks>
    ///     WHY THE COLLIDER IS THE WHOLE POINT. On this kit the near face of <c>SM_Window</c> measures a
    ///     solid 3.0 x 3.0 m panel with a 0.10 m MeshCollider, and the 2.0 x 1.0 m glass pane sits INSIDE it
    ///     with no collider of its own. So the aperture is blocked by the wall panel, not by the glass:
    ///     swapping the pane mesh alone changes only what you see, and a "broken" window stayed solid.
    ///     Disabling that one collider is what turns "broken" into "enterable", and leaving it enabled while
    ///     the window is intact is what keeps a closed window solid.
    ///     <para>
    ///     The frame geometry is non-colliding, so a broken window reads as a real opening rather than an
    ///     invisible pane of glass you bounce off.
    ///     </para>
    /// </remarks>
    [DisallowMultipleComponent]
    public sealed class BreakableWindow : MonoBehaviour
    {
        /// <summary>All live windows in the scene. Mirrors <see cref="DoorHealth.All" /> so an attacker's
        /// "what can I break" query looks the same for both.</summary>
        public static readonly List<BreakableWindow> All = new();

        [Tooltip("The pane the player sees and shoots: the Window_Modular_Closed child.")]
        [SerializeField]
        private GameObject closedPane;

        [Tooltip("The block that stops anything entering the opening once the window is broken. Normally " +
                 "the MeshCollider on SM_Window.")]
        [SerializeField]
        private Collider apertureCollider;

        [Tooltip("Shown once the window has taken damage but is not yet destroyed.")]
        [SerializeField]
        private GameObject crackedPanePrefab;

        [Tooltip("Shown the moment the window is destroyed.")]
        [SerializeField]
        private GameObject brokenPanePrefab;

        [Tooltip("Fallback damage look for pieces with no hole-bearing mesh variant — the shop-glass " +
                 "storefronts. The GLASS SUBMATERIAL is swapped in place and the frame is left alone.")]
        [SerializeField]
        private Material crackedGlassMaterial;

        [Tooltip("Fallback look applied when a storefront is broken open.")]
        [SerializeField]
        private Material brokenGlassMaterial;

        [Range(0.05f, 0.95f)][SerializeField]
        private float crackedAtHealthFraction = 0.5f;

        [Tooltip("Optional. Also disabled when the window breaks, so agents can path through it.")]
        [SerializeField]
        private NavMeshObstacle breakObstacle;

        [Tooltip("Structural damage one melee hit deals to this window.")]
        [Min(1f)][SerializeField]
        private float meleeBreakDamage = 15f;

        [Tooltip("The glass material present on the mesh at setup time. Recorded so a swap can target it by " +
                 "identity rather than by name, and serialized so it survives the prefab save.")]
        [SerializeField]
        private Material sourceGlassMaterial;

        private StructureHealth _health;
        private bool _cracked;
        private bool _subscribed;

        /// <summary>True once the pane is broken and the opening is passable.</summary>
        public bool IsBroken { get; private set; }

        /// <summary>
        ///     The ground-storey plan edge this window belongs to, read from the <see cref="HouseWallEdge" /> the
        ///     chunk bake puts on the same window piece; -1 for a storefront or any piece outside a baked house.
        ///     The shot gate matches on this plus proximity, because an edge index alone repeats per house.
        /// </summary>
        public int WallEdgeIndex { get; private set; } = -1;

        /// <summary>
        ///     How near the passed opening's plane a live pane must be, measured in XZ only, to be treated as that
        ///     edge's glass. The root sits at the span centre at floor level, so the far top corner is about
        ///     2.47 m away in 3D while its XZ offset is only half a 2.9 m window span (1.45 m). This radius is
        ///     that half-span plus a 0.55 m margin; the plan band's 0.9-2.1 m height never enters the comparison
        ///     because a ground-storey edge index is unique within one house.
        /// </summary>
        private const float OpeningMatchRadiusMeters = 2f;

        /// <summary>Damage one melee hit deals. Used by attackers that break windows.</summary>
        public float MeleeBreakDamage => meleeBreakDamage;

        /// <summary>
        ///     Health left before the pane breaks, for attackers that want to log their progress.
        ///     Falls back to <see cref="MeleeBreakDamage" /> when the pane carries no health pool of its own,
        ///     so a window that can be broken is never reported as already at zero.
        /// </summary>
        public float BreakHealthRemaining => _health != null ? _health.CurrentHealth : meleeBreakDamage;

        /// <summary>False for a window with no pane and no health — an artifact that should not be targeted.</summary>
        public bool IsValid => _health != null && !IsBroken;

        private void Awake()
        {
            if (closedPane == null)
                closedPane = ResolveClosedPaneFromHealth();

            if (apertureCollider == null)
                apertureCollider = ResolveApertureCollider();

            _health = ResolveHealth();
            CacheSourceGlassMaterial();

            var edge = GetComponentInParent<HouseWallEdge>();
            WallEdgeIndex = edge != null ? edge.EdgeIndex : -1;
        }

        /// <summary>
        ///     Remembers which material on this mesh is the glass, so a later swap can target it by IDENTITY.
        ///     A name test ("contains Glass") was the first attempt and it is not trustworthy here: the
        ///     shop-glass pieces carry cosmetic entries like <c>1.Material</c> and <c>2.Material_Orange</c>
        ///     alongside the real glass, so a substring rule either misses the glass or rewrites something
        ///     that is not glass at all.
        /// </summary>
        private void CacheSourceGlassMaterial()
        {
            if (sourceGlassMaterial != null) return;

            var renderer = GetComponentInChildren<MeshRenderer>(true);
            if (renderer == null) return;

            foreach (var material in renderer.sharedMaterials)
            {
                if (material == null) continue;
                if (material.name.IndexOf("Glass", System.StringComparison.OrdinalIgnoreCase) < 0) continue;

                sourceGlassMaterial = material;
                return;
            }
        }

        /// <summary>
        ///     Applies a fully-formed configuration. Called by the building generator while the prefab is being
        ///     authored; also usable from tests. Fields left null in <paramref name="config" /> keep whatever
        ///     the prefab already has.
        /// </summary>
        public void Configure(in BreakableWindowConfig config)
        {
            if (config.ClosedPane != null) closedPane = config.ClosedPane;
            if (config.ApertureCollider != null) apertureCollider = config.ApertureCollider;
            if (config.CrackedPanePrefab != null) crackedPanePrefab = config.CrackedPanePrefab;
            if (config.BrokenPanePrefab != null) brokenPanePrefab = config.BrokenPanePrefab;
            if (config.CrackedGlassMaterial != null) crackedGlassMaterial = config.CrackedGlassMaterial;
            if (config.BrokenGlassMaterial != null) brokenGlassMaterial = config.BrokenGlassMaterial;
            if (config.CrackedAtHealthFraction > 0f) crackedAtHealthFraction = config.CrackedAtHealthFraction;
            if (config.MeleeBreakDamage > 0f) meleeBreakDamage = config.MeleeBreakDamage;

            // Primed here as well as in Awake: Awake does not run while the generator is authoring the
            // prefab, so without this the recorded glass material would be null in the SAVED prefab and the
            // first swap would silently do nothing.
            CacheSourceGlassMaterial();
        }

        private void OnEnable()
        {
            All.Add(this);
            Subscribe();
        }

        private void OnDisable()
        {
            All.Remove(this);
            Unsubscribe();
        }

        /// <summary>
        ///     Fills <paramref name="buffer" /> with live, unbroken windows within <paramref name="radius" />.
        ///     Shape matches <see cref="DoorHealth.FindNearbyDoors" /> so attack code can treat both alike.
        /// </summary>
        public static void FindNearbyWindows(Vector3 origin, float radius, List<BreakableWindow> buffer)
        {
            if (buffer == null) return;

            buffer.Clear();
            var radiusSqr = radius * radius;

            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var window in All)
            {
                if (!window) continue;
                if (!window.isActiveAndEnabled) continue;
                if (!window.IsValid) continue;
                if ((window.transform.position - origin).sqrMagnitude > radiusSqr) continue;
                buffer.Add(window);
            }
        }

        /// <summary>
        ///     Finds the live pane for one plan edge that a shot just passed, or null. It reads the static
        ///     <see cref="All" /> list - not a scene-wide Find - and keeps the nearest unbroken window carrying
        ///     <paramref name="edgeIndex" /> whose XZ distance from the crossing is within
        ///     <see cref="OpeningMatchRadiusMeters" />. Height is deliberately ignored: the root is at floor
        ///     level, so a 3D test would reject a crossing near the top of the opening (about 2.47 m away) even
        ///     though it is the same pane. A proxy-only house has no pane, so this returns null and the shot still
        ///     passes. Called only for a shot that passed a window; cost is one pass over the live windows, which
        ///     is tens in a full chunk view, not the scene.
        /// </summary>
        public static BreakableWindow FindForOpening(int edgeIndex, Vector3 near)
        {
            if (edgeIndex < 0) return null;

            BreakableWindow best = null;
            var bestDistance = OpeningMatchRadiusMeters * OpeningMatchRadiusMeters;
            for (var i = 0; i < All.Count; i++)
            {
                var window = All[i];
                if (window == null || window.IsBroken) continue;
                if (window.WallEdgeIndex != edgeIndex) continue;

                var position = window.transform.position;
                var dx = position.x - near.x;
                var dz = position.z - near.z;
                var distance = (dx * dx) + (dz * dz);
                if (distance > bestDistance) continue;

                bestDistance = distance;
                best = window;
            }

            return best;
        }

        /// <summary>
        ///     Breaks the pane for a shot that crossed its opening: the same visual swap and collider disable a
        ///     destroyed pane gets, without damaging this window's health. Idempotent - a second shot returns
        ///     false and changes nothing. Best-effort: a window with no pane just marks itself broken and opens
        ///     whatever aperture collider it has, and a null one never throws. No source is taken: nothing in the
        ///     break path reads one, and the shot's caller only needs the boolean "did this call break it".
        /// </summary>
        public bool BreakFromShot()
        {
            if (IsBroken) return false;

            HandleDestroyed();
            return IsBroken;
        }

        /// <summary>Applies damage through the pane's own health pool, if it has one.</summary>
        public void TakeDamage(float amount, GameObject source = null)
        {
            if (IsBroken || amount <= 0f) return;

            if (_health != null) _health.TakeDamage(amount, source);
        }

        /// <summary>
        ///     Applies the damage look for a pane that HAS a replacement mesh, or falls back to swapping the
        ///     glass submaterial for pieces that do not.
        /// </summary>
        /// <remarks>
        ///     The fallback exists for the shop-glass storefronts. No hole-bearing mesh variant of those
        ///     pieces was ever authored — the kit ships Closed/Cracked/Broken variants for the domestic
        ///     window but only one mesh per storefront piece — so a storefront is shown as broken by changing
        ///     what the glass looks like and disabling its collider, which is what actually opens the way in.
        /// </remarks>
        private void ApplyDamageLook(GameObject panePrefab, Material glassMaterial)
        {
            if (panePrefab != null)
            {
                SwapPane(panePrefab);
                return;
            }

            SwapGlassMaterial(glassMaterial);
        }

        /// <summary>
        ///     Replaces the glass entries of the renderer's material array, leaving the frame's material
        ///     alone — on these pieces the frame and the glass are separate entries on one renderer, so
        ///     assigning the whole array would turn the metal frame into glass too.
        /// </summary>
        /// <remarks>
        ///     Matching is by material IDENTITY, not by name. A name test ("contains Glass") was the first
        ///     attempt and it is not trustworthy here: the shop-glass pieces carry cosmetic entries like
        ///     <c>1.Material</c> and <c>2.Material_Orange</c> alongside the real glass, so a substring rule
        ///     either misses the glass or rewrites something that is not glass at all.
        /// </remarks>
        private void SwapGlassMaterial(Material glassMaterial)
        {
            if (glassMaterial == null || sourceGlassMaterial == null) return;

            var renderer = GetComponentInChildren<MeshRenderer>(true);
            if (renderer == null) return;

            var materials = renderer.sharedMaterials;
            var replaced = false;

            for (var i = 0; i < materials.Length; i++)
            {
                if (materials[i] != sourceGlassMaterial) continue;

                materials[i] = glassMaterial;
                replaced = true;
            }

            if (!replaced) return;

            renderer.sharedMaterials = materials;
        }

        private void HandleDamaged(float amount, GameObject source)
        {
            _ = amount;
            _ = source;

            if (_cracked || IsBroken || _health == null) return;

            var threshold = _health.MaxHealth * crackedAtHealthFraction;
            if (_health.CurrentHealth > threshold) return;

            ApplyDamageLook(crackedPanePrefab, crackedGlassMaterial);
            _cracked = true;
        }

        private void HandleDestroyed()
        {
            if (IsBroken) return;

            IsBroken = true;
            ApplyDamageLook(brokenPanePrefab, brokenGlassMaterial);
            OpenPassage();
        }

        /// <summary>
        ///     Replaces the pane mesh, keeping the original instance's transform. The replacement drops the
        ///     <c>BuildPiece</c> / <c>StructureHealth</c> it ships with; the pool moves to this window's root,
        ///     which outlives every swap, and carries its HP instead of refilling.
        /// </summary>
        private void SwapPane(GameObject prefab)
        {
            if (prefab == null || closedPane == null) return;

            var wasActive = closedPane.activeSelf;
            var parent = closedPane.transform.parent;
            var localPosition = closedPane.transform.localPosition;
            var localRotation = closedPane.transform.localRotation;
            var localScale = closedPane.transform.localScale;
            var layer = closedPane.layer;
            var name = closedPane.name;

            var wasTheHealthOwner = _health != null && _health.gameObject == closedPane;
            var carriedCurrent = wasTheHealthOwner ? _health.CurrentHealth : 0f;
            var carriedMax = wasTheHealthOwner ? _health.MaxHealth : 0f;

            Destroy(closedPane);

            var replacement = Instantiate(prefab, parent);
            replacement.name = name;
            replacement.layer = layer;
            replacement.transform.localPosition = localPosition;
            replacement.transform.localRotation = localRotation;
            replacement.transform.localScale = localScale;
            replacement.SetActive(wasActive);

            StripGameplayComponents(replacement);

            closedPane = replacement;

            if (!wasTheHealthOwner) return;

            MoveHealthToRoot(carriedCurrent, carriedMax);
        }

        private void MoveHealthToRoot(float currentHealth, float maxHealth)
        {
            var carry = WindowHealthCarry.Resolve(IsBroken, currentHealth, maxHealth);

            // Drop the old pane pool's handlers first, so only the root pool can ever fire.
            Unsubscribe();

            if (!carry.HasHealth)
            {
                _health = null;
                return;
            }

            // Root only: the replacement's own pool is already queued for Destroy.
            _health = TryGetComponent<StructureHealth>(out var rootPool) ? rootPool : gameObject.AddComponent<StructureHealth>();
            _health.SetDestroyGameObjectOnDeath(false);
            // SetMaxHealth has no SetCurrentHealth: refill the carried value, then set the real max.
            _health.SetMaxHealth(carry.CurrentHealth > 0f ? carry.CurrentHealth : carry.MaxHealth, true);
            _health.SetMaxHealth(carry.MaxHealth, false);
            Subscribe();

            // Inside the old pool's Damaged event, before its Die(): a carried 0 is a lethal hit.
            if (carry.CurrentHealth <= 0f) _health.Die();
        }

        private static void StripGameplayComponents(GameObject pane)
        {
            foreach (var behaviour in pane.GetComponentsInChildren<Behaviour>(true))
            {
                if (behaviour == null) continue;

                var type = behaviour.GetType();
                if (type.Name != "BuildPiece" && type.Name != "StructureHealth") continue;

                Destroy(behaviour);
            }
        }

        /// <summary>
        ///     Opens the window: the collider that covered the aperture goes away, and so does any nav obstacle
        ///     standing in it. This is the step that makes a broken window enterable.
        /// </summary>
        private void OpenPassage()
        {
            if (apertureCollider != null)
                apertureCollider.enabled = false;

            if (breakObstacle != null)
                breakObstacle.enabled = false;
        }

        /// <summary>
        ///     The pane is normally the child that carries this window's <see cref="StructureHealth" />, because
        ///     the kit's state prefabs each ship their own. Only used when the field was never assigned.
        /// </summary>
        private GameObject ResolveClosedPaneFromHealth()
        {
            var health = GetComponentInChildren<StructureHealth>(true);
            if (health == null || health.gameObject == gameObject) return null;

            return health.gameObject;
        }

        private StructureHealth ResolveHealth()
        {
            var onPane = closedPane != null ? closedPane.GetComponentInChildren<StructureHealth>(true) : null;
            return onPane != null ? onPane : GetComponent<StructureHealth>();
        }

        private Collider ResolveApertureCollider()
        {
            var colliders = GetComponentsInChildren<Collider>(true);
            Collider best = null;

            for (var i = 0; i < colliders.Length; i++)
            {
                var candidate = colliders[i];
                if (candidate == null || candidate.isTrigger) continue;
                if (candidate is SphereCollider) continue; // the kit's Building Socket markers

                // Prefer the mesh collider — that is the wall panel covering the aperture.
                if (candidate is MeshCollider) return candidate;
                best ??= candidate;
            }

            return best;
        }

        private void Subscribe()
        {
            if (_subscribed || _health == null) return;

            _health.Damaged += HandleDamaged;
            _health.Destroyed += HandleDestroyed;
            _subscribed = true;
        }

        private void Unsubscribe()
        {
            // Clear the flag even when the old component is gone: a stale true makes Subscribe() a no-op.
            if (_health != null)
            {
                _health.Damaged -= HandleDamaged;
                _health.Destroyed -= HandleDestroyed;
            }

            _subscribed = false;
        }
    }
}
