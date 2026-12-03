// Verifies civic furniture instances against the authored rooms and frames the installed fixtures.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class FurnishedInteriorReview
    {
        private sealed record CivicFixture(string Id, string Room, Transform3D Frame, Aabb Bounds)
        {
            public Vector3 Center => Frame * Bounds.GetCenter();
        }

        private async Task CaptureCivicRoom(ReviewWorld world, string model, string output, int level, float floorY)
        {
            world.SetCivicDeck(level,floorY);
            if (CivicProgram.InKit(model).Any())
            {
                await CapturePublicPrograms(world,model,output);
                return;
            }
            var (room, role, hero) = model switch
            {
                "library" => ("l0_reading_stacks", "Library", "civic-book-stack"),
                "clinic" => ("l0_treatment", "ExamRoom", "civic-exam-couch"),
                "cafe" => ("l0_dining", "Dining", "civic-cafe-pair"),
                "twin-cinema" => ("l0_screen_large", "Auditorium", "civic-cinema-row"),
                "kindergarten" => ("l0_large_classroom", "Classroom", "civic-activity-table"),
                _ => throw new InvalidDataException($"Unknown civic kit {model}")
            };
            var props = GetNode<Node3D>("ZomberaWalkableInteriors/InteriorRealProps").GetChildren().OfType<MultiMeshInstance3D>();
            var fixtures = world.ReadCivicFixtures(props, role);
            var selected = fixtures.Where(f => f.Room == room).ToList();
            var centre = selected.Aggregate(Vector3.Zero, (sum, f) => sum + f.Center) / Math.Max(1, selected.Count);
            var focal = selected.Where(f => f.Id == hero).OrderBy(f => f.Center.DistanceSquaredTo(centre)).FirstOrDefault() ?? throw new InvalidDataException($"Missing {hero} in {room}");
            var counts = fixtures.GroupBy(f => (f.Room, f.Id)).Select(g => new { room = g.Key.Room, fixture = g.Key.Id, count = g.Count() }).ToArray();
            if (model == "twin-cinema") VerifyCinematicSightlines(fixtures);
            var camera = GetNode<Camera3D>("Camera3D");
            var environment = GetNode<WorldEnvironment>("WorldEnvironment").Environment;
            environment.AmbientLightEnergy = .95f;
            world.FrameCivicRoom(camera, room, selected);
            await CaptureShopView(output, "civic-room");
            var dir = (focal.Frame.Basis * (hero == "civic-cinema-row" ? Vector3.Forward : Vector3.Back)).Normalized();
            var target = focal.Center;
            camera.Size = hero == "civic-book-stack" ? 3.0f : 2.25f;
            // Bring the camera into the room's open aisle. An exterior viewpoint can put the opposite wall in front of a small exam bay.
            camera.LookAtFromPosition(target + dir * 1.10f + dir.Cross(Vector3.Up) * .50f + Vector3.Up * .95f, target);
            await CaptureShopView(output, "civic-fixture");
            var companion = fixtures.FirstOrDefault(f => f.Id != hero);
            if (companion != null)
            {
                var front = (companion.Frame.Basis * Vector3.Back).Normalized();
                camera.Size = Mathf.Clamp(companion.Bounds.Size.X * .95f, 1.35f, 5.5f);
                camera.LookAtFromPosition(companion.Center + front * 1.6f + front.Cross(Vector3.Up) * .48f + Vector3.Up * .92f, companion.Center);
                await CaptureShopView(output, "civic-companion");
            }

            File.WriteAllText(Path.Combine(output, "civic.json"), JsonSerializer.Serialize(new { model, room, role, counts,
                allFootprintsInsideAuthoredRooms = true }, new JsonSerializerOptions { WriteIndented = true }));
        }

        private static void VerifyCinematicSightlines(List<CivicFixture> fixtures)
        {
            foreach (var group in fixtures.GroupBy(f => f.Room))
            {
                var screen = group.Single(f => f.Id == "civic-cinema-screen");
                var rows = group.Where(f => f.Id == "civic-cinema-row").ToArray();
                if (rows.Length < 4) throw new InvalidDataException($"Missing audience seating in {group.Key}");
                foreach (var row in rows)
                {
                    var depth = (screen.Center - row.Center).Dot((row.Frame.Basis * Vector3.Forward).Normalized());
                    if (depth < 1.8f) throw new InvalidDataException($"Audience faces away from projection in {group.Key}");
                }
            }
        }

        private sealed partial class ReviewWorld
        {
            internal List<CivicFixture> ReadCivicFixtures(IEnumerable<MultiMeshInstance3D> props, string role)
            {
                var result = new List<CivicFixture>();
                foreach (var batch in props)
                {
                    string id = batch.Name.ToString().Replace("PropMM_", "");
                    if (!id.StartsWith("civic-", StringComparison.Ordinal) || !batch.Visible) continue;
                    var mm = batch.Multimesh;
                    if (mm.Mesh.GetSurfaceCount() != 1 || mm.Mesh.SurfaceGetMaterial(0) is not ShaderMaterial)
                        throw new InvalidDataException($"Missing shared furniture material on {id}");
                    for (int i = 0; i < mm.VisibleInstanceCount; i++)
                    {
                        var xf = batch.GlobalTransform * mm.GetInstanceTransform(i);
                        var bounds = mm.Mesh.GetAabb();
                        var local = shell.GlobalTransform.AffineInverse() * xf;
                        var owner = CivicDeck.Rooms.FirstOrDefault(r => r.Role == role &&
                            r.Rects.Any(rect => ContainsFootprint(rect, bounds, local)));
                        if (owner == null) throw new InvalidDataException($"{id} outside its authored {role} at {local * bounds.GetCenter()}");
                        result.Add(new(id, owner.Id, xf, bounds));
                    }
                }
                return result;
            }

            private static bool ContainsFootprint(float[] rect, Aabb bounds, Transform3D frame)
            {
                for (int i = 0; i < 8; i++)
                {
                    var p = frame * bounds.GetEndpoint(i);
                    if (p.X < rect[0] || p.Z < rect[1] || p.X > rect[2] || p.Z > rect[3]) return false;
                }
                return true;
            }

            internal void FrameCivicRoom(Camera3D camera, string id, List<CivicFixture> fixtures)
            {
                var rect = building.Rooms.First(r => r.Id == id).Rects[0];
                var centre = shell.GlobalTransform * new Vector3((rect[0]+rect[2])*.5f, building.GroundY+.5f, (rect[1]+rect[3])*.5f);
                var screen = fixtures.FirstOrDefault(f => f.Id == "civic-cinema-screen");
                var exam = fixtures.FirstOrDefault(f => f.Id == "civic-exam-couch");
                var facing = screen ?? exam;
                var direction = facing == null ? (shell.Basis * Vector3.Back).Normalized() : (facing.Frame.Basis * Vector3.Back).Normalized();
                camera.Size = Mathf.Clamp(Mathf.Max((rect[2]-rect[0])*.75f, (rect[3]-rect[1])*.90f), 4.8f, 18f);
                if (exam != null) camera.LookAtFromPosition(centre + direction*.85f + direction.Cross(Vector3.Up)*.32f + Vector3.Up*3.1f, centre);
                else camera.LookAtFromPosition(centre + direction*5.7f + direction.Cross(Vector3.Up)*2.4f + Vector3.Up*9.4f, centre);
            }
        }
    }
}
