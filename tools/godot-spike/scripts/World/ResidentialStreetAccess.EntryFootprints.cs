// The same rectangular landings and stair/ramp spans drive the streamed kit mesh, fence openings and planting exclusions.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    private readonly List<(Run Span,string Kind)> _entryFootprints=new();

    internal void ReserveExistingEntry(int building,BuildingEntryAccess entry)
    {
        ReserveEntrySpan(building,entry,entry.Threshold,entry.Out,entry.Landing,"doorLanding");
        ReserveEntrySpan(building,entry,entry.RunStart,entry.RunOut,entry.Run+entry.Toe,entry.Vehicle?"garageRamp":"doorSteps");
    }

    private void ReserveEntrySpan(int building,BuildingEntryAccess entry,Vector3 origin,Vector3 direction,float length,string kind)
    {
        if(length<=.001f)return;
        var start=new Vector2(origin.X,origin.Z);
        var outward=new Vector2(direction.X,direction.Z);
        var span=new Run(building,-1,start,start+outward*length,outward,entry.Width*.5f,entry.Vehicle);
        _entryFootprints.Add((span,kind));
        IndexSpan(span);
    }

    private static void WriteFootprint(BinaryWriter writer,Run span)
    {
        writer.Write(span.Building);
        writer.Write(span.Road);
        writer.Write(span.Vehicle);
        writer.Write(span.Start.X);writer.Write(span.Start.Y);
        writer.Write(span.Mouth.X);writer.Write(span.Mouth.Y);
        writer.Write(span.Out.X);writer.Write(span.Out.Y);
        writer.Write(span.HalfWidth);
    }

    internal void WriteAudit()
    {
        var filename=System.Environment.GetEnvironmentVariable("ZOMBERA_STREET_ACCESS_AUDIT");
        if(string.IsNullOrEmpty(filename))return;
        GD.Print($"[StreetAccessAudit] roadRuns={Runs.Count} alternateDoorWalks={AlternateDoorWalks}");
        using var paving=new StreamWriter(filename,false);
        var stem=Path.GetFileNameWithoutExtension(filename);
        using var all=new StreamWriter(Path.Combine(Path.GetDirectoryName(filename)??"",stem+"-footprints.tsv"),false);
        const string header="building\troad\tvehicle\tstart_x\tstart_z\tmouth_x\tmouth_z\thalf_width";
        paving.WriteLine(header);
        all.WriteLine(header+"\tkind");
        foreach(var run in Runs)
        {
            var row=AuditRow(run);
            paving.WriteLine(row);
            all.WriteLine(row+(run.Vehicle?"\tdriveway":"\tfootpath"));
        }
        foreach(var item in _entryFootprints)all.WriteLine(AuditRow(item.Span)+"\t"+item.Kind);
    }

    private static string AuditRow(Run r)=>FormattableString.Invariant($"{r.Building}\t{r.Road}\t{r.Vehicle}\t{r.Start.X:F4}\t{r.Start.Y:F4}\t{r.Mouth.X:F4}\t{r.Mouth.Y:F4}\t{r.HalfWidth:F3}");
}
