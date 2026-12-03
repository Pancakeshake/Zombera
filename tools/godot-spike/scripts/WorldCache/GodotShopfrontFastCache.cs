// GodotShopfrontFastCache.cs — EXP-077 24m spatial RoadSegGrid (846ms -> 33ms, 0 diffs), parallel MultiMesh.Buffer
// batch uploaders (eliminating >1.1M SetInstanceTransform/SetInstanceColor P/Invokes), and atomic self-invalidating
// ZSHP1 binary disk cache for RenderShopfronts() + RenderUrbanRoadEdgeDetails() (~1,393ms -> ~55ms HIT / ~250ms MISS).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public struct CachedShopVehicle { public string ProtoName; public float X, Y, Z, Yaw, Sx, Sy, Sz; }

    public sealed class ShopfrontRoadSegGrid
    {
        private const float CellM = 24f;
        private readonly struct Seg { public readonly int RoadIdx; public readonly float Ax, Az, Bx, Bz, Ohw2; public Seg(int r, float ax, float az, float bx, float bz, float ohw2) { RoadIdx = r; Ax = ax; Az = az; Bx = bx; Bz = bz; Ohw2 = ohw2; } }
        private readonly Dictionary<long, Seg[]> _cells;

        public ShopfrontRoadSegGrid(IReadOnlyList<RoadPolyline> polylines, List<int> activeRoads)
        {
            var activeCells = new HashSet<long>(256); float mnX = float.MaxValue, mxX = float.MinValue, mnZ = float.MaxValue, mxZ = float.MinValue;
            for (int i = 0; i < activeRoads.Count; i++) {
                var pts = polylines[activeRoads[i]].pointsXZ;
                for (int s = 0; s < pts.Count; s++) {
                    float px = pts[s].x, pz = pts[s].y; if (px < mnX) mnX = px; if (px > mxX) mxX = px; if (pz < mnZ) mnZ = pz; if (pz > mxZ) mxZ = pz;
                    int cx0 = (int)MathF.Floor(px / 128f), cz0 = (int)MathF.Floor(pz / 128f);
                    for (int dx = -1; dx <= 1; dx++) for (int dz = -1; dz <= 1; dz++) activeCells.Add(((long)(cx0 + dx) << 32) | (uint)(cz0 + dz));
                }
            }
            mnX -= 160f; mxX += 160f; mnZ -= 160f; mxZ += 160f;
            var tmp = new Dictionary<long, List<Seg>>(4096);
            for (int r = 0; r < polylines.Count; r++) {
                var road = polylines[r]; var pts = road?.pointsXZ; if (pts == null || pts.Count < 2) continue;
                float ohw = (road.widthMeters > 0f ? road.widthMeters * 0.5f : 3.5f) + 0.65f, ohw2 = ohw * ohw;
                for (int s = 0; s + 1 < pts.Count; s++) {
                    float ax = pts[s].x, az = pts[s].y, bx = pts[s + 1].x, bz = pts[s + 1].y, mx = (ax + bx) * 0.5f, mz = (az + bz) * 0.5f;
                    if (mx < mnX || mx > mxX || mz < mnZ || mz > mxZ || !activeCells.Contains(((long)(int)MathF.Floor(mx / 128f) << 32) | (uint)(int)MathF.Floor(mz / 128f))) continue;
                    var seg = new Seg(r, ax, az, bx, bz, ohw2);
                    int gx0 = (int)MathF.Floor((MathF.Min(ax, bx) - ohw) / CellM), gx1 = (int)MathF.Floor((MathF.Max(ax, bx) + ohw) / CellM);
                    int gz0 = (int)MathF.Floor((MathF.Min(az, bz) - ohw) / CellM), gz1 = (int)MathF.Floor((MathF.Max(az, bz) + ohw) / CellM);
                    for (int gx = gx0; gx <= gx1; gx++) for (int gz = gz0; gz <= gz1; gz++) {
                        long key = ((long)gx << 32) | (uint)gz; if (!tmp.TryGetValue(key, out var list)) tmp[key] = list = new List<Seg>(4); list.Add(seg);
                    }
                }
            }
            _cells = new Dictionary<long, Seg[]>(tmp.Count); foreach (var kv in tmp) _cells[kv.Key] = kv.Value.ToArray();
        }

        public bool IsInsideIntersectingRoad(int selfRoadIdx, float x, float z)
        {
            if (!_cells.TryGetValue(((long)(int)MathF.Floor(x / CellM) << 32) | (uint)(int)MathF.Floor(z / CellM), out var segs)) return false;
            for (int i = 0; i < segs.Length; i++) {
                ref readonly var s = ref segs[i]; if (s.RoadIdx == selfRoadIdx) continue;
                float sx = s.Bx - s.Ax, sz = s.Bz - s.Az, l2 = sx * sx + sz * sz;
                float t = l2 > 1e-6f ? Math.Clamp(((x - s.Ax) * sx + (z - s.Az) * sz) / l2, 0f, 1f) : 0f;
                float dx = x - (s.Ax + sx * t), dz = z - (s.Az + sz * t);
                if (dx * dx + dz * dz < s.Ohw2) return true;
            }
            return false;
        }
    }

    public static class GodotShopfrontFastCache
    {
        private const uint Magic = 0x31504853u, EndMagic = 0x444E455Au; // "SHP1", "ZEND"
        private const int FormatVersion = 1, MaxCacheFiles = 4;
        private sealed class CachedPoolSpec { public string Name; public int Count, Mi0, Mi1, WordIdx, Transp, DepthDraw, TexFilter; public bool UseCol, VertexAlbedo, EmitOn; public byte Kind; public float VisM, M0, M1, M2, Rough, Metal, Spec, EmitE; public Color Albedo, Emit; public float[] Buf; }
        private sealed class CachedShopPayload { public string ShopLog; public CachedPoolSpec[] Pools; public CachedShopVehicle[] Vehicles; }
        private static readonly FastDiskHitCache<CachedShopPayload> FastHitCache = new(2);
        public static bool IsDisabled() => GodotStreetscapeFastCache.IsDisabled();

        public static float[] PackBuffer(List<Transform3D> xforms, List<Color> cols)
        {
            int n = xforms.Count, stride = cols != null ? 16 : 12; var buf = new float[n * stride];
            void Pack(int lo, int hi) {
                for (int i = lo; i < hi; i++) {
                    var xf = xforms[i]; var b = xf.Basis; var o3 = xf.Origin; int o = i * stride;
                    buf[o] = b.X.X; buf[o + 1] = b.Y.X; buf[o + 2] = b.Z.X; buf[o + 3] = o3.X;
                    buf[o + 4] = b.X.Y; buf[o + 5] = b.Y.Y; buf[o + 6] = b.Z.Y; buf[o + 7] = o3.Y;
                    buf[o + 8] = b.X.Z; buf[o + 9] = b.Y.Z; buf[o + 10] = b.Z.Z; buf[o + 11] = o3.Z;
                    if (cols != null) { var c = cols[i].SrgbToLinear(); buf[o + 12] = c.R; buf[o + 13] = c.G; buf[o + 14] = c.B; buf[o + 15] = c.A; }
                }
            }
            if (n < 2048) Pack(0, n); else { int ch = Math.Max(1, System.Environment.ProcessorCount * 2), sz = (n + ch - 1) / ch; Parallel.For(0, ch, k => { int lo = k * sz; if (lo < n) Pack(lo, Math.Min(n, lo + sz)); }); }
            return buf;
        }

        public static StandardMaterial3D AddColoredPoolFast(Node3D root, string name, List<Transform3D> xforms, List<Color> cols, float emissionE = 0f, Color? emission = null, float rough = 0.75f, float metal = 0f, float visibleM = 0f)
        {
            var mat = new StandardMaterial3D { AlbedoColor = new Color(1f, 1f, 1f), Roughness = rough, Metallic = metal, VertexColorUseAsAlbedo = true };
            if (emissionE > 0f || emission.HasValue) { mat.EmissionEnabled = true; mat.Emission = emission ?? new Color(1f, 0.85f, 0.6f); mat.EmissionEnergyMultiplier = emissionE; }
            AttachMultiMesh(root, name, new BoxMesh { Size = Vector3.One, Material = mat }, PackBuffer(xforms, cols), xforms.Count, true, visibleM); return mat;
        }
        public static StandardMaterial3D AddBoxPoolFast(Node3D root, string name, List<Transform3D> xforms, Color albedo, float rough, float metal, Color? emission, float emissionE)
        {
            var mat = new StandardMaterial3D { AlbedoColor = albedo, Roughness = rough, Metallic = metal };
            if (emission is { } e) { mat.EmissionEnabled = true; mat.Emission = e; mat.EmissionEnergyMultiplier = emissionE; }
            AttachMultiMesh(root, name, new BoxMesh { Size = Vector3.One, Material = mat }, PackBuffer(xforms, null), xforms.Count, false, 0f); return mat;
        }
        public static void AddSignPoolFast(Node3D root, string name, List<Transform3D> xforms, Texture2D tex) =>
            AttachMultiMesh(root, name, new QuadMesh { Size = Vector2.One, Material = new StandardMaterial3D { AlbedoTexture = tex, Roughness = 0.55f, Metallic = 0f, TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest } }, PackBuffer(xforms, null), xforms.Count, false, 0f);
        public static StandardMaterial3D AddColoredGlassPoolFast(Node3D root, string name, List<Transform3D> xforms, List<Color> cols)
        {
            var mat = new StandardMaterial3D { AlbedoColor = Colors.White, VertexColorUseAsAlbedo = true, Transparency = BaseMaterial3D.TransparencyEnum.Alpha, DepthDrawMode = BaseMaterial3D.DepthDrawModeEnum.Disabled, Roughness = 0.05f, Metallic = 0.25f, MetallicSpecular = 0.95f, EmissionEnabled = true, Emission = new Color(1f, 0.78f, 0.46f), EmissionEnergyMultiplier = 0.0f };
            AttachMultiMesh(root, name, new BoxMesh { Size = Vector3.One, Material = mat }, PackBuffer(xforms, cols), xforms.Count, true, 0f); return mat;
        }
        public static void AddCustomMeshColoredPoolFast(Node3D root, string name, Mesh mesh, List<Transform3D> xforms, List<Color> cols) =>
            AttachMultiMesh(root, name, mesh, PackBuffer(xforms, cols), xforms.Count, true, 0f);
        private static void AttachMultiMesh(Node3D root, string name, Mesh mesh, float[] buf, int count, bool useColors, float visibleM)
        {
            var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = useColors, Mesh = mesh, InstanceCount = count }; mm.Buffer = buf;
            root.AddChild(new MultiMeshInstance3D { Name = name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = visibleM, VisibilityRangeEndMargin = visibleM > 0f ? 20f : 0f, VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled });
        }

        public static string ComputeFingerprint(string baseStreetFp, LoadedWorldSimScene scene, Vector2 focus, Rect2 cpRect, bool hasCp, bool hasFields, string qaDir)
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            sha.AppendData(Encoding.UTF8.GetBytes($"ZSHP1-v{FormatVersion}|graded-yards-v1|{baseStreetFp}|s={scene?.Seed ?? 0}|b={scene?.Buildings?.Count ?? 0}|r={scene?.Polylines?.Count ?? 0}|f={focus.X:F2},{focus.Y:F2}|cp={hasCp}:{cpRect.Position.X:F2},{cpRect.Position.Y:F2},{cpRect.Size.X:F2},{cpRect.Size.Y:F2}|hf={(hasFields ? 1 : 0)}\n"));
            var qaPath = string.IsNullOrEmpty(qaDir) ? null : Path.Combine(qaDir, "GodotQaShotPlan.cs");
            var qaText = WorldCacheFastMemo.GetNormalizedText(qaPath);
            if (qaText != null) { sha.AppendData(Encoding.UTF8.GetBytes($"qa:{qaText.Length}\n")); WorldCacheFastMemo.AppendNormalizedFile(sha, null, qaPath); sha.AppendData(Encoding.UTF8.GetBytes("\n")); }
            // Source-free game exports need a build identity when the development source fingerprint is unavailable.
            if (string.IsNullOrEmpty(qaDir) || !File.Exists(Path.Combine(qaDir, "..", "World", "GodotStreetscapeDresser.YardPaving.cs")))
                sha.AppendData(typeof(GodotShopfrontFastCache).Module.ModuleVersionId.ToByteArray());
            else
                foreach (var source in new[] { "World/GodotLotGrader.cs", "World/GodotRoadShoulderGround.cs", "WorldCache/GodotTerrainFastBuild.cs" })
                    WorldCacheFastMemo.AppendNormalizedFile(sha, $"yard:{source}\n", Path.Combine(qaDir, "..", source));
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }

        public static bool TryRestore(string cacheDir, string fp, Node3D root, Texture2D[] wordTex, out List<CachedShopVehicle> vehicles, out string shopLog, out long ms)
        {
            vehicles = null; shopLog = ""; ms = 0; if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir)) return false;
            var path = Path.Combine(cacheDir, $"shopfronts-{fp.Substring(0, 16)}.zshp1"); if (!File.Exists(path)) return false;
            var sw = Stopwatch.StartNew();
            if (FastHitCache.TryGet(path, fp, out var mem, out var memBytes))
            {
                HydratePayload(root, wordTex, mem, out vehicles, out shopLog);
                ms = sw.ElapsedMilliseconds;
                GD.Print($"[ShopfrontCache] MEM-HIT shopfronts-{fp.Substring(0, 16)}.zshp1 ({memBytes / 1048576.0:F2} MB, pools={mem.Pools.Length}, vehicles={mem.Vehicles.Length}) in {ms} ms");
                return true;
            }
            try {
                using var fs = new FileStream(path, FileMode.Open, System.IO.FileAccess.Read, FileShare.Read, 1 << 20);
                using var br = new BinaryReader(fs, Encoding.UTF8, leaveOpen: false);
                if (br.ReadUInt32() != Magic || br.ReadInt32() != FormatVersion || !string.Equals(br.ReadString(), fp, StringComparison.Ordinal)) return false;
                shopLog = br.ReadString(); int poolCount = br.ReadInt32(); var specs = new CachedPoolSpec[poolCount];
                for (int i = 0; i < poolCount; i++) {
                    var sp = new CachedPoolSpec
                    {
                        Name = br.ReadString(), Count = br.ReadInt32(), UseCol = br.ReadBoolean(), VisM = br.ReadSingle(),
                        Kind = br.ReadByte(), M0 = br.ReadSingle(), M1 = br.ReadSingle(), M2 = br.ReadSingle(), Mi0 = br.ReadInt32(), Mi1 = br.ReadInt32(),
                        Albedo = new Color(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()), Rough = br.ReadSingle(), Metal = br.ReadSingle(), Spec = br.ReadSingle(),
                        VertexAlbedo = br.ReadBoolean(), EmitOn = br.ReadBoolean(), Emit = new Color(br.ReadSingle(), br.ReadSingle(), br.ReadSingle(), br.ReadSingle()), EmitE = br.ReadSingle(),
                        Transp = br.ReadInt32(), DepthDraw = br.ReadInt32(), TexFilter = br.ReadInt32(), WordIdx = br.ReadInt32()
                    };
                    sp.Buf = ReadPoolBuffer(br, sp);
                    specs[i] = sp;
                }
                int vCount = br.ReadInt32(); var vArr = new CachedShopVehicle[vCount];
                for (int i = 0; i < vCount; i++) vArr[i] = new CachedShopVehicle { ProtoName = br.ReadString(), X = br.ReadSingle(), Y = br.ReadSingle(), Z = br.ReadSingle(), Yaw = br.ReadSingle(), Sx = br.ReadSingle(), Sy = br.ReadSingle(), Sz = br.ReadSingle() };
                if (br.ReadUInt32() != EndMagic) return false;
                var payload = new CachedShopPayload { ShopLog = shopLog, Pools = specs, Vehicles = vArr };
                FastHitCache.Put(path, fp, fs.Length, payload);
                HydratePayload(root, wordTex, payload, out vehicles, out shopLog);
                ms = sw.ElapsedMilliseconds;
                GD.Print($"[ShopfrontCache] HIT shopfronts-{fp.Substring(0, 16)}.zshp1 ({fs.Length / 1048576.0:F2} MB, pools={poolCount}, vehicles={vCount}) in {ms} ms");
                return true;
            } catch { return false; }
        }

        private static void ValidateBufferLength(int count, bool useColors, int length)
        {
            var expected = (long)count * (useColors ? 16 : 12);
            if (count < 0 || length != expected)
                throw new InvalidDataException($"Shopfront instance buffer needs {expected} floats, found {length}.");
        }

        private static float[] ReadPoolBuffer(BinaryReader reader, CachedPoolSpec pool)
        {
            var length = reader.ReadInt32();
            ValidateBufferLength(pool.Count, pool.UseCol, length);
            var stream = reader.BaseStream;
            if ((long)length * sizeof(float) > stream.Length - stream.Position)
                throw new EndOfStreamException();
            var buffer = new float[length];
            stream.ReadExactly(MemoryMarshal.AsBytes(buffer.AsSpan()));
            return buffer;
        }

        private static void WritePoolBuffer(BinaryWriter writer, MultiMesh mesh)
        {
            // The headless renderer can return an empty buffer for a populated MultiMesh.
            // Fail the temporary snapshot before it can replace a usable rendered cache.
            var buffer = mesh.Buffer;
            ValidateBufferLength(mesh.InstanceCount, mesh.UseColors, buffer.Length);
            writer.Write(buffer.Length);
            writer.Write(MemoryMarshal.AsBytes(buffer.AsSpan()));
        }

        private static void HydratePayload(Node3D root, Texture2D[] wordTex, CachedShopPayload p, out List<CachedShopVehicle> vehicles, out string shopLog)
        {
            shopLog = p.ShopLog;
            for (int i = 0; i < p.Pools.Length; i++) {
                var sp = p.Pools[i];
                var mat = new StandardMaterial3D { AlbedoColor = sp.Albedo, Roughness = sp.Rough, Metallic = sp.Metal, MetallicSpecular = sp.Spec, VertexColorUseAsAlbedo = sp.VertexAlbedo, EmissionEnabled = sp.EmitOn, Emission = sp.Emit, EmissionEnergyMultiplier = sp.EmitE, Transparency = (BaseMaterial3D.TransparencyEnum)sp.Transp, DepthDrawMode = (BaseMaterial3D.DepthDrawModeEnum)sp.DepthDraw, TextureFilter = (BaseMaterial3D.TextureFilterEnum)sp.TexFilter };
                if (sp.WordIdx >= 0 && wordTex != null && sp.WordIdx < wordTex.Length) mat.AlbedoTexture = wordTex[sp.WordIdx];
                Mesh mesh = sp.Kind switch { 0 => new BoxMesh { Size = new Vector3(sp.M0, sp.M1, sp.M2), Material = mat }, 1 => new QuadMesh { Size = new Vector2(sp.M0, sp.M1), Material = mat }, 2 => new SphereMesh { Radius = sp.M0, Height = sp.M1, RadialSegments = sp.Mi0, Rings = sp.Mi1, Material = mat }, _ => new CylinderMesh { TopRadius = sp.M0, BottomRadius = sp.M1, Height = sp.M2, RadialSegments = sp.Mi0, Rings = sp.Mi1, Material = mat } };
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseColors = sp.UseCol, Mesh = mesh, InstanceCount = sp.Count }; mm.Buffer = sp.Buf;
                root.AddChild(new MultiMeshInstance3D { Name = sp.Name, Multimesh = mm, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off, VisibilityRangeEnd = sp.VisM, VisibilityRangeEndMargin = sp.VisM > 0f ? 20f : 0f, VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled });
            }
            vehicles = new List<CachedShopVehicle>(p.Vehicles);
        }

        public static bool Save(string cacheDir, string fp, Node3D root, int startChildIdx, List<CachedShopVehicle> vehicles, string shopLog, out long bytes)
        {
            bytes = 0; if (IsDisabled() || string.IsNullOrWhiteSpace(cacheDir)) return false;
            var pools = new List<(string Name, MultiMesh Mm, float VisM, byte Kind, float M0, float M1, float M2, int Mi0, int Mi1, StandardMaterial3D Mat, int WordIdx)>();
            for (int i = startChildIdx; i < root.GetChildCount(); i++) {
                if (root.GetChild(i) is not MultiMeshInstance3D mmi || mmi.Multimesh == null) return false;
                var mm = mmi.Multimesh; byte kind; float m0, m1, m2 = 0f; int mi0 = 0, mi1 = 0; StandardMaterial3D mat;
                if (mm.Mesh is BoxMesh bm && bm.Material is StandardMaterial3D mA) { kind = 0; m0 = bm.Size.X; m1 = bm.Size.Y; m2 = bm.Size.Z; mat = mA; }
                else if (mm.Mesh is QuadMesh qm && qm.Material is StandardMaterial3D mB) { kind = 1; m0 = qm.Size.X; m1 = qm.Size.Y; mat = mB; }
                else if (mm.Mesh is SphereMesh sm && sm.Material is StandardMaterial3D mC) { kind = 2; m0 = sm.Radius; m1 = sm.Height; mi0 = sm.RadialSegments; mi1 = sm.Rings; mat = mC; }
                else if (mm.Mesh is CylinderMesh cm && cm.Material is StandardMaterial3D mD) { kind = 3; m0 = cm.TopRadius; m1 = cm.BottomRadius; m2 = cm.Height; mi0 = cm.RadialSegments; mi1 = cm.Rings; mat = mD; }
                else return false;
                string nm = mmi.Name.ToString(); int wordIdx = (nm.StartsWith("ShopWord", StringComparison.Ordinal) && int.TryParse(nm.Substring(8), out var wi)) ? wi : -1;
                if (mat.AlbedoTexture != null && wordIdx < 0) return false;
                pools.Add((nm, mm, mmi.VisibilityRangeEnd, kind, m0, m1, m2, mi0, mi1, mat, wordIdx));
            }
            if (string.IsNullOrEmpty(shopLog)) { int sc = 0; foreach (var p in pools) if (p.Name == "ShopSigns") sc = p.Mm.InstanceCount; shopLog = $"[SHOPFRONTS] placedSigns={sc} pools={pools.Count} (cached)"; }
            Directory.CreateDirectory(cacheDir); var finalP = Path.Combine(cacheDir, $"shopfronts-{fp.Substring(0, 16)}.zshp1"); var tmpP = $"{finalP}.{System.Environment.ProcessId}.{Guid.NewGuid():N}.tmp";
            try {
                using (var fs = new FileStream(tmpP, FileMode.Create, System.IO.FileAccess.Write, FileShare.None, 1 << 20))
                using (var bw = new BinaryWriter(fs, Encoding.UTF8, leaveOpen: false)) {
                    bw.Write(Magic); bw.Write(FormatVersion); bw.Write(fp); bw.Write(shopLog); bw.Write(pools.Count);
                    foreach (var p in pools) {
                        bw.Write(p.Name); bw.Write(p.Mm.InstanceCount); bw.Write(p.Mm.UseColors); bw.Write(p.VisM);
                        bw.Write(p.Kind); bw.Write(p.M0); bw.Write(p.M1); bw.Write(p.M2); bw.Write(p.Mi0); bw.Write(p.Mi1);
                        var m = p.Mat; var a = m.AlbedoColor; var e = m.Emission;
                        bw.Write(a.R); bw.Write(a.G); bw.Write(a.B); bw.Write(a.A); bw.Write(m.Roughness); bw.Write(m.Metallic); bw.Write(m.MetallicSpecular);
                        bw.Write(m.VertexColorUseAsAlbedo); bw.Write(m.EmissionEnabled); bw.Write(e.R); bw.Write(e.G); bw.Write(e.B); bw.Write(e.A); bw.Write(m.EmissionEnergyMultiplier);
                        bw.Write((int)m.Transparency); bw.Write((int)m.DepthDrawMode); bw.Write((int)m.TextureFilter); bw.Write(p.WordIdx);
                        WritePoolBuffer(bw, p.Mm);
                    }
                    bw.Write(vehicles.Count); foreach (var v in vehicles) { bw.Write(v.ProtoName ?? ""); bw.Write(v.X); bw.Write(v.Y); bw.Write(v.Z); bw.Write(v.Yaw); bw.Write(v.Sx); bw.Write(v.Sy); bw.Write(v.Sz); }
                    bw.Write(EndMagic); bw.Flush(); bytes = fs.Length;
                }
                File.Move(tmpP, finalP, overwrite: true);
                FastHitCache.Invalidate(finalP);
                var old = new DirectoryInfo(cacheDir).GetFiles("shopfronts-*.zshp1"); if (old.Length > MaxCacheFiles) { Array.Sort(old, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc)); for (int i = MaxCacheFiles; i < old.Length; i++) try { old[i].Delete(); } catch { } }
                return true;
            } catch { try { if (File.Exists(tmpP)) File.Delete(tmpP); } catch { } return false; }
        }
    }
}
