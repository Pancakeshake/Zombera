// Read-only PLAY-MODE probe for the roof cutaway: focus house, live/pooled chunks, shell renderer modes, hidden
// renderer counts, cutaway collider count, player home, raw-vs-filtered click raycast. Writes
// artifacts/house-interior/apply/view-probe.txt and view-shot.png; changes nothing.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.Systems;
using Zombera.World.City.Interiors;

namespace AgentScripts
{
    public static class HouseViewProbe
    {
        private const string OutDir = @"A:\Zombera\artifacts\house-interior\apply\";
        private const float ClickOffsetMetres = 1f;

        public static string Run()
        {
            var sb = new StringBuilder();
            var player = FindPlayer();
            var pos = player != null ? player.position : Vector3.zero;
            sb.AppendLine("player=" + (player != null ? player.name : "<none>") + " pos=" + pos.ToString("F2"));

            var inside = HouseRegistry.TryGetHouseAt(pos, out var handle);
            sb.AppendLine("insideHouse=" + inside + " id=" + handle.Id + " storeys=" + handle.StoreyCount);
            if (inside && HouseIdentity.TryGetHouse(handle.Id, out var identity))
            {
                sb.AppendLine("house=" + identity.name + " plan=" + (identity.Plan != null) +
                              " storeyChunks=" + (identity.Plan != null ? identity.Plan.StoreyChunks.Count : -1) +
                              " roofChunk=" + (identity.Plan != null && identity.Plan.RoofChunk != null));
                foreach (var r in identity.GetComponentsInChildren<Renderer>(true))
                    sb.AppendLine("  shell " + r.name + " mode=" + r.shadowCastingMode + " enabled=" + r.enabled);
            }

            var root = FindChunkRoot();
            var rootLabel = root != null ? (root.parent != null ? root.parent.name + "/" : "") + root.name : "<none>";
            sb.AppendLine("chunkRoot=" + rootLabel);
            if (root != null)
            {
                foreach (Transform chunk in root)
                {
                    var renderers = chunk.GetComponentsInChildren<Renderer>(false);
                    var mode = renderers.Length > 0 ? renderers[0].shadowCastingMode.ToString() : "-";
                    sb.AppendLine("  chunk " + chunk.name + " active=" + chunk.gameObject.activeSelf + " renderers=" +
                                  renderers.Length + " mode0=" + mode);
                }
            }

            AppendHidden(sb, player);
            try { sb.AppendLine("cutawayColliders=" + HouseCutawayRaycastFilter.CutAwayCount); }
            catch (Exception e) { sb.AppendLine("cutawayColliders=n/a: " + Reason(e)); }
            AppendClick(sb, player);
            AppendPlayerHome(sb);

            ScreenCapture.CaptureScreenshot(OutDir + "view-shot.png");
            sb.AppendLine("screenshot queued -> view-shot.png");
            System.IO.File.WriteAllText(OutDir + "view-probe.txt", sb.ToString());
            return sb.ToString();
        }

        private static void AppendHidden(StringBuilder sb, Transform focus)
        {
            try
            {
                var forceOff = 0;
                var shadowsOnly = 0;
                var hasSource = false;
                if (TryGetFocusIdentity(focus, out var identity))
                {
                    hasSource = true;
                    CountHidden(identity.GetComponentsInChildren<Renderer>(true), ref forceOff, ref shadowsOnly);
                }

                var chunks = FindChunkRoot();
                if (chunks != null)
                {
                    hasSource = true;
                    CountHidden(chunks.GetComponentsInChildren<Renderer>(true), ref forceOff, ref shadowsOnly);
                }
                if (!hasSource) { sb.AppendLine("hidden: n/a: no focus house or chunk root"); return; }
                sb.AppendLine("hidden: forceRenderingOff=" + forceOff + " shadowsOnly=" + shadowsOnly);
            }
            catch (Exception e) { sb.AppendLine("hidden: n/a: " + Reason(e)); }
        }

        private static void CountHidden(Renderer[] renderers, ref int forceOff, ref int shadowsOnly)
        {
            for (var i = 0; i < renderers.Length; i++)
            {
                var renderer = renderers[i];
                if (renderer == null) continue;
                if (renderer.forceRenderingOff) forceOff++;
                if (renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly) shadowsOnly++;
            }
        }

