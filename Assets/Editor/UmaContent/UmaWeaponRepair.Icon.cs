#if UNITY_EDITOR
// UmaWeaponRepair.Icon.cs
// Icon resolution: move the sprite the item already has, or render one.
//
// MOVE FIRST, RENDER SECOND, and that ordering is the point. 50_Cal already has a wired, resolving
// inventoryIcon whose sprite is stranded in the legacy Assets/02_Shared/Art/InventoryIcons/Generated/ tree,
// while the canonical home - the one the melee weapons use - is <Item>/Icons/<Item>.png. Moving that sprite
// with AssetDatabase.MoveAsset preserves its GUID, so the ItemDefinition reference keeps resolving without
// the field being written at all, and no render is needed. Re-rendering would work too, and would be worse:
// it replaces an authored sprite with a generated one for no gain.
//
// The eight items whose inventoryIcon is {fileID: 0} have nothing to move and get one rendered.
//
// The capture source is the item's equippedVisualPrefab. For 50_Cal that is its own 50_Cal_Wrapper.prefab;
// for the other eight it is a prefab in the SHARED library under Assets/02_Shared/Prefabs/Systems/Weapons/,
// which is referenced by GUID from many places - so this tool only ever READS it.

using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Zombera.Inventory;

namespace Zombera.Editor
{
    public static partial class UmaWeaponRepair
    {
        /// <summary>
        ///     Baseline zoom for the FIRST probe render of an icon.
        ///     <para>
        ///     This is a starting point, not the answer: <see cref="RenderIconWithMeasuredFraming" /> measures
        ///     the result and corrects it, so this value only decides how many renders the loop needs. 2f
        ///     matches the tool's own weapons batch (<c>WeaponsBatchZoomInMultiplier</c>) and is a good seed
        ///     because it lands near the target for most assets - measured on Glock it gives 18% fill, so one
        ///     correction takes it to 72%.
        ///     </para>
        /// </summary>
        private const float IconZoom = 2f;

        private static bool _iconScenePrepared;
        private static string _iconSceneProblem;
        private static string _iconSceneActiveBefore;

