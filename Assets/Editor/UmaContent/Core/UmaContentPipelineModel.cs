#if UNITY_EDITOR
// UmaContentPipelineModel.cs
// Stage identity, descriptors and the per-run context for the UMA content pipeline.
//
// Mirrors the World Builder contract (WorldBuildStageRegistry / WorldBuildStageDescriptor): a registry
// owns stage ORDER and HARD PREREQUISITES, stages themselves are thin, and a runner resolves the
// prerequisite closure for a target rather than running a range. See docs/uma-content-pipeline.md.

using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Identity of every stage. Order in the enum is NOT execution order - the registry is.</summary>
    public enum UmaContentStageId
    {
        Ingest,
        ValidateRig,
        EnsureFolderLayout,

        // Clothing family
        BuildSlot,
        AlignBindPoses,
        BuildOverlay,
        BuildRecipe,
        BuildItem,

        // Weapon family
        BuildWeaponItem,

        // Fitted-garment family (Meshy mesh -> decimate -> fit -> transfer weights -> slot)
        PrepMeshSource,
        DecimateMesh,
        FitToBody,
        TransferWeights,
        BuildFittedSlot,

        // Both families
        IconCapture,
        Register,
        Verify
    }

    /// <summary>Which family a run is for. Decides which branch of the DAG is walked.</summary>
    public enum UmaContentKind
    {
        Clothing,
        Weapon,

        /// <summary>
        ///     A garment that arrives as a BARE MESH - no armature, no weights, arbitrary scale. Runs
        ///     decimate -> fit -> transfer weights before the shared item stages, and never runs the
        ///     clothing branch's <c>BuildSlot</c>/<c>AlignBindPoses</c>: the fitted slot writes the race's
        ///     bind poses by construction, so there is nothing left to align.
        /// </summary>
        FittedGarment
    }

    /// <summary>How strictly a fitted garment must match the body surface.</summary>
    public enum UmaFitQuality
    {
        /// <summary>Reject a fit whose residual is above tolerance. The default for ordinary worn garments.</summary>
        Strict,

        /// <summary>
        ///     Accept a looser residual, for garments that legitimately stand well off the body - backpacks and
        ///     capes - where a tight residual is neither achievable nor wanted.
        /// </summary>
        Relaxed
    }

    /// <summary>Canonical description of one stage: what it is, what must precede it, what it writes.</summary>
    public sealed class UmaContentStageDescriptor
    {
        public UmaContentStageDescriptor(
            UmaContentStageId id,
            string displayName,
            UmaContentStageId[] hardPrerequisites,
            string[] outputs)
        {
            Id = id;
            DisplayName = displayName;
            HardPrerequisites = hardPrerequisites ?? System.Array.Empty<UmaContentStageId>();
            Outputs = outputs ?? System.Array.Empty<string>();
        }

        public UmaContentStageId Id { get; }

        public string DisplayName { get; }

        /// <summary>Dependency edges. These, not enum order, decide what must run first.</summary>
        public IReadOnlyList<UmaContentStageId> HardPrerequisites { get; }

        /// <summary>Artifact keys this stage produces, for reporting and for a future invalidate pass.</summary>
        public IReadOnlyList<string> Outputs { get; }
    }

    /// <summary>
    ///     One unit of pipeline work. Stages are THIN: they orchestrate, and hand real work to existing
    ///     tools (UMASlotProcessingUtil, InventoryIconRenderPipelineTool, UMAAssetIndexer) rather than
    ///     reimplementing them. A stage that fails sets <see cref="UmaContentContext.Failure" /> and the
    ///     runner stops, so a later stage never runs against a half-built item.
    /// </summary>
    public interface IUmaContentStage
    {
        UmaContentStageId Id { get; }

        void Execute(UmaContentContext context);
    }

    /// <summary>
    ///     Everything one pipeline run carries: what is being built, where it lives, and the report.
    ///     Passed through stages so a stage never has to re-derive paths or re-load the registry.
    /// </summary>
    public sealed class UmaContentContext
    {
        public UmaContentContext(UmaContentKind kind, string itemName, string category, string sourceRace)
        {
            Kind = kind;
            ItemName = itemName;
            Category = category;
            SourceRace = string.IsNullOrEmpty(sourceRace)
                ? UmaContentPipelineRegistry.PlayableRaces[0]
                : sourceRace;
            Report = new StringBuilder();
        }

        public UmaContentKind Kind { get; }

        /// <summary>
        ///     The colour this item is made in, applied as a UMA shared tint named
        ///     <see cref="UmaContentPipelineRegistry.TintColourName" /> rather than as a texture.
        ///     <para>
        ///     White is the identity for the multiply that produces the tint, so white means "no tint" and the
        ///     garment renders as whatever its albedo says. A colour variant sets a colour here and the SAME
        ///     mesh, slot and overlay serve every colour - the only per-variant assets are the recipe and the
        ///     item.
        ///     </para>
        /// </summary>
        public Color TintColour { get; set; } = Color.white;

        /// <summary>
        ///     Inbox FBX holding the bare mesh for a <see cref="UmaContentKind.FittedGarment" /> run. Distinct
        ///     from the clothing pipeline's inbox path because this mesh is expected to have NO armature, and
        ///     conflating the two is what would let a rigged garment slip down the wrong branch.
        /// </summary>
        public string MeshSourcePath { get; set; }

        /// <summary>
        ///     Target triangle count after decimation. Zero keeps the mesh as authored - only sensible for a
        ///     mesh that is already at budget.
        /// </summary>
        public int TriangleBudget { get; set; }

        /// <summary>
        ///     Metres the fitted garment should stand off the body. NaN means "use the per-slot default", which
        ///     is the normal case: clearance is a property of what the garment is, not of the run.
        /// </summary>
        public float ClearanceMetres { get; set; } = float.NaN;

        /// <summary>How strictly the fitted garment must match the body surface.</summary>
        public UmaFitQuality FitQuality { get; set; } = UmaFitQuality.Strict;

        /// <summary>Human-readable fit measurements, accumulated by the fit and transfer stages.</summary>
        public string FitReport { get; set; }

        /// <summary>
        ///     The analytic verdict on the fitted geometry, measured by <see cref="UmaFitAcceptance" /> in the fit
        ///     stage and enforced by the verify stage. Held here rather than re-measured there because the body
        ///     reference, surface query and clearance that produced it are all in scope in exactly one stage.
        /// </summary>
        public UmaFitAcceptance.Result FitAcceptance { get; set; }

        /// <summary>
        ///     The race the mesh was AUTHORED against - the body it was fitted to, and therefore the only
        ///     skeleton its bindposes can match.
        ///     <para>
        ///     This must be an input, not an assumption. Measured: HumanMale and HumanFemale differ in the
        ///     bindpose of ALL 19 bones a torso garment uses, because they are different bodies. UMA decides
        ///     whether a garment bone IS a body bone by comparing (name hash, bindpose) as a pair, so a
        ///     garment bound to one race's skeleton produces duplicate bones on the other - and a duplicated
        ///     bone is one no animation drives. There is no single alignment that serves both.
        ///     </para>
        /// </summary>
        public string SourceRace { get; }

        /// <summary>Item display name, e.g. "T-Shirt1". Drives folder and asset names.</summary>
        public string ItemName { get; }

        /// <summary>
        ///     The category folder. For clothing this is a UMA wardrobe slot; for weapons a
        ///     <c>WeaponCategory</c> name. Validated by the registry before any stage runs.
        /// </summary>
        public string Category { get; }

        public StringBuilder Report { get; }

        /// <summary>Absolute path the FBX was dropped into by the artist, if this run started from an inbox file.</summary>
        public string InboxSourcePath { get; set; }

        /// <summary>Project-relative folder the item's assets live in. Set by <c>EnsureFolderLayout</c>.</summary>
        public string ItemFolder { get; set; }

        /// <summary>Project-relative path of the imported model FBX inside the item folder.</summary>
        public string ModelAssetPath { get; set; }

        /// <summary>
        ///     The mesh carried between the fitted-garment stages: imported, then decimated, then fitted, then
        ///     weighted. Held on the context because each of those stages transforms it in memory and none of them
        ///     should have to re-derive it from an asset.
        /// </summary>
        public UnityEngine.Mesh WorkMesh { get; set; }

        /// <summary>Project-relative asset path of <see cref="WorkMesh" />, once a stage has persisted it.</summary>
        public string WorkMeshAssetPath { get; set; }

        /// <summary>
        ///     Skin weights sampled from the body for <see cref="WorkMesh" />. Held here rather than written into the
        ///     mesh because the garment has no bone list of its own until the slot exists, and the slot's list is
        ///     derived from the race skeleton - which speaks bone HASHES, the vocabulary this also uses.
        /// </summary>
        public Zombera.Editor.UmaWeightSet Weights { get; set; }

        // ---- artifacts, set by the stage that produces them and consumed by later stages.
        // Fully qualified because this file deliberately carries no UMA/Gameplay usings.

        public UMA.SlotDataAsset Slot { get; set; }

        public UMA.OverlayDataAsset Overlay { get; set; }

        public UMA.CharacterSystem.UMAWardrobeRecipe Recipe { get; set; }

        public Zombera.Inventory.ItemDefinition Item { get; set; }

        public Zombera.Data.ArmorData Armor { get; set; }

        public Zombera.Data.WeaponData Weapon { get; set; }

        public UnityEngine.Texture2D Icon { get; set; }

        /// <summary>Set by a stage that fails; the runner stops rather than cascading.</summary>
        public string Failure { get; set; }

        public bool Failed => !string.IsNullOrEmpty(Failure);

        /// <summary>Appends one report line, indented to the stage's own section.</summary>
        public void Line(string message) => Report.AppendLine("  " + message);

        /// <summary>Appends a stage heading.</summary>
        public void Section(string title)
        {
            Report.AppendLine();
            Report.AppendLine("--- " + title + " ---");
        }

        public void Fail(string message)
        {
            Failure = message;
            Report.AppendLine("  FAILED: " + message);
        }
    }

    /// <summary>
    ///     What one stage cost during one item's run.
    ///     <para>
    ///     Captured so the Item Pipeline window can show a per-step duration and a per-step failure count the
    ///     way the World Builder hub does, instead of only a total. It is recorded per item and aggregated by
    ///     the batch, because one batch run executes every stage once per item.
    ///     </para>
    /// </summary>
    public sealed class UmaStageTiming
    {
        public UmaStageTiming(UmaContentStageId stage, long milliseconds, bool ok, string message)
        {
            Stage = stage;
            Milliseconds = milliseconds;
            Ok = ok;
            Message = message;
        }

        public UmaContentStageId Stage { get; }

        public long Milliseconds { get; }

        public bool Ok { get; }

        /// <summary>The stage's failure message, or null when it succeeded.</summary>
        public string Message { get; }
    }

    /// <summary>
    ///     The outcome of ONE item's run, as data rather than as a formatted <c>EditorJobResult</c>.
    ///     <para>
    ///     The single-item path only ever needed a success string, so it built one inline. The Item Pipeline
    ///     runs MANY items inside one job and has to keep going when one fails, which means it needs to know
    ///     <em>which</em> item failed and why without parsing a log - hence a result object the batch can hold
    ///     in a list. Behaviour for the single-item path is unchanged: the same report text is produced and the
    ///     same file is written, it is just assembled from this instead of from the context directly.
    ///     </para>
    /// </summary>
    public sealed class ItemRunResult
    {
        public ItemRunResult(UmaContentKind kind, string category, string itemName, string inboxPath)
        {
            Kind = kind;
            Category = category;
            ItemName = itemName;
            InboxPath = inboxPath;
        }

        public UmaContentKind Kind { get; }

        public string Category { get; }

        public string ItemName { get; }

        /// <summary>Absolute path of the model this run ingested, or null when the run did not start from a file.</summary>
        public string InboxPath { get; }

        /// <summary>Null or empty means the item succeeded. Set for every failure, including pre-stage refusal.</summary>
        public string Error { get; set; }

        public bool Ok => string.IsNullOrEmpty(Error);

        /// <summary>Project-relative item folder, once <c>EnsureFolderLayout</c> has run.</summary>
        public string ItemFolder { get; set; }

        /// <summary>Stages the registry said this item needs, in registry order.</summary>
        public List<UmaContentStageId> Closure { get; } = new();

        /// <summary>How many of <see cref="Closure" /> actually ran before the item stopped.</summary>
        public int ExecutedCount { get; set; }

        /// <summary>One entry per stage that ran, in execution order. Aggregated by the batch.</summary>
        public List<UmaStageTiming> Timings { get; } = new();

        public string Report { get; set; } = string.Empty;

        /// <summary>The one-line summary the single-item path reports, preserved verbatim.</summary>
        public string Summary =>
            "executed " + ExecutedCount + " of " + Closure.Count + " stage(s); itemFolder=" +
            (ItemFolder ?? "(unset)");
    }
}
#endif
