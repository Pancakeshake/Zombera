#if UNITY_EDITOR
// LandscapingL3Probe.Report.Text.cs
// The human-readable half of the artifact: the .txt summary the Unity Queue reads plus the per-frame CSV.
// Split out of LandscapingL3Probe.Report.cs for the 500-line ceiling; the PASS/FAIL lines are still computed
// in the DTO half, so the summary cannot claim more than was measured.

using System.Globalization;
using System.IO;
using System.Text;

namespace Zombera.Editor.Landscaping
{
    public static partial class LandscapingL3Probe
    {
        private static void WriteFramesCsv(string dir)
        {
            var b = new StringBuilder();
            b.AppendLine("frame,frameMs,mainThreadMs,landscapingMs,pumpMs,probeMs,commitsQueued");
            for (var i = 0; i < _frames.Count; i++)
            {
                var f = _frames[i];
                b.Append(f.frame).Append(',')
                    .Append(F(f.frameMs)).Append(',')
                    .Append(F(f.mainThreadMs)).Append(',')
                    .Append(F(f.landscapingMs)).Append(',')
                    .Append(F(f.pumpMs)).Append(',')
                    .Append(F(f.probeMs)).Append(',')
                    .Append(f.commitsQueued).AppendLine();
            }

            File.WriteAllText(Path.Combine(dir, ProbeName + "-frames.csv"), b.ToString(),
                new UTF8Encoding(false));
        }

        private static string FormatSummary(LandscapingL3Report report)
        {
            var b = new StringBuilder();
            b.AppendLine("probe=" + report.probe);
            b.AppendLine("generatedUtc=" + report.generatedUtc);
            b.AppendLine("unityVersion=" + report.unityVersion);
            b.AppendLine("runId=" + (string.IsNullOrEmpty(report.runId) ? "<none>" : report.runId));
            b.AppendLine("outcome=" + report.outcome);
            b.AppendLine("error=" + report.error);
            b.AppendLine("errorPhase=" + report.errorPhase);
            b.AppendLine("errorStep=" + report.errorStep);
            b.AppendLine("errorStack=" + report.errorStack);
            b.AppendLine("guard=" + (string.IsNullOrEmpty(report.guard) ? "<none>" : report.guard) +
                         " guardCount=" + report.guardCount);
            AppendSessionLines(b, report);
            AppendMeasurementLines(b, report);
            AppendFactLines(b, report);
            b.AppendLine("navmesh=" + report.navmesh.status);
            b.AppendLine("restore=" + report.restore);
            b.AppendLine();
            for (var i = 0; i < report.passLines.Count; i++)
                b.AppendLine(report.passLines[i]);
            b.AppendLine();
            for (var i = 0; i < report.notes.Count; i++)
                b.AppendLine("note: " + report.notes[i]);
            return b.ToString();
        }

        private static void AppendSessionLines(StringBuilder b, LandscapingL3Report report)
        {
            b.AppendLine("tile=" + report.tile + " spot=" + report.spot +
                         " trigger=" + (report.session != null ? report.session.triggerPath : _triggerPath));
            b.AppendLine("worldOrigin=" + F(report.session.worldOriginX) + "," +
                         F(report.session.worldOriginZ) + " tilesPerSide=" + report.session.tilesPerSide +
                         " tileSizeMeters=" + F(report.session.tileSizeMeters));
            b.AppendLine("units=" + report.completedUnits + "/" + report.unitCount +
                         " passes=" + report.passes + " workers=" + report.workerCount);
            b.AppendLine("frames=" + report.frames + "/" + report.frameBudget +
                         " elapsedMs=" + F(report.digMs) + " frameCapHit=" + report.frameCapHit);
            b.AppendLine("alphamapLayers=" + report.alphamap.layers +
                         " alphaResolution=" + report.alphamap.resolution +
                         " dirt=" + (report.alphamap.dirtResolves ? "resolved" : "UNRESOLVED") +
                         " (index=" + (report.alphamap.paletteDirtIndex >= 0
                             ? report.alphamap.paletteDirtIndex.ToString(CultureInfo.InvariantCulture)
                             : report.alphamap.defaultDirtLayer.ToString(CultureInfo.InvariantCulture)) +
                         ", by=" + report.alphamap.resolvedBy + ")");
        }