        private static void AppendClick(StringBuilder sb, Transform focus)
        {
            try
            {
                var camera = Camera.main;
                if (camera == null) { AppendClickNa(sb, "no Camera.main"); return; }
                if (focus == null) { AppendClickNa(sb, "no focus unit"); return; }
                var footY = focus.position.y;
                var screen = camera.WorldToScreenPoint(ResolveClickPoint(focus.position));
                if (screen.z <= 0f) { AppendClickNa(sb, "focus point behind the camera"); return; }

                var ray = camera.ScreenPointToRay(screen);
                var mask = MovementGroundingSettings.Active.ResolveGroundMask();
                var distance = Mathf.Max(1f, camera.farClipPlane);
                var rawHit = Physics.Raycast(ray, out var raw, distance, mask, QueryTriggerInteraction.Ignore);
                var rawLine = ClickLine("click raw", rawHit, raw.collider, raw.point.y, footY);
                var filteredHit = MovementDestinationResolver.TryRaycastIgnoringCutaway(
                    ray, distance, mask, out var filtered);
                var filteredLine = ClickLine("click filtered", filteredHit, filtered.collider, filtered.point.y, footY);
                sb.AppendLine(rawLine);
                sb.AppendLine(filteredLine);
            }
            catch (Exception e) { AppendClickNa(sb, Reason(e)); }
        }

        private static void AppendClickNa(StringBuilder sb, string reason) =>
            sb.AppendLine("click raw: n/a: " + reason).AppendLine("click filtered: n/a: " + reason);

        private static string ClickLine(string label, bool hit, Collider collider, float hitY, float footY)
        {
            var path = hit ? PathOf(collider) : "<miss>";
            var y = hit ? hitY.ToString("F2", CultureInfo.InvariantCulture) : "-";
            return label + ": " + path + " y=" + y +
                   " footY=" + footY.ToString("F2", CultureInfo.InvariantCulture);
        }

        /// <summary>Foot position moved 1 m toward the house centre, but only while that point stays inside.</summary>
        private static Vector3 ResolveClickPoint(Vector3 foot)
        {
            if (!HouseRegistry.TryGetHouseAt(foot, out var handle) || handle.Instance == null) return foot;
            var centre = handle.WorldBounds.center;
            var toward = new Vector3(centre.x - foot.x, 0f, centre.z - foot.z);
            if (toward.sqrMagnitude < 0.0001f) return foot;
            var candidate = foot + toward.normalized * ClickOffsetMetres;
            return handle.Instance.ContainsWorld(candidate, 0f, out _) ? candidate : foot;
        }

        private static void AppendPlayerHome(StringBuilder sb)
        {
            try
            {
                if (!HouseRegistry.TryGetPlayerHome(out var houseId)) { sb.AppendLine("playerHome: none"); return; }
                var key = HouseRegistry.GetHouseSaveKey(houseId);
                sb.AppendLine("playerHome: id=" + houseId + " key=" + (string.IsNullOrEmpty(key) ? "<empty>" : key));
            }
            catch (Exception e) { sb.AppendLine("playerHome: n/a: " + Reason(e)); }
        }

        private static bool TryGetFocusIdentity(Transform focus, out HouseIdentity identity)
        {
            identity = null;
            return focus != null
                   && HouseRegistry.TryGetHouseAt(focus.position, out var handle)
                   && HouseIdentity.TryGetHouse(handle.Id, out identity);
        }

        private static Transform FindChunkRoot()
        {
            var root = GameObject.Find("RuntimeWorldSystems/HouseInteriorChunks");
            if (root == null) root = GameObject.Find("HouseInteriorChunks");
            return root != null ? root.transform : null;
        }

        private static string PathOf(Collider collider)
        {
            if (collider == null) return "<null>";
            var parts = new List<string>(8);
            for (var current = collider.transform; current != null; current = current.parent)
                parts.Add(current.name);
            parts.Reverse();
            return string.Join("/", parts);
        }

        private static string Reason(Exception e) =>
            (e.GetType().Name + ": " + e.Message).Replace('\r', ' ').Replace('\n', ' ');

        private static Transform FindPlayer()
        {
            var units = UnityEngine.Object.FindObjectsByType<UnitController>(
                FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var u in units)
                if (u != null && u.Role == UnitRole.Player) return u.transform;
            return null;
        }
    }
}
