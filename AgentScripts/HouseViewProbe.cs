// Read-only PLAY-MODE probe for the roof cutaway: reports which house the focus unit is in, the live interior chunks
// (name, active, shadow mode), the focus house's shell renderer modes, and queues one Game-view screenshot.
// Writes artifacts/house-interior/apply/view-probe.txt and view-shot.png; changes nothing.

using System.Globalization;
using System.Text;
using UnityEngine;
using Zombera.Characters;
using Zombera.Interiors;
using Zombera.World.City.Interiors;

namespace AgentScripts
{
    public static class HouseViewProbe
    {
        private const string OutDir = @"A:\Zombera\artifacts\house-interior\apply\";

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

            var root = GameObject.Find("HouseInteriorChunks");
            sb.AppendLine("chunkRoot=" + (root != null ? root.transform.parent.name + "/" + root.name : "<none>"));
            if (root != null)
            {
                foreach (Transform chunk in root.transform)
                {
                    var renderers = chunk.GetComponentsInChildren<Renderer>(false);
                    var mode = renderers.Length > 0 ? renderers[0].shadowCastingMode.ToString() : "-";
                    sb.AppendLine("  chunk " + chunk.name + " active=" + chunk.gameObject.activeSelf + " renderers=" +
                                  renderers.Length + " mode0=" + mode);
                }
            }

            ScreenCapture.CaptureScreenshot(OutDir + "view-shot.png");
            sb.AppendLine("screenshot queued -> view-shot.png");
            System.IO.File.WriteAllText(OutDir + "view-probe.txt", sb.ToString());
            return sb.ToString();
        }

        private static Transform FindPlayer()
        {
            var units = Object.FindObjectsByType<UnitController>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            foreach (var u in units)
                if (u != null && u.Role == UnitRole.Player) return u.transform;
            return null;
        }
    }
}
