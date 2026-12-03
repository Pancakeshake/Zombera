// Review camera placement, lighting and catalog checks for real shop doors and stair landings.
using System;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class HouseKitReview
    {
        private static void CheckStoreys(GodotKitLibrary lib)
        {
            int flights = 0;
            foreach (var plan in lib.GroundFloors.Values)
            {
                KitStairWalkReview.Check(plan);
                if (plan.Stairs is { Length: > 0 })
                    GD.Print($"[LandingBands] {plan.KitId} " + System.Text.Json.JsonSerializer.Serialize(
                        KitLandingGraphics.Plan(plan).ConvertAll(b => new { b.Level, b.Center.X, b.Center.Y, b.Center.Z, b.Width, dx=b.Forward.X, dz=b.Forward.Z })));
                flights += plan.Stairs?.Length ?? 0;
            }
            GD.Print($"Verified {flights} authored stair roundtrips.");
        }

        private static void LoadReferencePrint(ShaderMaterial material)
        {
            var reference = OS.GetEnvironment("ZOMBERA_REVIEW_SIGN_ART");
            if (!string.IsNullOrEmpty(reference))
            {
                using var print = Image.LoadFromFile(reference);
                if (print.IsEmpty()) throw new IOException(reference);
                print.GenerateMipmaps();
                material.SetShaderParameter("shop_lettering", ImageTexture.CreateFromImage(print));
            }
        }

        private bool FrameBuilding(GodotKitLibrary lib, int index, string id, KitGroundFloor floor, ReviewView view, ShaderMaterial material)
        {
            if (FrameMeasuredDetail(id)) return true;
            var print = OS.GetEnvironment("ZOMBERA_REVIEW_NOTICE");
            if (!string.IsNullOrEmpty(print))
            {
                _pool.Mesh=lib.Full(index);
                var face=BuildingVisitorReview.ReadPrints(_pool.Mesh).Find(p=>p.Code==print)
                    ?? throw new InvalidDataException($"{id} has no fitted {print} print.");
                var center=new Vector3(face.X,face.Y,face.Z);
                var normal=new Vector3(face.Nx,0,face.Nz);
                _camera.Projection=Camera3D.ProjectionType.Perspective;
                _camera.Fov=55f;
                _camera.LookAtFromPosition(center+normal*1.45f+Vector3.Up*.06f,center,Vector3.Up);
                return true;
            }
            if (_landingMark)
            {
                var band = KitLandingGraphics.Plan(floor).Find(b => b.Level == 1);
                if (band.Width <= 0) throw new InvalidDataException($"{id} lacks an upper landing marking.");
                _pool.Mesh = lib.Full(index);
                _camera.Projection = Camera3D.ProjectionType.Perspective;
                _camera.Fov = 54f;
                _camera.LookAtFromPosition(band.Center + Vector3.Up * 1.5f - band.Forward * .85f, band.Center, band.Forward);
                return true;
            }
            if (view is ReviewView.Stairwell or ReviewView.StairLanding)
            {
                if (floor?.Stairs is not { Length: > 0 }) return false;
                _pool.Mesh = lib.Full(index);
                FrameStairwell(floor.Stairs[0], view == ReviewView.StairLanding);
                return true;
            }
            if (view is ReviewView.Entrance or ReviewView.OpenEntrance)
                return PrepareEntrance(id, floor, view, material, lib, index);
            FrameStreet(floor, view);
            return true;
        }

        private void FrameStreet(KitGroundFloor floor, ReviewView view)
        {
            switch (view)
            {
                case ReviewView.Approach when floor?.Doors is { Length: > 0 }:
                    FrameApproach(_camera, floor.Doors);
                    break;
                case ReviewView.EntryLight when floor?.Doors is { Length: > 0 }:
                    FrameEntryLight(_camera, floor.Doors);
                    break;
                case ReviewView.TradeSign when Array.Find(floor?.Signs ?? Array.Empty<KitSignFace>(), s => s.Kind == "blade") is { } blade:
                    FrameTradeSign(_camera, blade, floor.Signs[0]);
                    break;
                case ReviewView.Storefront when floor?.Signs is { Length: > 0 }:
                    FrameShop(_camera, floor.Signs[0]);
                    break;
                default:
                    Frame(_camera, _pool.Mesh.GetAabb(), view == ReviewView.GroundFloor);
                    break;
            }
        }

        private void LightReviewLot(int index, KitGroundFloor floor, ReviewView view)
        {
            _entryLights ??= new BuildingEntryLights(this);
            _entryLights.Clear();
            if (view != ReviewView.GroundFloor && floor?.EntryLights is { } lights)
                _entryLights.Add(index, lights, Transform3D.Identity);
            var focus = _camera.Position;
            if (view is ReviewView.Exterior or ReviewView.Distant)
                focus = NearestEntranceFocus(focus, floor?.Doors);
            _entryLights.Update(focus, force: true);
        }
    }
}