        /// <summary>
        ///     Opens the dedicated icon render scene, ONCE, before the first icon is rendered.
        ///     <para>
        ///     WHY THIS IS REQUIRED, not a nicety: the rig renders against whatever scene is ACTIVE, so an
        ///     icon captured from a world scene has the terrain behind it. That would be merely ugly if it
        ///     were recoverable, but it is not - the idempotency guard keys on <c>Icons/&lt;Item&gt;.png</c>
        ///     existing, so a bad icon is locked in and the next run reports ALREADY REPAIRED.
        ///     </para>
        ///     <para>
        ///     WHY IT REFUSES ON UNSAVED WORK: Single mode unloads every other open scene, and a dirty scene is
        ///     the user's unsaved work. Clearing the flags first is what made that unload silent - the save
        ///     prompt was suppressed and the edits went with the scene - so a dirty scene is a named refusal and
        ///     the caller reports it and skips the icons. Nothing is saved. When nothing is dirty the switch
        ///     cannot prompt, and the caller reports the change rather than leaving it to be discovered.
        ///     </para>
        ///     <para>
        ///     Deliberately NOT <c>OpenOrCreateIconRenderScene</c>: that method calls
        ///     <c>SaveCurrentModifiedScenesIfUserWantsTo</c> (which prompts) and, when the scene is missing,
        ///     manufactures an empty one and saves it to disk. A repair job must not author a scene. A missing
        ///     scene is reported and the icons are skipped.
        ///     </para>
        /// </summary>
        private static bool EnsureIconScene(StringBuilder builder)
        {
            if (_iconScenePrepared)
                return string.IsNullOrEmpty(_iconSceneProblem);

            _iconScenePrepared = true;
            _iconSceneProblem = null;

            var scenePath = InventoryIconRenderPipelineTool.IconRenderSceneAssetPath;
            var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();

            if (string.Equals(active.path, scenePath, System.StringComparison.OrdinalIgnoreCase))
            {
                builder.AppendLine("  icon scene: already active (" + scenePath + ")");
                return true;
            }

            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
            {
                _iconSceneProblem = "the icon render scene does not exist at '" + scenePath +
                                    "'. Icons are SKIPPED rather than rendered against '" + active.path +
                                    "', because a wrong icon is locked in by the already-repaired guard. " +
                                    "Create it with Tools > Items > Inventory Icons > Open Or Create Icon " +
                                    "Render Scene, then re-run.";
                builder.AppendLine("  icon scene: ERROR " + _iconSceneProblem);
                return false;
            }

            // A DIRTY SCENE IS THE USER'S UNSAVED WORK, and Single mode unloads every other open scene. Clearing
            // the dirty flags here first is exactly what made that unload silent, so refuse instead and name what
            // holds the work. NOTE: a caller that cleared the flags BEFORE this call has already erased the
            // evidence - UmaWeaponRepair.Run does that for its own scene hygiene, and its pre-clear has to go
            // before this refusal can protect the job paths too.
            var dirty = DirtySceneNames();
            if (dirty != null)
            {
                _iconSceneProblem = "these scenes have unsaved changes: " + dirty + ". Opening '" + scenePath +
                                    "' in Single mode would UNLOAD them without saving, so icons are SKIPPED. " +
                                    "Save them and re-run, or open the icon scene yourself (Tools > Items > " +
                                    "Inventory Icons > Open Or Create Icon Render Scene). Nothing was changed.";
                builder.AppendLine("  icon scene: REFUSED " + _iconSceneProblem);
                return false;
            }

            var opened = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
            if (!opened.IsValid())
            {
                _iconSceneProblem = "EditorSceneManager.OpenScene returned an invalid scene for '" + scenePath + "'.";
                builder.AppendLine("  icon scene: ERROR " + _iconSceneProblem);
                return false;
            }

            _iconSceneActiveBefore = active.path;
            builder.AppendLine("  icon scene: opened '" + scenePath + "' (Single). The editor's open scene has " +
                               "CHANGED from '" + (string.IsNullOrEmpty(active.path) ? "(untitled)" : active.path) +
                               "'; nothing was saved, and re-open it from the Project window when done.");
            return true;
        }

        /// <summary>
        ///     Every loaded scene with unsaved changes, named, or null when there are none. A dirty flag is the
        ///     only evidence Unity keeps that a scene holds work which exists nowhere on disk, so this is the
        ///     check that decides whether a Single-mode open is safe.
        /// </summary>
        private static string DirtySceneNames()
        {
            StringBuilder names = null;
            var scenes = UnityEngine.SceneManagement.SceneManager.sceneCount;
            for (var i = 0; i < scenes; i++)
            {
                var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
                if (!scene.isLoaded || !scene.isDirty)
                    continue;

                names ??= new StringBuilder();
                if (names.Length > 0)
                    names.Append(", ");
                names.Append(string.IsNullOrEmpty(scene.path) ? scene.name + " (untitled)" : scene.path);
            }

            return names?.ToString();
        }

        /// <summary>
        ///     True when this item needs a RENDERED icon - no sprite at the target, and none to move there.
        ///     The job uses this to decide whether the scene switch is worth its side effect, so an item that
        ///     only reuses an existing icon (50_Cal) never disturbs the open scene.
        /// </summary>
        private static bool NeedsRenderedIcon(WeaponRepairPlan plan)
        {
            if (plan.AlreadyRepaired || WeaponRepairAssets.Exists(plan.TargetIconPath))
                return false;

            return !plan.Actions.Exists(a => a.Kind == WeaponRepairActionKind.MoveExistingIcon);
        }

