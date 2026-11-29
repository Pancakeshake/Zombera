// TopDownMap.cs — the 1024^2 top-down frame renderer. Same Raster primitives as sim2d's MapRenderer, but
// the static layer is rendered once per city (terrain hypsometry, roads, building footprints) and each
// frame clones it, then draws one dot per person coloured by state plus the outbreak front cells.

using System;
using System.Collections.Generic;
using Zombera.Sandbox.Inputs;
using Zombera.Sandbox.Sim;
using Zombera.Sandbox.World;
using Zombera.World.Population;

namespace Zombera.Sandbox.Render
{
    internal sealed class TopDownMap
    {
        public const int Size = 1024;
        private const float PadMeters = 30f;

        private static readonly Rgb Water = new(32, 66, 112);
        private static readonly Rgb LowGround = new(56, 104, 58);
        private static readonly Rgb MidGround = new(126, 124, 76);
        private static readonly Rgb HighGround = new(176, 156, 126);
        private static readonly Rgb RoadColor = new(92, 88, 82);
        private static readonly Rgb HighwayColor = new(118, 110, 96);
        private static readonly Rgb BuildingFill = new(168, 164, 158);
        private static readonly Rgb BuildingEdge = new(74, 70, 66);
        private static readonly Rgb FrontTint = new(120, 28, 28);

        private static readonly Rgb[] StateColors =
        {
            new(80, 220, 110),  // Alive
            new(250, 220, 60),  // Infected
            new(245, 150, 40),  // Collapsed
            new(230, 40, 40),   // Turned
            new(60, 60, 60),    // Dead
            new(190, 110, 230), // Fled
            new(90, 150, 240)   // Sheltering
        };

        private readonly Raster _background;
        private readonly float _scale;
        private readonly float _offsetX;
        private readonly float _offsetY;
        private readonly float _worldMinX;
        private readonly float _worldMaxZ;
        private readonly OverlayLayer _layers;
        private int[] _shelterStamp;
        private int _stamp;

        public TopDownMap(CityRuntime city, ChainInputs inputs, OverlayLayer layers = OverlayLayer.None)
        {
            _layers = layers;
            var grid = city.Grid;
            _worldMinX = grid.MinX - PadMeters;
            _worldMaxZ = grid.MaxZ + PadMeters;
            var worldWidth = grid.MaxX - grid.MinX + PadMeters * 2f;
            var worldHeight = grid.MaxZ - grid.MinZ + PadMeters * 2f;
            _scale = Size / MathF.Max(worldWidth, worldHeight);
            _offsetX = (Size - worldWidth * _scale) * 0.5f;
            _offsetY = (Size - worldHeight * _scale) * 0.5f;
            _background = BuildBackground(city, inputs);
        }

        public float PixelX(float worldX)
        {
            return _offsetX + (worldX - _worldMinX) * _scale;
        }

        public float PixelY(float worldZ)
        {
            return _offsetY + (_worldMaxZ - worldZ) * _scale;
        }

        public void RenderFrame(string path, CityRuntime city, int tick)
        {
            var frame = _background.Clone();
            if (_layers == OverlayLayer.None)
            {
                // The original path: byte-identical to the frozen golden. Overlays are opt-in only.
                DrawFront(frame, city);
                DrawPeople(frame, city);
                DrawLegend(frame);
            }
            else
            {
                if (_layers.Has(OverlayLayer.Density)) DrawDensity(frame, city);
                if (_layers.Has(OverlayLayer.Sheltering)) DrawSheltering(frame, city);
                if (_layers.Has(OverlayLayer.Front)) DrawFrontOutline(frame, city);
                DrawPeople(frame, city);
                DrawLegend(frame);
                DrawLayerLegend(frame);
            }

            frame.SavePng(path);
        }

        private Raster BuildBackground(CityRuntime city, ChainInputs inputs)
        {
            var raster = new Raster(Size, Size, Water);
            var minHeight = float.MaxValue;
            var maxHeight = float.MinValue;
            foreach (var height in city.Grid.Heights)
            {
                if (height < minHeight) minHeight = height;
                if (height > maxHeight) maxHeight = height;
            }

            var span = MathF.Max(1f, maxHeight - minHeight);
            for (var py = 0; py < Size; py++)
            {
                for (var px = 0; px < Size; px++)
                {
                    var wx = _worldMinX + (px + 0.5f - _offsetX) / _scale;
                    var wz = _worldMaxZ - (py + 0.5f - _offsetY) / _scale;
                    var height = inputs.HeightAt(wx, wz);
                    Rgb color;
                    if (height <= inputs.SeaLevelWorldY + 0.4f)
                    {
                        color = Water;
                    }
                    else
                    {
                        var t = (height - minHeight) / span;
                        color = t < 0.5f
                            ? Rgb.Lerp(LowGround, MidGround, t * 2f)
                            : Rgb.Lerp(MidGround, HighGround, (t - 0.5f) * 2f);
                    }

                    raster.SetPixel(px, py, color);
                }
            }

            DrawRoads(raster, city, inputs);
            foreach (var house in city.Definition.Houses) DrawBuilding(raster, house);
            return raster;
        }

