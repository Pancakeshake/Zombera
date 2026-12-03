// Authored bus-stop destinations and the conditioned curb positions selected for the active world.
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike;

public sealed partial class GodotWorldSceneData
{
    internal readonly record struct TransitSite(string Name, Vector2 Point, bool Urban);
    internal readonly List<TransitSite> TransitSites = new();
    internal List<CurbsideTransit.Stop> TransitStops { get; private set; } = new();
    internal readonly List<CurbsideTransit.Stop> TransitFrontages = new();
    private readonly Dictionary<Vector2I,List<CurbsideTransit.Stop>> _stopCells = new();

    internal string TransitFingerprint(LoadedWorldSimScene scene)
    {
        using var buffer=new MemoryStream();
        using var writer=new BinaryWriter(buffer,System.Text.Encoding.UTF8,true);
        foreach(var site in TransitSites)
        {
            writer.Write(site.Name); writer.Write(site.Point.X); writer.Write(site.Point.Y); writer.Write(site.Urban);
        }
        if (TransitSites.Count==0 && scene?.Cities!=null)
            foreach(var city in scene.Cities)
                if (city?.Settlement is { } s) { writer.Write(s.Name ?? ""); writer.Write(s.CenterX); writer.Write(s.CenterZ); }
        return Convert.ToHexString(SHA256.HashData(buffer.GetBuffer().AsSpan(0,(int)buffer.Length)));
    }

    private void ReadTransit(JsonElement root)
    {
        if (!root.TryGetProperty("sites", out var sites) || sites.ValueKind != JsonValueKind.Array) return;
        foreach (var site in sites.EnumerateArray())
        {
            if (!site.TryGetProperty("kind",out var type) || type.GetString() is not ("UrbanBusStop" or "BusStop")) continue;
            if (!site.TryGetProperty("x",out var x) || !site.TryGetProperty("z",out var z)) continue;
            if (!x.TryGetSingle(out float cx) || !z.TryGetSingle(out float cz) || !float.IsFinite(cx+cz)) continue;
            var name = site.TryGetProperty("name",out var n) ? n.GetString() : null;
            TransitSites.Add(new(name ?? "Bus stop", new Vector2(cx,cz), type.GetString()=="UrbanBusStop"));
        }
    }

    internal void BindTransit(List<CurbsideTransit.Stop> stops)
    {
        TransitStops = stops;
        _stopCells.Clear();
        TransitFrontages.Clear();
        foreach(var stop in stops)
        {
            TransitFrontages.Add(stop);
            TransitFrontages.AddRange(stop.Alternatives);
        }
        foreach (var stop in TransitFrontages)
        {
            var lo=TransitCell(stop.Curb-Vector2.One*9f); var hi=TransitCell(stop.Curb+Vector2.One*9f);
            for (int z=lo.Y;z<=hi.Y;z++)
            for (int x=lo.X;x<=hi.X;x++)
            {
                var key=new Vector2I(x,z);
                if (!_stopCells.TryGetValue(key,out var list)) _stopCells[key]=list=new();
                list.Add(stop);
            }
        }
    }

    internal bool InTransitStop(Vector2 point,float radius=0f)
    {
        var lo=TransitCell(point-Vector2.One*radius); var hi=TransitCell(point+Vector2.One*radius);
        for (int z=lo.Y;z<=hi.Y;z++)
        for (int x=lo.X;x<=hi.X;x++)
        {
            if (!_stopCells.TryGetValue(new Vector2I(x,z),out var stops)) continue;
            foreach(var stop in stops) if((!stop.Surveyed || stop.FittedDeck.HasValue) && stop.Contains(point,radius)) return true;
        }
        return false;
    }

    private static Vector2I TransitCell(Vector2 p)=>(Vector2I)(p/48f).Floor();

    internal float WithStreetDecks(float x,float z,float ground)
    {
        float y=WithBridgeDeck(x,z,ground);
        var p=new Vector2(x,z);
        if(!_stopCells.TryGetValue(TransitCell(p),out var stops))return y;
        foreach(var stop in stops)
        {
            if(!stop.FittedDeck.HasValue)continue;
            var delta=p-stop.Curb;
            float along=delta.Dot(stop.Forward), back=delta.Dot(stop.Outward);
            if(Math.Abs(along)<=CurbsideTransit.HalfLength && back>=0f && back<=CurbsideTransit.Depth)
                y=Math.Max(y,stop.Height(along,back));
        }
        return y;
    }
}