        /// <summary>
        ///     Reports where icons will render and which items will need a render, WITHOUT opening anything.
        ///     Exists so the scene guarantee can be verified before a job runs - a probe that opened the scene
        ///     would itself be the side effect it is meant to check for.
        /// </summary>
        /// <param name="unused">
        ///     Ignored. The parameter exists only so <c>reflection-method-call</c> can invoke this method: it
        ///     always passes an explicit parameter list, so a zero-parameter method reports "Method not found".
        /// </param>
        public static string ReportIconScene(bool unused = false) => ReportIconScene();

        private static string ReportIconScene()
        {
            var scenePath = InventoryIconRenderPipelineTool.IconRenderSceneAssetPath;
            var builder = new StringBuilder();

            builder.AppendLine("icon render scene : " + scenePath);
            builder.AppendLine("scene asset found : " +
                               (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) != null
                                   ? "YES"
                                   : "NO  <-- icons will be SKIPPED, not rendered against the wrong backdrop"));
            builder.AppendLine("active scene now  : " +
                               UnityEngine.SceneManagement.SceneManager.GetActiveScene().path);
            builder.AppendLine("needs scene switch: " + (IconSceneSwitchRequired() ? "yes" : "no"));
            builder.AppendLine();
            builder.AppendLine("item                     needs-render  icon-to-move  action");
            for (var i = 0; i < Worklist.Length; i++)
            {
                var plan = BuildPlan(Worklist[i]);
                builder.AppendLine(plan.Entry.ItemName.PadRight(24) + " " +
                                   (NeedsRenderedIcon(plan) ? "yes" : "no").PadRight(12) + " " +
                                   (plan.Actions.Exists(a => a.Kind == WeaponRepairActionKind.MoveExistingIcon)
                                       ? "yes"
                                       : "no").PadRight(13) + " " +
                                   (plan.AlreadyRepaired ? "ALREADY REPAIRED" : "would render or move"));
            }

            return builder.ToString();
        }

        /// <summary>True when at least one worklist item will need a render, so the icon scene must be opened.</summary>
        private static bool IconSceneSwitchRequired()
        {
            for (var i = 0; i < Worklist.Length; i++)
            {
                if (NeedsRenderedIcon(BuildPlan(Worklist[i])))
                    return true;
            }

            return false;
        }

        /// <summary>
        ///     Opens the icon scene if this run needs it, exactly once. Shared by the job's pre-pass and by
        ///     <see cref="CaptureIcon" /> so the two can never disagree about whether the switch happened.
        ///     <para>
        ///     THE CALLER'S PLANS ANSWER THE QUESTION, so no plan is built here. A run already holds one plan
        ///     per item, built once by <c>BuildPlans</c>; the old body asked <see cref="IconSceneSwitchRequired" />,
        ///     which rebuilt a plan for EVERY worklist item - nine on any run, including a single-item one - to
        ///     re-derive an answer the caller already had.
        ///     </para>
        /// </summary>
        /// <param name="plans">
        ///     The plans this run will apply, one per entry. Null only from the icon-probe entry points, which
        ///     have no run in hand and therefore fall back to <see cref="IconSceneSwitchRequired" />.
        /// </param>
        private static bool PrepareIconScene(List<WeaponRepairPlan> plans, StringBuilder builder)
        {
            _iconScenePrepared = false;
            _iconSceneProblem = null;
            _iconSceneActiveBefore = null;

            var switchRequired = plans == null ? IconSceneSwitchRequired() : AnyItemNeedsRenderedIcon(plans);
            if (!switchRequired)
                return true;

            builder.AppendLine("-- icon scene --");
            var ok = EnsureIconScene(builder);
            builder.AppendLine();
            return ok;
        }

        /// <summary>Icon probes hold no run plans, so the worklist answers whether the switch is needed.</summary>
        private static bool PrepareIconScene(StringBuilder builder) => PrepareIconScene(null, builder);