        private void DrawRoads(Raster raster, CityRuntime city, ChainInputs inputs)
        {
            var siteIndex = city.Definition.Site != null ? city.Definition.Site.Index : -1;
            if (siteIndex >= 0)
            {
                foreach (var street in inputs.Streets)
                {
                    if (street.SiteIndex != siteIndex) continue;
                    var segment = street.Segment();
                    DrawWorldLine(raster, segment.X1, segment.Z1, segment.X2, segment.Z2,
                        MathF.Max(1f, street.HalfWidth * 2f * _scale), RoadColor);
                }
            }

            foreach (var road in inputs.Roads)
            {
                for (var i = 0; i + 1 < road.Points.Count; i++)
                {
                    var a = road.Points[i];
                    var b = road.Points[i + 1];
                    DrawWorldLine(raster, a.X, a.Z, b.X, b.Z, MathF.Max(1f, road.Width * _scale),
                        road.Kind == "Highway" ? HighwayColor : RoadColor);
                }
            }
        }

        private void DrawWorldLine(Raster raster, float x1, float z1, float x2, float z2, float thickness, Rgb color)
        {
            raster.Line(PixelX(x1), PixelY(z1), PixelX(x2), PixelY(z2), color, Math.Max(1, (int)thickness));
        }

        private void DrawBuilding(Raster raster, in HouseRecord house)
        {
            var cx = PixelX(house.X);
            var cy = PixelY(house.Z);
            var length = MathF.Max(1f, house.FootprintZ * _scale);
            var width = MathF.Max(1f, house.FootprintX * _scale);
            var heading = house.YawDegrees * MathF.PI / 180f;
            raster.OrientedRect(cx, cy, heading, length, width, BuildingFill);
            var halfLength = length * 0.5f;
            var halfWidth = width * 0.5f;
            var forwardX = MathF.Sin(heading) * halfLength;
            var forwardY = MathF.Cos(heading) * halfLength;
            var rightX = MathF.Cos(heading) * halfWidth;
            var rightY = -MathF.Sin(heading) * halfWidth;
            var cornersX = new[] { cx + forwardX + rightX, cx + forwardX - rightX, cx - forwardX - rightX,
                cx - forwardX + rightX };
            var cornersY = new[] { cy + forwardY + rightY, cy + forwardY - rightY, cy - forwardY - rightY,
                cy - forwardY + rightY };
            for (var i = 0; i < 4; i++)
            {
                var next = (i + 1) % 4;
                raster.Line(cornersX[i], cornersY[i], cornersX[next], cornersY[next], BuildingEdge);
            }
        }

        private void DrawFront(Raster raster, CityRuntime city)
        {
            var turned = city.TurnedByCell;
            var columns = city.Grid.Columns;
            for (var cell = 0; cell < turned.Length; cell++)
            {
                if (turned[cell] == 0) continue;
                var px = (int)PixelX(city.Grid.CenterX(cell));
                var py = (int)PixelY(city.Grid.CenterZ(cell));
                raster.Disk(px, py, 2, FrontTint);
            }
        }

        /// <summary>Population density per walk-grid cell, as a blue-to-red heat shade blended under the dots.</summary>
        private void DrawDensity(Raster raster, CityRuntime city)
        {
            var counts = new int[city.Grid.CellCount];
            for (var person = 0; person < city.Store.PersonCount; person++)
            {
                var cell = city.PersonCell[person];
                if (cell >= 0 && cell < counts.Length) counts[cell]++;
            }

            var max = 0;
            foreach (var count in counts) if (count > max) max = count;
            if (max <= 0) return;

            var half = WalkGrid.CellSizeMeters * 0.5f;
            for (var cell = 0; cell < counts.Length; cell++)
            {
                if (counts[cell] == 0) continue;
                var t = MathF.Sqrt(counts[cell] / (float)max);
                var tint = Heat(t);
                var x0 = PixelX(city.Grid.CenterX(cell) - half);
                var x1 = PixelX(city.Grid.CenterX(cell) + half);
                var y0 = PixelY(city.Grid.CenterZ(cell) + half);
                var y1 = PixelY(city.Grid.CenterZ(cell) - half);
                BlendRect(raster, x0, y0, x1, y1, tint, 0.45f);
            }
        }

        /// <summary>Outline of every front cell (the cells whose turned population touches still-exposed people).</summary>
        private void DrawFrontOutline(Raster raster, CityRuntime city)
        {
            var half = WalkGrid.CellSizeMeters * 0.5f;
            var color = new Rgb(255, 70, 70);
            for (var cell = 0; cell < city.Grid.CellCount; cell++)
            {
                if (!city.IsFrontCellAt(cell)) continue;
                var x0 = PixelX(city.Grid.CenterX(cell) - half);
                var x1 = PixelX(city.Grid.CenterX(cell) + half);
                var y0 = PixelY(city.Grid.CenterZ(cell) + half);
                var y1 = PixelY(city.Grid.CenterZ(cell) - half);
                raster.Line(x0, y0, x1, y0, color);
                raster.Line(x0, y1, x1, y1, color);
                raster.Line(x0, y0, x0, y1, color);
                raster.Line(x1, y0, x1, y1, color);
            }
        }

