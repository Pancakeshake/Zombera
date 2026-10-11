#region

using UnityEngine;

#endregion

namespace Zombera.BuildingSystem
{
    // NOTE: BreakableWindowConfig lives here, beside the settings asset it is built from, so a change to one
    // cannot drift from the other unnoticed.
    /// <summary>
    ///     Prefabs and thresholds a <see cref="BreakableWindow" /> swaps between, kept in their own asset so the
    ///     generator can assign them without the window component hard-coding kit filenames. A window prefab
    ///     authored by hand leaves every field null and falls back to whatever assets the settings asset holds,
    ///     or to a visual-only break when no settings exist at all.
    /// </summary>
    [CreateAssetMenu(
        fileName = "BreakableWindowSettings",
        menuName = "Zombera/Building/Breakable Window Settings")]
    public sealed class BreakableWindowSettings : ScriptableObject
    {
        [Tooltip("Pane shown once the window has taken damage but is not yet destroyed.")]
        public GameObject crackedPanePrefab;

        [Tooltip("Pane shown the moment the window is destroyed.")]
        public GameObject brokenPanePrefab;

        [Range(0.05f, 0.95f)]
        [Tooltip("Fraction of max health at or below which the cracked pane is shown.")]
        public float crackedAtHealthFraction = 0.5f;

        [Min(1f)]
        [Tooltip("Health the window's StructureHealth is set to on generation.")]
        public float maxHealth = 60f;

        [Min(1f)]
        [Tooltip("Structural damage required to break a window open. Deliberately lower than a door's 80.")]
        public float meleeBreakDamage = 15f;

        [Tooltip("Optional. Glass material for the shop-glass storefronts: no hole-bearing mesh variant of " +
                 "those pieces exists, so damage is shown by swapping the GLASS SUBMATERIAL in place and " +
                 "leaving the frame intact. Only the glass entry in the material array is touched, so the " +
                 "frame's material survives.")]
        public Material crackedGlassMaterial;

        [Tooltip("Optional. Glass material applied when a storefront is broken open.")]
        public Material brokenGlassMaterial;
    }

    /// <summary>
    ///     Everything a <see cref="BreakableWindow" /> is configured with, in one value. Exists so the
    ///     generator can hand the component a fully-formed configuration through
    ///     <see cref="BreakableWindow.Configure" /> instead of reaching into private serialized fields by
    ///     string from the editor assembly, which would break silently the first time a field is renamed.
    /// </summary>
    public struct BreakableWindowConfig
    {
        public GameObject ClosedPane;
        public Collider ApertureCollider;
        public GameObject CrackedPanePrefab;
        public GameObject BrokenPanePrefab;
        public Material CrackedGlassMaterial;
        public Material BrokenGlassMaterial;
        public float CrackedAtHealthFraction;
        public float MeleeBreakDamage;

        public static BreakableWindowConfig FromSettings(
            GameObject closedPane,
            Collider apertureCollider,
            BreakableWindowSettings settings) =>
            new()
            {
                ClosedPane = closedPane,
                ApertureCollider = apertureCollider,
                CrackedPanePrefab = settings != null ? settings.crackedPanePrefab : null,
                BrokenPanePrefab = settings != null ? settings.brokenPanePrefab : null,
                CrackedGlassMaterial = settings != null ? settings.crackedGlassMaterial : null,
                BrokenGlassMaterial = settings != null ? settings.brokenGlassMaterial : null,
                CrackedAtHealthFraction = settings != null ? settings.crackedAtHealthFraction : 0.5f,
                MeleeBreakDamage = settings != null ? settings.meleeBreakDamage : 15f
            };
    }
}