        private static void AppendMeasurementLines(StringBuilder b, LandscapingL3Report report)
        {
            b.AppendLine("commitMs p50=" + F(report.commits.p50) + " p95=" + F(report.commits.p95) +
                         " max=" + F(report.commits.max) + " n=" + report.commits.count);
            // Where the commit p95 goes: the one engine call vs everything else inside the same write.
            b.AppendLine("commitBreakdown setHeightsDelayLodMs p50=" + F(report.commitSetHeights.p50) +
                         " p95=" + F(report.commitSetHeights.p95) +
                         " max=" + F(report.commitSetHeights.max) +
                         " | otherMs p50=" + F(report.commitOther.p50) +
                         " p95=" + F(report.commitOther.p95) +
                         " max=" + F(report.commitOther.max));
            // Beside the commit numbers so a timing gate can never be read without the profiler state.
            b.AppendLine("deepProfile=" + Bool(report.deepProfile));
            b.AppendLine("syncMs p50=" + F(report.syncs.p50) + " p95=" + F(report.syncs.p95) +
                         " max=" + F(report.syncs.max) + " n=" + report.syncs.count);
            b.AppendLine("paintMs p50=" + F(report.paints.p50) + " p95=" + F(report.paints.p95) +
                         " max=" + F(report.paints.max) + " n=" + report.paints.count);
            b.AppendLine("landscapingFrameMs p50=" + F(report.landscapingFrames.p50) +
                         " p95=" + F(report.landscapingFrames.p95) +
                         " max=" + F(report.landscapingFrames.max));
            b.AppendLine("mainThreadMs p50=" + F(report.mainThreadFrames.p50) +
                         " p95=" + F(report.mainThreadFrames.p95) +
                         " max=" + F(report.mainThreadFrames.max) +
                         " (measured here; harness run.json is authoritative)");
            b.AppendLine("frameMs p50=" + F(report.frameMs.p50) + " p95=" + F(report.frameMs.p95) +
                         " max=" + F(report.frameMs.max));
            b.AppendLine("collider maxLagFrames=" + report.colliderMaxLagFrames +
                         " maxLagMs=" + F(report.colliderMaxLagMs) +
                         " resolved=" + report.colliderResolved + "/" + report.colliderSamples +
                         " timeouts=" + report.colliderTimeouts);
            b.AppendLine("colliderDiag timeouts=" + report.colliderDiag.timeouts +
                         " oldMethodHit=" + (string.IsNullOrEmpty(report.colliderDiag.oldMethodHit)
                             ? "<none>"
                             : report.colliderDiag.oldMethodHit) +
                         " layer=" + report.colliderDiag.oldMethodLayer +
                         " oldMethodY=" + Num(report.colliderDiag.oldMethodY) +
                         " terrainColliderY=" + Num(report.colliderDiag.terrainColliderY) +
                         " expectedY=" + Num(report.colliderDiag.expectedY) +
                         " terrainDeltaM=" + Num(report.colliderDiag.terrainDeltaM) +
                         " misses=" + report.colliderDiag.terrainColliderMisses);
        }

        private static void AppendFactLines(StringBuilder b, LandscapingL3Report report)
        {
            b.AppendLine("save records=" + report.save.records + " payloadChars=" + report.save.payloadChars +
                         " revertedToBaseline=" + report.save.revertedToBaseline);
            b.AppendLine("runtimeCreatedByProbe=" + Bool(report.save.runtimeCreatedByProbe) +
                         " runtimeSource=" + (string.IsNullOrEmpty(report.save.runtimeSource)
                             ? "<none>"
                             : report.save.runtimeSource));
            b.AppendLine("runtimeInstancesInPlay=" + report.runtimeInstancesInPlay +
                         " runtimeInstancesAtSave=" + report.runtimeInstancesAtSave);
            b.AppendLine("runtimeAdoptedReapply=" + report.save.runtimeAdoptedReapply +
                         " tiles=" + report.save.runtimeReapplyTiles +
                         " 1mmEqual=" + report.save.runtimeReapplyEqual +
                         " maxAbsDiffM=" + F(report.save.runtimeReapplyMaxAbsDiffM) +
                         " error=" + (string.IsNullOrEmpty(report.save.runtimeReapplyError)
                             ? "<none>"
                             : report.save.runtimeReapplyError));
            b.AppendLine("postRestoreRebakeRequests=" + report.save.postRestoreRebakeRequests);
            b.AppendLine("hash afterDig=" + report.save.hashAfterDig +
                         " reverting=" + report.save.hashReverted +
                         " reapplied=" + report.save.hashReapplied +
                         " rawEqual=" + report.save.rawHashEqual +
                         " 1mmEqual=" + report.save.millimetreHashEqual +
                         " maxAbsDiffM=" + F(report.save.maxAbsDiffM));
            b.AppendLine("preHeightHash=" + report.hashes.preHeightHash +
                         " preAlphaHash=" + report.hashes.preAlphaHash +
                         " postHeightHash=" + report.hashes.postHeightHash +
                         " postAlphaHash=" + report.hashes.postAlphaHash +
                         " heightEqual=" + report.hashes.heightEqual +
                         " alphaEqual=" + report.hashes.alphaEqual +
                         " equal=" + report.hashes.equal);
            b.AppendLine("navmeshApi present=" + report.navmesh.apiPresent +
                         " service=" + report.navmesh.servicePresent +
                         " assembly=" + report.navmesh.serviceAssembly +
                         " signature=" + report.navmesh.apiSignature +
                         " digRequests=" + report.navmesh.digRebakeRequests);
        }

        private static string Num(float value) =>
            float.IsNaN(value) || value <= -1e8f
                ? "n/a"
                : value.ToString("F2", CultureInfo.InvariantCulture);

        private static string Bool(bool value) => value ? "true" : "false";
    }
}
#endif
