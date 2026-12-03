// Optional CSV evidence exercises the actual streamed city transforms, graded ground and walkable index.
using System;
using System.IO;
using System.Globalization;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private readonly string _entryReport = System.Environment.GetEnvironmentVariable("ZOMBERA_ENTRY_ACCESS_REPORT");
        private StreamWriter _entryWriter;
        private bool _wroteEntries;

        private void BeginEntryAudit()
        {
            if (_wroteEntries || string.IsNullOrWhiteSpace(_entryReport)) return;
            _entryWriter = new StreamWriter(_entryReport);
            _entryWriter.WriteLine("building,kit,vehicle,x,y,z,nx,nz,width,landing,run,length,rise,risers,footLeft,footCenter,footRight,walkError,sillGround,landGround,rawSill,lotGrade,doorCount,turn,actualFootError,clearance,landingBlocker,flightBlocker,walkwayClear");
        }

        private void RecordEntryAudit(int record, BuildingEntryAccess p, int doorCount)
        {
            if (_entryWriter is null) return;
            float error = 0f, footError = 0f;
            var foot = p.RunStart + p.RunOut * (p.Run + p.Toe);
            for (int i = -1; i <= 1; i++)
            {
                var point = foot + p.RunRight * (i * 0.5f * p.Width);
                p.TryHeight(point.X,point.Z,out float ownHeight);
                footError = MathF.Max(footError, MathF.Abs(ownHeight - _entryGround(point.X, point.Z)));
                if (!TryGetEntryAccessY(point.X, point.Z, p.Vehicle, out float y)) error = float.PositiveInfinity;
                else error = MathF.Max(error, MathF.Abs(y - _entryGround(point.X, point.Z)));
            }
            var land = p.Threshold + p.Out * p.Landing;
            float raw = _ground.Sample(p.Threshold.X,p.Threshold.Z);
            var grade = GodotTerrainAndWaterBuilder.ActiveGrader?.Grade(p.Threshold.X,p.Threshold.Z,raw) ?? raw;
            bool landingClear = EntryAreaClear(record, p.Threshold, p.Out, p.Width, p.Landing);
            int landingBlocker = _lastEntryBlocker;
            bool flightClear = EntryAreaClear(record, p.RunStart, p.RunOut, p.Width, p.Run + p.Toe);
            int flightBlocker = _lastEntryBlocker;
            float clearWidth = MathF.Min(p.Width,p.Vehicle ? 1.82f : 0.60f);
            bool walkClear = EntryAreaClear(record,p.Threshold,p.Out,clearWidth,p.Landing)
                && EntryAreaClear(record,p.RunStart,p.RunOut,clearWidth,p.Run+p.Toe);
            bool clear = landingClear && flightClear;
            _entryWriter.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{record},{_lib.Entries[_assign[record].Kit].Name},{p.Vehicle},{p.Threshold.X:F3},{p.Threshold.Y:F3},{p.Threshold.Z:F3},{p.Out.X:F5},{p.Out.Z:F5},{p.Width:F3},{p.Landing:F3},{p.Run:F3},{p.Length:F3},{p.Rise:F4},{p.Steps},{p.FootLeft:F4},{p.FootCenter:F4},{p.FootRight:F4},{error:F4},{_entryGround(p.Threshold.X,p.Threshold.Z):F4},{_entryGround(land.X,land.Z):F4},{raw:F4},{grade:F4},{doorCount},{p.RunOut.Dot(p.Right):F0},{footError:F4},{clear},{landingBlocker},{flightBlocker},{walkClear}"));
        }

        private void FinishEntryAudit()
        {
            if (_entryWriter is null) return;
            VerifyReverseEntryPlacement();
            _entryWriter.Dispose();
            _entryWriter = null;
            _wroteEntries = true;
        }
    }
}
