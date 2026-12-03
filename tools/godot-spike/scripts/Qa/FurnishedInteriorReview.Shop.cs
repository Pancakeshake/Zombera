// Golden shop views use the real room dresser, the authored public entrance and fitted displays.
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Linq;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class FurnishedInteriorReview
    {
        private async Task CaptureSalesFloor(ReviewWorld world, string output)
        {
            var camera = GetNode<Camera3D>("Camera3D");
            if (!world.FrameSalesFloor(camera)) return;
            await CaptureShopView(output, "from-storefront");
            var props = GetNode<Node3D>("ZomberaWalkableInteriors/InteriorRealProps").GetChildren().OfType<MultiMeshInstance3D>();
            var display = props.FirstOrDefault(p => p.Visible && p.Multimesh.VisibleInstanceCount > 0 &&
                (p.Name.ToString().Contains("shop-bread-display") || p.Name.ToString().Contains("shop-dispensary-display")));
            if (display != null) world.CheckTradePlacement(display, output, "display-rooms.json");
            var island = props.FirstOrDefault(p => p.Visible && p.Multimesh.VisibleInstanceCount > 0 && p.Name.ToString().Contains("shop-otc-gondola"));
            if (island != null) world.CheckTradePlacement(island, output, "otc-rooms.json");
            display ??= props.FirstOrDefault(p => p.Visible && p.Multimesh.VisibleInstanceCount > 0 && p.Name.ToString().Contains("grocerygondolashelf"));
            display ??= props.FirstOrDefault(p => p.Visible && p.Multimesh.VisibleInstanceCount > 0 && p.Name.ToString().Contains("goodsshelf"));
            if (display == null) return;
            FramePiece(camera, display);
            await CaptureShopView(output, "fitted-display");
        }

        private static void FramePiece(Camera3D camera, MultiMeshInstance3D display)
        {
            var multi = display.Multimesh;
            var xf = display.GlobalTransform * multi.GetInstanceTransform(0);
            var target = xf * multi.Mesh.GetAabb().GetCenter();
            var openSide = (xf.Basis * Vector3.Back).Normalized();
            var tangent = (xf.Basis * Vector3.Right).Normalized();
            camera.Size = 2.7f;
            camera.Position = target + openSide * 3.15f + tangent * 1.3f + Vector3.Up * 1.65f;
            camera.LookAt(target);
        }

        private async Task CaptureShopView(string path, string name)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var frame = GetViewport().GetTexture().GetImage();
            if (frame.SavePng(Path.Combine(path, name + ".png")) != Error.Ok) throw new IOException(name);
        }

        private sealed partial class ReviewWorld
        {
            internal void CheckTradePlacement(MultiMeshInstance3D display, string output, string file)
            {
                var roomCounts = new Dictionary<string, int>();
                var multi = display.Multimesh;
                var centre = multi.Mesh.GetAabb().GetCenter();
                var toKit = shell.GlobalTransform.AffineInverse() * display.GlobalTransform;
                for (int i = 0; i < multi.VisibleInstanceCount; i++)
                {
                    var at = toKit * (multi.GetInstanceTransform(i) * centre);
                    var room = building.Rooms.FirstOrDefault(r => r.Rects.Any(q =>
                        at.X >= q[0] && at.Z >= q[1] && at.X <= q[2] && at.Z <= q[3]));
                    if (room?.Role is not ("SalesFloor" or "Pharmacy"))
                        throw new InvalidDataException($"{display.Name} is outside its retail or dispensing room at {at}");
                    roomCounts[room.Id] = roomCounts.GetValueOrDefault(room.Id) + 1;
                }
                File.WriteAllText(Path.Combine(output, file), JsonSerializer.Serialize(roomCounts));
            }

            internal bool FrameSalesFloor(Camera3D camera)
            {
                var sales = building.Rooms.FirstOrDefault(r => r.Role == "SalesFloor" && !r.Id.Contains("counter"));
                var entry = building.Doors.FirstOrDefault(d => d.Kind == "storefront");
                if (sales == null || entry == null) return false;
                var cell = sales.Rects[0];
                var centre = shell.GlobalTransform * new Vector3((cell[0]+cell[2])*0.5f, building.GroundY+.85f, (cell[1]+cell[3])*0.5f);
                var counterRoom = building.Rooms.FirstOrDefault(r => r.Label.Contains("counter", System.StringComparison.OrdinalIgnoreCase));
                if (counterRoom != null)
                {
                    var q = counterRoom.Rects[0];
                    var counter = shell.GlobalTransform * new Vector3((q[0]+q[2])*0.5f, building.GroundY+.85f,(q[1]+q[3])*0.5f);
                    centre = centre.Lerp(counter,.20f);
                }
                var normal = (shell.Basis * new Vector3(entry.Nx,0,entry.Nz)).Normalized();
                float span = Mathf.Max(cell[2]-cell[0], cell[3]-cell[1]);
                camera.Size = Mathf.Clamp(span * .82f,5.4f,10f);
                camera.Position = centre + normal * 4.4f + Vector3.Up * 6.8f + normal.Cross(Vector3.Up) * .95f;
                camera.LookAt(centre);
                return true;
            }
        }
    }
}
