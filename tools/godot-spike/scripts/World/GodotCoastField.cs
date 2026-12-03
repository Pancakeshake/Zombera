// Signed distance, seaward direction and exposure shared by beach materials, surf and coastal vegetation.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    internal sealed partial class GodotCoastField
    {
        private const float RangeM = 96f;
        private readonly int _width, _height;
        private readonly Vector2 _origin;
        private readonly float _cell;
        private readonly byte[] _pixels;

        internal GodotCoastField(GodotWorldSceneData data, WorldTerrainSampler terrain, GodotCoastalBluffs bluffs = null)
        {
            bool valid = data.HasWater && data.Cell > 0f && data.GridW > 0 && data.GridH > 0;
            _width = valid ? data.GridW : 1;
            _height = valid ? data.GridH : 1;
            _origin = new Vector2(data.OriginX, data.OriginZ);
            _cell = valid ? data.Cell : 1f;
            _pixels = new byte[_width * _height * 4];
            if (!valid) return;
            var marineMask = new bool[_width * _height];
            for (int i = 0; i < marineMask.Length; i++)
                marineMask[i] = data.WaterMask[i] != 0 && (data.WaterSurface == null || data.WaterSurface[i] == 0f);
            if (bluffs != null)
                foreach (var site in bluffs.Sites) UpdateHeadland(marineMask, site, bluffs, terrain);
            var sea = ConnectedOcean(marineMask);
            var distance = new float[sea.Length];
            Array.Fill(distance, RangeM * RangeM);
            for (int z = 0; z < _height - 1; z++)
            for (int x = 0; x < _width - 1; x++)
                TraceCell(x, z, sea, terrain, bluffs, distance);
            for (int i = 0; i < distance.Length; i++)
                distance[i] = MathF.Sqrt(distance[i]) * (sea[i] ? -1f : 1f);
            for (int z = 0; z < _height; z++)
            for (int x = 0; x < _width; x++)
                Pack(x, z, distance);
        }

        internal ImageTexture CreateTexture()
        {
            using var img = Image.CreateFromData(_width, _height, false, Image.Format.Rgba8, _pixels);
            return ImageTexture.CreateFromImage(img);
        }

        internal bool TrySample(float x, float z, out float inlandMetres, out float exposure)
        {
            inlandMetres = RangeM;
            exposure = 0f;
            var p = (new Vector2(x,z) - _origin) / _cell - Vector2.One * 0.5f;
            if (p.X < -0.5f || p.Y < -0.5f || p.X > _width - 0.5f || p.Y > _height - 0.5f) return false;
            p = p.Clamp(Vector2.Zero, new Vector2(_width - 1, _height - 1));
            int x0 = (int)p.X, z0 = (int)p.Y, x1 = Math.Min(x0 + 1, _width - 1), z1 = Math.Min(z0 + 1, _height - 1);
            float Sample(int channel)
            {
                float a = Mathf.Lerp(_pixels[(z0 * _width + x0)*4+channel], _pixels[(z0 * _width + x1)*4+channel], p.X-x0);
                float b = Mathf.Lerp(_pixels[(z1 * _width + x0)*4+channel], _pixels[(z1 * _width + x1)*4+channel], p.X-x0);
                return Mathf.Lerp(a,b,p.Y-z0) / 255f;
            }
            inlandMetres = (0.5f - Sample(0)) * (2f * RangeM);
            exposure = Sample(3);
            return MathF.Abs(inlandMetres) < RangeM - 0.01f;
        }

        private void UpdateHeadland(bool[] mask, GodotCoastalBluffs.Site site, GodotCoastalBluffs bluffs, WorldTerrainSampler terrain)
        {
            var center = (site.Origin - _origin) / _cell - Vector2.One*0.5f;
            var radius = Vector2.One * ((site.HalfLength + 55f) / _cell);
            var lo = (Vector2I)(center-radius).Floor().Max(Vector2.Zero);
            var hi = (Vector2I)(center+radius).Ceil().Min(new Vector2(_width-1,_height-1));
            for (int z = lo.Y; z <= hi.Y; z++)
            for (int x = lo.X; x <= hi.X; x++)
            {
                var p = InWorld(new Vector2(x,z));
                float raw = terrain.Sample(p.X,p.Y), cliff = bluffs.Grade(p.X,p.Y,raw);
                if (MathF.Abs(cliff-raw) > 0.001f) mask[z*_width+x] = cliff <= 0f;
            }
        }

        private bool[] ConnectedOcean(bool[] marineMask)
        {
            var sea = new bool[_width * _height];
            var queue = new Queue<int>();
            void Visit(int i)
            {
                if (sea[i] || !marineMask[i]) return;
                sea[i] = true;
                queue.Enqueue(i);
            }
            for (int x = 0; x < _width; x++) { Visit(x); Visit((_height - 1)*_width + x); }
            for (int z = 1; z < _height - 1; z++) { Visit(z*_width); Visit((z+1)*_width-1); }
            while (queue.TryDequeue(out int i))
            {
                if (i % _width != 0) Visit(i - 1);
                if (i % _width != _width - 1) Visit(i + 1);
                if (i >= _width) Visit(i - _width);
                if (i + _width < sea.Length) Visit(i + _width);
            }
            return sea;
        }

        private Vector2 InWorld(Vector2 cell) => _origin + (cell + Vector2.One * 0.5f) * _cell;

        private void TraceCell(int x, int z, bool[] sea, WorldTerrainSampler terrain, GodotCoastalBluffs bluffs, float[] distance)
        {
            int i = z * _width + x;
            if (sea[i] == sea[i+1] && sea[i] == sea[i+_width] && sea[i] == sea[i+_width+1]) return;
            Span<Vector2> corners = [new(x,z), new(x+1,z), new(x+1,z+1), new(x,z+1)];
            Span<int> indices = [i,i+1,i+_width+1,i+_width];
            Span<Vector2> crossings = stackalloc Vector2[4];
            int count = 0;
            for (int side = 0; side < 4; side++)
            {
                int next = (side + 1) % 4;
                if (sea[indices[side]] == sea[indices[next]]) continue;
                var a = InWorld(corners[side]);
                var b = InWorld(corners[next]);
                float t = Crossing(a,b,terrain,bluffs);
                crossings[count++] = corners[side].Lerp(corners[next], t);
            }
            if (count == 4)
            {
                var center = InWorld(new Vector2(x+0.5f,z+0.5f));
                float baseY = terrain.Sample(center.X,center.Y);
                if (((bluffs?.Grade(center.X,center.Y,baseY) ?? baseY) <= 0f) != sea[i])
                    (crossings[1],crossings[3]) = (crossings[3],crossings[1]);
            }
            for (int k = 0; k < count; k += 2) Stamp(crossings[k], crossings[k+1], sea, distance);
        }

        private static float Crossing(Vector2 a, Vector2 b, WorldTerrainSampler terrain, GodotCoastalBluffs bluffs)
        {
            float ya = terrain.Sample(a.X,a.Y), yb = terrain.Sample(b.X,b.Y);
            if (bluffs == null || !bluffs.Touches(a.Min(b).X,a.Min(b).Y,a.Max(b).X,a.Max(b).Y))
                return (ya<=0f) != (yb<=0f) ? ya/(ya-yb) : 0.5f;
            bool startWet = bluffs.Grade(a.X,a.Y,ya) <= 0f;
            if ((bluffs.Grade(b.X,b.Y,yb) <= 0f) == startWet) return 0.5f;
            float low = 0f, high = 1f;
            for (int n = 0; n < 6; n++)
            {
                float t = (low+high)*0.5f;
                var p = a.Lerp(b,t);
                if ((bluffs.Grade(p.X,p.Y,terrain.Sample(p.X,p.Y)) <= 0f) == startWet) low = t;
                else high = t;
            }
            return (low+high)*0.5f;
        }

        private void Stamp(Vector2 a, Vector2 b, bool[] sea, float[] distance)
        {
            var delta = b - a;
            var reach = Vector2.One * (RangeM / _cell);
            var lo = (Vector2I)(a.Min(b) - reach).Ceil().Max(Vector2.Zero);
            var hi = (Vector2I)(a.Max(b) + reach).Floor().Min(new Vector2(_width-1,_height-1));
            byte exposure = PackUnit(OpenWater((a+b)*0.5f, sea));
            float invLength = 1f / MathF.Max(delta.LengthSquared(), 0.00001f);
            for (int z = lo.Y; z <= hi.Y; z++)
            for (int x = lo.X; x <= hi.X; x++)
            {
                var offset = new Vector2(x,z) - a;
                var nearest = delta * Mathf.Clamp(offset.Dot(delta)*invLength, 0f, 1f);
                float squared = (offset-nearest).LengthSquared() * _cell * _cell;
                int i = z*_width+x;
                if (squared >= distance[i]) continue;
                distance[i] = squared;
                _pixels[i*4+3] = exposure;
            }
        }

        private float OpenWater(Vector2 center, bool[] sea)
        {
            int wet = 0;
            ReadOnlySpan<float> ranges = [75f, 210f, 420f];
            foreach (float metres in ranges)
            for (int n = 0; n < 16; n++)
            {
                var p = (Vector2I)(center + Vector2.FromAngle(n * Mathf.Tau/16f) * (metres/_cell)).Round();
                p = p.Clamp(Vector2I.Zero, new Vector2I(_width-1,_height-1));
                if (sea[p.Y*_width+p.X]) wet++;
            }
            return Mathf.SmoothStep(0.18f,0.70f,wet/48f);
        }

        private void Pack(int x, int z, float[] distance)
        {
            int i = z*_width+x;
            var seaward = new Vector2(distance[z*_width+Math.Max(0,x-1)] - distance[z*_width+Math.Min(_width-1,x+1)],
                distance[Math.Max(0,z-1)*_width+x] - distance[Math.Min(_height-1,z+1)*_width+x]).Normalized();
            _pixels[i*4] = PackUnit(0.5f - distance[i]/(2f*RangeM));
            _pixels[i*4+1] = PackUnit(0.5f + seaward.X*0.5f);
            _pixels[i*4+2] = PackUnit(0.5f + seaward.Y*0.5f);
        }

        private static byte PackUnit(float a) => (byte)Mathf.RoundToInt(Mathf.Clamp(a, 0f, 1f)*255f);
    }
}