        /// <summary>
        ///     Ensures <c>Icons/&lt;Item&gt;.png</c> exists and is wired into <c>inventoryIcon</c>. Returns
        ///     false only when the item would be left with no icon at all.
        /// </summary>
        private static bool CaptureIcon(WeaponRepairPlan plan, ItemDefinition item, StringBuilder builder)
        {
            if (ReuseIconAtTarget(plan, item, builder))
                return true;

            if (!EnsureIconScene(builder))
            {
                builder.AppendLine("  icon: skipped for this item - " + (_iconSceneProblem ?? "scene unavailable"));
                return KeepExistingIcon(plan, item, builder);
            }

            var prefab = ResolveIconSource(plan, item);
            if (prefab == null)
            {
                builder.AppendLine("  FAILED icon: no prefab to render from (equippedVisualPrefab is null and " +
                                   "no wrapper or model prefab was found under " + plan.TargetRoot + ").");
                return KeepExistingIcon(plan, item, builder);
            }

            // MEASURED framing, not predicted - see UmaWeaponRepair.Framing.cs for why the rig's
            // bounds-driven number cannot be trusted on these meshes. Probe renders land in a scratch folder
            // outside Assets/, so this icon is written exactly once, already correctly framed.
            var framed = RenderIconWithMeasuredFraming(prefab, plan.TargetIconPath, builder);
            if (!framed.Ok)
            {
                builder.AppendLine("  icon render failed: " + framed.Error);
                return KeepExistingIcon(plan, item, builder);
            }

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(plan.TargetIconPath);
            if (sprite == null)
            {
                builder.AppendLine("  icon render wrote a file that did not import as a Sprite: " +
                                   plan.TargetIconPath);
                return KeepExistingIcon(plan, item, builder);
            }

            item.inventoryIcon = sprite;
            EditorUtility.SetDirty(item);
            UmaScopedSave.Save(item);
            builder.AppendLine("  icon: captured " + plan.TargetIconPath + "  (source " +
                               AssetDatabase.GetAssetPath(prefab) + "; scene " +
                               UnityEngine.SceneManagement.SceneManager.GetActiveScene().path +
                               "; zoom=" + framed.Zoom.ToString("0.###") + " fill=" +
                               framed.Fill.ToString("P0") + ")");
            return true;
        }

        /// <summary>
        ///     Renders the icon UNCONDITIONALLY, overwriting whatever is at the target path. The only
        ///     deliberate overwrite in the tool, reachable only from the re-icon entry points: it replaces an
        ///     asset this tool generated at this exact path, which is the only way a badly framed icon can ever
        ///     be fixed, because the repair guard keys on that file existing.
        ///     <para>
        ///     Falls back to the item's existing sprite when the render fails, so a failed re-render leaves the
        ///     item with an icon rather than without one.
        ///     </para>
        /// </summary>
        private static bool CaptureIconForced(WeaponRepairPlan plan, ItemDefinition item, StringBuilder builder)
        {
            if (!EnsureIconScene(builder))
            {
                builder.AppendLine("  icon: skipped - " + (_iconSceneProblem ?? "scene unavailable"));
                return false;
            }

            var prefab = ResolveIconSource(plan, item);
            if (prefab == null)
            {
                builder.AppendLine("  FAILED icon: no prefab to render from for " + plan.Entry.ItemName + ".");
                return false;
            }

            // Rendered to the item's CANONICAL icon path, which is where its wired sprite already lives for an
            // already-repaired item - so the asset keeps its GUID and every reference to it keeps resolving.
            // The rig overwrites that one file, which is exactly the intent of an explicit re-icon.
            var output = string.IsNullOrEmpty(AssetDatabase.GetAssetPath(item.inventoryIcon))
                ? plan.TargetIconPath
                : AssetDatabase.GetAssetPath(item.inventoryIcon);

            // MEASURED framing, not predicted: the rig's bounds-driven framing is unreliable on these meshes
            // (see UmaWeaponRepair.Framing.cs for the measurements). The probe renders go to a scratch folder
            // outside Assets/, so the icon itself is written exactly once, correctly framed.
            var framed = RenderIconWithMeasuredFraming(prefab, output, builder);
            if (!framed.Ok)
            {
                builder.AppendLine("  FAILED icon render: " + framed.Error);
                return false;
            }

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(output);
            if (sprite == null)
            {
                builder.AppendLine("  FAILED icon: wrote a file that did not import as a Sprite: " + output);
                return false;
            }

            item.inventoryIcon = sprite;
            EditorUtility.SetDirty(item);
            UmaScopedSave.Save(item);
            builder.AppendLine("  icon: re-rendered " + output + "  (source " +
                               AssetDatabase.GetAssetPath(prefab) + "; scene " +
                               UnityEngine.SceneManagement.SceneManager.GetActiveScene().path +
                               "; zoom=" + framed.Zoom.ToString("0.###") + " fill=" +
                               framed.Fill.ToString("P0") + ")");
            return true;
        }

