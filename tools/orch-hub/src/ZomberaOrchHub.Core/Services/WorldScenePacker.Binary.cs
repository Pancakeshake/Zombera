using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Zombera.World.Roads;

namespace ZomberaOrchHub.Services;

public sealed partial class WorldScenePacker
{
    private static byte[] BuildTerrainBin(
        float[] heights, byte[]? waterMask, int w, int h, float cell,
        float ox, float oz, float minY, float maxY, float seaLevel, int step)
    {
        int sw = (w - 1) / step + 1;
        int sh = (h - 1) / step + 1;
        bool hasWater = waterMask is not null && waterMask.Length >= w * h;
        var buf = new byte[40 + sw * sh * 4 + (hasWater ? sw * sh : 0)];
        Encoding.ASCII.GetBytes("ZWT1", buf.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)sw);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), (uint)sh);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(12, 4), cell * step);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(16, 4), ox - 0.5f * cell * (step - 1));
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(20, 4), oz - 0.5f * cell * (step - 1));
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(24, 4), minY);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(28, 4), maxY);
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(32, 4), seaLevel);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(36, 4), hasWater ? 1u : 0u);

        int hOff = 40;
        int wOff = 40 + sw * sh * 4;
        for (int j = 0; j < sh; j++)
        {
            int sj = Math.Min(j * step, h - 1);
            for (int i = 0; i < sw; i++)
            {
                int si = Math.Min(i * step, w - 1);
                int srcIdx = sj * w + si;
                int dstIdx = j * sw + i;
                BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(hOff + dstIdx * 4, 4), heights[srcIdx]);
                if (hasWater) buf[wOff + dstIdx] = waterMask![srcIdx];
            }
        }
        return buf;
    }

    private static (byte[] All, byte[] Major, byte[] Local) BuildRoadsBins(JsonElement root)
    {
        var buckets = new List<float>[] { new(32768), new(32768), new(32768), new(131072) };
        if (root.TryGetProperty("roads", out var roads) && roads.ValueKind == JsonValueKind.Array)
        {
            foreach (var rd in roads.EnumerateArray())
            {
                if (!rd.TryGetProperty("points", out var pts) || pts.ValueKind != JsonValueKind.Array) continue;
                int cls = ClassifyRoad(WorldSeedParser.GetStr(rd, "roadClass"));
                float minSq = cls switch { 0 => 9f, 1 => 16f, 2 => 25f, _ => 64f };
                AppendRoadPoints(pts, buckets[cls], minSq);
            }
        }

        var empty = new List<float>(0);
        var all = PackRoadBuckets(buckets[0], buckets[1], buckets[2], buckets[3]);
        var major = PackRoadBuckets(buckets[0], buckets[1], buckets[2], empty);
        var local = PackRoadBuckets(empty, empty, empty, buckets[3]);
        return (all, major, local);
    }

    private static byte[] BuildRoadRibbonsBin(
        List<RoadPolyline> roads, float[]? heights, int w, int h, float cell, float ox, float oz)
    {
        var segs = new List<float>(262144);
        for (int r = 0; r < roads.Count; r++)
        {
            var rd = roads[r];
            var pts = rd.pointsXZ;
            if (pts == null || pts.Count < 2) continue;
            int cls = ClassifyConditionedRoad(rd);
            float width = rd.widthMeters > 0.5f ? rd.widthMeters : cls switch { 0 => 12f, 1 => 9.5f, 2 => 7.5f, _ => 5.5f };
            float minSq = cls switch { 0 => 4f, 1 => 6f, 2 => 9f, _ => 12f };
            AppendConditionedRoadRibbonPoints(rd, segs, width, cls, minSq, heights, w, h, cell, ox, oz);
        }

        int segCount = segs.Count / 8;
        var buf = new byte[12 + segs.Count * 4];
        Encoding.ASCII.GetBytes("ZWR2", buf.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)segCount);
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), 8u);
        if (segs.Count > 0)
        {
            var bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(segs));
            bytes.CopyTo(buf.AsSpan(12, bytes.Length));
        }
        return buf;
    }

    private static int ClassifyConditionedRoad(RoadPolyline rd) => rd.roadClass switch
    {
        RoadClass.Highway => 0,
        RoadClass.Arterial => rd.widthMeters <= 8.2f ? 2 : 1,
        _ => 3
    };

    private static void AppendConditionedRoadRibbonPoints(
        RoadPolyline rd, List<float> list, float width, int cls, float minDistSq,
        float[]? heights, int w, int h, float cell, float ox, float oz)
    {
        var pts = rd.pointsXZ;
        int len = pts.Count;
        if (len < 2) return;
        float lx = 0, ly = 0, lz = 0;
        for (int i = 0; i < len; i++)
        {
            float x = pts[i].x, z = pts[i].y;
            float y = heights != null
                ? ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.Sample(heights, w, h, cell, ox, oz, x, z)
                : (rd.profileY != null && i < rd.profileY.Count ? rd.profileY[i] : 0f);
            if (i == 0) { lx = x; ly = y; lz = z; continue; }
            float dx = x - lx, dz = z - lz;
            if (i != len - 1 && (dx * dx + dz * dz) < minDistSq) continue;
            list.Add(lx); list.Add(ly + 0.14f); list.Add(lz);
            list.Add(x);  list.Add(y + 0.14f);  list.Add(z);
            list.Add(width); list.Add(cls);
            lx = x; ly = y; lz = z;
        }
    }

    private static byte[] PackRoadBuckets(List<float> b0, List<float> b1, List<float> b2, List<float> b3)
    {
        var arr = new[] { b0, b1, b2, b3 };
        int totalFloats = b0.Count + b1.Count + b2.Count + b3.Count;
        var buf = new byte[24 + totalFloats * 4];
        Encoding.ASCII.GetBytes("ZWR1", buf.AsSpan(0, 4));
        for (int c = 0; c < 4; c++)
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4 + c * 4, 4), (uint)(arr[c].Count / 6));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(20, 4), (uint)(totalFloats / 6));

        int off = 24;
        for (int c = 0; c < 4; c++)
        {
            if (arr[c].Count == 0) continue;
            var bytes = MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(arr[c]));
            bytes.CopyTo(buf.AsSpan(off, bytes.Length));
            off += bytes.Length;
        }
        return buf;
    }

    private static void AppendRoadPoints(JsonElement pts, List<float> list, float minDistSq)
    {
        int len = pts.GetArrayLength();
        if (len < 2) return;
        float lx = 0, ly = 0, lz = 0;
        bool hasLast = false;
        for (int i = 0; i < len; i++)
        {
            var p = pts[i];
            if (p.ValueKind != JsonValueKind.Array || p.GetArrayLength() < 3) continue;
            float x = p[0].GetSingle(), y = p[1].GetSingle(), z = p[2].GetSingle();
            if (!hasLast) { lx = x; ly = y; lz = z; hasLast = true; continue; }
            float dx = x - lx, dz = z - lz;
            if (i != len - 1 && (dx * dx + dz * dz) < minDistSq) continue;
            list.Add(lx); list.Add(ly + 0.35f); list.Add(lz);
            list.Add(x); list.Add(y + 0.35f); list.Add(z);
            lx = x; ly = y; lz = z;
        }
    }

    private static int ClassifyRoad(string cls) => cls switch
    {
        "Highway" => 0,
        "Arterial" => 1,
        "Collector" => 2,
        _ => 3
    };

    private static byte[] BuildBuildingsBin(
        JsonElement root, float[]? heights, int w, int hGrid, float cell, float ox, float oz, out double[]? focusCenter)
    {
        focusCenter = null;
        if (!root.TryGetProperty("buildings", out var bldgs) || bldgs.ValueKind != JsonValueKind.Array)
            return CreateEmptyPacked("ZWB2", 10);

        int count = bldgs.GetArrayLength();
        var buf = new byte[12 + count * 40];
        Encoding.ASCII.GetBytes("ZWB2", buf.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), 10u);

        int written = 0, off = 12;
        double sumX = 0, sumZ = 0;
        foreach (var b in bldgs.EnumerateArray())
        {
            if (!b.TryGetProperty("rect", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4) continue;
            float rx = r[0].GetSingle(), rz = r[1].GetSingle(), rw = r[2].GetSingle(), rd = r[3].GetSingle();
            if (rw <= 0.1f || rd <= 0.1f) continue;
            float cx = rx + rw * 0.5f, cz = rz + rd * 0.5f;
            float h = (float)Math.Max(2.5, WorldSeedParser.GetDouble(b, "heightMeters"));
            double rawYaw = WorldSeedParser.GetDouble(b, "yaw");
            float yawRad = (float)(Math.Abs(rawYaw) > Math.PI * 2.0 + 0.05 ? rawYaw * Math.PI / 180.0 : rawYaw);
            float dist = WorldSeedParser.GetInt(b, "district");
            float useId = ClassifyBuildingUse(WorldSeedParser.GetStr(b, "use"));
            float y = (float)WorldSeedParser.GetDouble(b, "y");
            float plinth = (float)Math.Max(0.0, Math.Max(
                WorldSeedParser.GetDouble(b, "plinthMeters"),
                WorldSeedParser.GetDouble(b, "footDropMeters")));
            if (heights != null)
            {
                float cy = ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.Sample(heights, w, hGrid, cell, ox, oz, cx, cz);
                float hw = rw * 0.45f, hd = rd * 0.45f;
                float y0 = ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.Sample(heights, w, hGrid, cell, ox, oz, cx - hw, cz - hd);
                float y1 = ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.Sample(heights, w, hGrid, cell, ox, oz, cx + hw, cz - hd);
                float y2 = ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.Sample(heights, w, hGrid, cell, ox, oz, cx - hw, cz + hd);
                float y3 = ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.Sample(heights, w, hGrid, cell, ox, oz, cx + hw, cz + hd);
                float maxY = MathF.Max(cy, MathF.Max(MathF.Max(y0, y1), MathF.Max(y2, y3)));
                float minY = MathF.Min(cy, MathF.Min(MathF.Min(y0, y1), MathF.Min(y2, y3)));
                y = maxY;
                plinth = MathF.Max(0.45f, maxY - minY + 0.4f);
            }

            WriteF(buf, off, cx); WriteF(buf, off + 4, y); WriteF(buf, off + 8, cz);
            WriteF(buf, off + 12, rw); WriteF(buf, off + 16, rd); WriteF(buf, off + 20, h);
            WriteF(buf, off + 24, yawRad); WriteF(buf, off + 28, dist);
            WriteF(buf, off + 32, useId); WriteF(buf, off + 36, plinth);
            off += 40;
            written++;
            sumX += cx; sumZ += cz;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)written);
        if (written > 0) focusCenter = [Math.Round(sumX / written, 1), Math.Round(sumZ / written, 1)];
        return written == count ? buf : buf[..(12 + written * 40)];
    }

    private static int ClassifyBuildingUse(string? rawUse) =>
        (rawUse ?? "").Trim().ToLowerInvariant() switch
        {
            "house" => 0,
            "store" => 1,
            "warehouse" => 2,
            "office" => 3,
            "servo" => 4,
            "supermarket" => 5,
            "school" => 6,
            "pub" => 7,
            "church" => 8,
            "fire station" => 9,
            "clinic" => 10,
            "post office" => 11,
            "pharmacy" => 12,
            "police" => 13,
            "substation" => 14,
            "hardware" => 15,
            "town hall" => 16,
            "library" => 17,
            "hospital" => 18,
            "park" => 19,
            "water tower" => 20,
            _ => 21
        };

    private static byte[] BuildLotsBin(JsonElement root, float[]? heights, int w, int hGrid, float cell, float ox, float oz)
    {
        if (!root.TryGetProperty("lots", out var lots) || lots.ValueKind != JsonValueKind.Array)
            return CreateEmptyPacked("ZWL1", 5);

        int count = lots.GetArrayLength();
        var buf = new byte[12 + count * 20];
        Encoding.ASCII.GetBytes("ZWL1", buf.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), 5u);

        int written = 0, off = 12;
        foreach (var l in lots.EnumerateArray())
        {
            if (!l.TryGetProperty("rect", out var r) || r.ValueKind != JsonValueKind.Array || r.GetArrayLength() < 4) continue;
            float rx = r[0].GetSingle(), rz = r[1].GetSingle(), rw = r[2].GetSingle(), rd = r[3].GetSingle();
            if (rw <= 0.1f || rd <= 0.1f) continue;
            float cx = rx + rw * 0.5f, cz = rz + rd * 0.5f;
            float y = heights != null
                ? ZomberaOrchHub.WorldSim.TerrainRoadLotGrader.Sample(heights, w, hGrid, cell, ox, oz, cx, cz)
                : (float)WorldSeedParser.GetDouble(l, "y");
            WriteF(buf, off, cx); WriteF(buf, off + 4, y); WriteF(buf, off + 8, cz);
            WriteF(buf, off + 12, rw); WriteF(buf, off + 16, rd);
            off += 20;
            written++;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)written);
        return written == count ? buf : buf[..(12 + written * 20)];
    }

    private static byte[] CreateEmptyPacked(string magic, uint stride)
    {
        var buf = new byte[12];
        Encoding.ASCII.GetBytes(magic, buf.AsSpan(0, 4));
        BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(8, 4), stride);
        return buf;
    }

    private static void WriteF(byte[] buf, int off, float v) =>
        BinaryPrimitives.WriteSingleLittleEndian(buf.AsSpan(off, 4), v);
}