        /// <summary>Tints every house that still holds a sheltering resident.</summary>
        private void DrawSheltering(Raster raster, CityRuntime city)
        {
            var houses = city.Definition.Houses;
            if (_shelterStamp == null || _shelterStamp.Length < houses.Count)
                _shelterStamp = new int[Math.Max(1, houses.Count)];
            _stamp++;
            if (_stamp == int.MaxValue)
            {
                Array.Clear(_shelterStamp, 0, _shelterStamp.Length);
                _stamp = 1;
            }

            for (var person = 0; person < city.Store.PersonCount; person++)
            {
                if (city.Store.State[person] != (int)PersonState.Sheltering) continue;
                var house = city.Store.HomeHouseId[person];
                if (house >= 0 && house < _shelterStamp.Length) _shelterStamp[house] = _stamp;
            }

            var tint = new Rgb(90, 150, 240);
            for (var h = 0; h < houses.Count; h++)
            {
                if (_shelterStamp[h] != _stamp) continue;
                var house = houses[h];
                var cx = PixelX(house.X);
                var cy = PixelY(house.Z);
                var length = MathF.Max(1f, house.FootprintZ * _scale);
                var width = MathF.Max(1f, house.FootprintX * _scale);
                var heading = house.YawDegrees * MathF.PI / 180f;
                raster.OrientedRect(cx, cy, heading, length, width, tint);
            }
        }

        private static Rgb Heat(float t)
        {
            var low = new Rgb(40, 90, 200);
            var high = new Rgb(250, 210, 60);
            var red = new Rgb(220, 40, 40);
            return t < 0.5f ? Rgb.Lerp(low, high, t * 2f) : Rgb.Lerp(high, red, (t - 0.5f) * 2f);
        }

        private static void BlendRect(Raster raster, float x0, float y0, float x1, float y1, Rgb tint, float alpha)
        {
            var left = (int)MathF.Floor(MathF.Min(x0, x1));
            var right = (int)MathF.Ceiling(MathF.Max(x0, x1));
            var top = (int)MathF.Floor(MathF.Min(y0, y1));
            var bottom = (int)MathF.Ceiling(MathF.Max(y0, y1));
            for (var y = top; y <= bottom; y++)
            {
                for (var x = left; x <= right; x++)
                {
                    if (x < 0 || y < 0 || x >= raster.Width || y >= raster.Height) continue;
                    raster.SetPixel(x, y, Rgb.Lerp(raster.PixelAt(x, y), tint, alpha));
                }
            }
        }

        /// <summary>Swatch and label for each active overlay, above the state-dot strip.</summary>
        private void DrawLayerLegend(Raster raster)
        {
            var rows = new List<(string Label, Rgb Color)>();
            if (_layers.Has(OverlayLayer.Density)) rows.Add(("DENSITY", new Rgb(240, 140, 60)));
            if (_layers.Has(OverlayLayer.Front)) rows.Add(("FRONT", new Rgb(255, 70, 70)));
            if (_layers.Has(OverlayLayer.Sheltering)) rows.Add(("SHELTER", new Rgb(90, 150, 240)));
            if (rows.Count == 0) return;

            var scale = 2;
            var panelHeight = rows.Count * 12 + 8;
            var panelTop = Size - 30 - panelHeight;
            var panelWidth = 118;
            BlendRect(raster, 8, panelTop, 8 + panelWidth, panelTop + panelHeight, new Rgb(15, 15, 18), 0.78f);
            for (var i = 0; i < rows.Count; i++)
            {
                var y = panelTop + 4 + i * 12;
                var swatch = rows[i].Color;
                for (var py = 0; py < 7; py++)
                    for (var px = 0; px < 7; px++)
                        raster.SetPixel(12 + px, y + py, swatch);
                TinyFont.Draw(raster, 23, y + 1, rows[i].Label, scale, new Rgb(235, 235, 235));
            }
        }

        private void DrawPeople(Raster raster, CityRuntime city)
        {
            var store = city.Store;
            for (var i = 0; i < store.PersonCount; i++)
            {
                var state = store.State[i];
                if (state < 0 || state >= StateColors.Length) continue;
                var px = (int)PixelX(store.X[i]);
                var py = (int)PixelY(store.Z[i]);
                var radius = state == (int)PersonState.Turned ? 2 : 1;
                raster.Disk(px, py, radius, StateColors[state]);
            }
        }

        private static void DrawLegend(Raster raster)
        {
            var x = 12;
            var y = Size - 18;
            for (var i = 0; i < StateColors.Length; i++)
            {
                raster.Disk(x + i * 12, y, 4, StateColors[i]);
            }
        }
    }
}