        /// <summary>
        ///     True when a sprite is already at the canonical icon path - normally because the planner queued a
        ///     <c>MoveExistingIcon</c> action that has now run.
        /// </summary>
        private static bool ReuseIconAtTarget(WeaponRepairPlan plan, ItemDefinition item, StringBuilder builder)
        {
            if (!WeaponRepairAssets.Exists(plan.TargetIconPath))
                return false;

            var existing = AssetDatabase.LoadAssetAtPath<Sprite>(plan.TargetIconPath);
            if (existing == null)
            {
                // Nothing is deleted and nothing is overwritten: a file that is not a Sprite is reported and
                // the item is left to fail its icon check rather than have the file replaced.
                builder.AppendLine("  icon: a file exists at " + plan.TargetIconPath +
                                   " but does not import as a Sprite. It is left exactly as it is; overwriting " +
                                   "it would be a delete.");
                return false;
            }

            item.inventoryIcon = existing;
            EditorUtility.SetDirty(item);
            UmaScopedSave.Save(item);
            builder.AppendLine("  icon: present at " + plan.TargetIconPath + " (reused, not re-rendered)");
            return true;
        }

        /// <summary>
        ///     The prefab to render. Preferred order: an equip prefab already in the item folder, a wrapper
        ///     prefab in <c>Wrappers/</c> (a marquee source that frames well), then whatever
        ///     <c>equippedVisualPrefab</c> points at.
        /// </summary>
        private static GameObject ResolveIconSource(WeaponRepairPlan plan, ItemDefinition item)
        {
            var inFolder = AssetDatabase.LoadAssetAtPath<GameObject>(
                plan.TargetRoot + "/" + plan.Entry.ItemName + ".prefab");
            if (inFolder != null)
                return inFolder;

            var wrapper = AssetDatabase.LoadAssetAtPath<GameObject>(
                plan.TargetRoot + "/Wrappers/" + plan.Entry.ItemName + "_Wrapper.prefab");
            if (wrapper != null)
                return wrapper;

            return item != null ? item.equippedVisualPrefab : null;
        }

        /// <summary>
        ///     Last resort before failing an item over its icon: relocate the sprite the item already points at,
        ///     wherever it lives, into the canonical location. This is the same move the planner would have
        ///     queued; it is repeated here because a render failure must not leave an item that is otherwise
        ///     fully repaired with no icon.
        /// </summary>
        private static bool KeepExistingIcon(WeaponRepairPlan plan, ItemDefinition item, StringBuilder builder)
        {
            if (item == null || item.inventoryIcon == null)
                return false;

            var existingPath = AssetDatabase.GetAssetPath(item.inventoryIcon);
            if (string.IsNullOrEmpty(existingPath) ||
                string.Equals(existingPath, plan.TargetIconPath, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (!WeaponRepairAssets.TryMove(existingPath, plan.TargetIconPath, "icon(fallback)", builder))
                return false;

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(plan.TargetIconPath);
            if (sprite == null)
                return false;

            item.inventoryIcon = sprite;
            EditorUtility.SetDirty(item);
            UmaScopedSave.Save(item);
            builder.AppendLine("  icon: reused the item's existing sprite " + existingPath + " -> " +
                               plan.TargetIconPath + " (render was unavailable)");
            return true;
        }
    }
}
#endif
