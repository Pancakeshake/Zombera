// Captures the real active room dresser and samples its batched finish keys without building an entire city.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public partial class FurnishedInteriorReview : Node3D
    {
        public override async void _Ready()
        {
            try
            {
                var output = System.Environment.GetEnvironmentVariable("ZOMBERA_INTERIOR_REVIEW_DIR");
                if (string.IsNullOrWhiteSpace(output)) throw new InvalidDataException("Set ZOMBERA_INTERIOR_REVIEW_DIR.");
                Directory.CreateDirectory(output);
                var paths = ZomberaWorldLocator.Resolve();
                var argv = OS.GetCmdlineUserArgs();
                var model = argv.Length > 0 ? argv[0] : null;
                if (model == "storey-perimeters")
                {
                    GodotEnterableBuildingSystem.ReviewStoreyPerimeters(System.Environment.GetEnvironmentVariable("ZOMBERA_KIT_REVIEW_INDEX") ?? paths.KitIndexPath, output);
                    GetTree().Quit();
                    return;
                }
                int level = argv.Length > 1 && int.TryParse(argv[1], out int requested) ? requested : 0;
                var testWorld = model == null ? null : AddCatalogShell(paths, model, level);
                var use = model ?? "house";
                var scene = new LoadedWorldSimScene { Buildings = new() { new WorldSimBuildingMeta { Use = use, Width = 13f, Depth = 11f, Height = 6f } } };
                var dresser = new GodotInteriorDresser();
                dresser.Initialize(this, scene, paths, testWorld);
                if (argv.Contains("home-review") || argv.Contains("home-amenities") || argv.Contains("resident-services")) dresser.HomeFitSamples = new();
                if (argv.Contains("resident-services")) dresser.ResidentRoutes = new();
                dresser.SyncExternalCutawayNow(0, level);
                if (argv.Length > 1 && argv[1] == "storeys")
                {
                    ReviewAllStoreys(dresser, testWorld, output);
                    GetTree().Quit();
                    return;
                }
                var initiallyVisible = dresser.ActiveVisibleRoomCount;
                for (var i = 0; i < dresser.ActiveInteriorDoorCount; i++) dresser.SetInteriorDoorOpen(i, true);
                if (level == 0 && argv.Contains("facility-view")) testWorld?.EnterReviewedFacility(dresser,model);
                for (int i = 0; i < 8; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                var slabs = GetNode<MultiMeshInstance3D>("ZomberaWalkableInteriors/InteriorRoomFloorsAndWalls");
                var finishes = ReadFinishes(slabs.Multimesh);
                var mask = (slabs.MaterialOverride as ShaderMaterial)?.GetShaderParameter("house_mask").AsGodotObject() as TextureLayered;
                var graphical = DisplayServer.GetName() != "headless";
                ReviewHome(dresser, output);
                var audit = dresser.AuditActiveFurniture();
                var cells = dresser.ActiveReviewRooms.Select(room => new { room.RoomId, room.Role, room.IsVisible, room.MinX, room.MaxX, room.MinZ, room.MaxZ }).ToArray();
                var doors = Enumerable.Range(0, dresser.ActiveInteriorDoorCount).Select(i =>
                {
                    dresser.TryGetActiveInteriorDoor(i, out var door);
                    return new { door.IsOpen, door.RoomA, door.RoomB, door.LocalX, door.LocalZ };
                }).ToArray();
                var geometryErrorM = testWorld?.RoomErrorMetres(dresser) ?? 0f;
                var fixtureBatches = GetNode<Node3D>("ZomberaWalkableInteriors/InteriorRealProps").GetChildren()
                    .OfType<MultiMeshInstance3D>().Where(node => node.Visible && node.Multimesh.VisibleInstanceCount > 0)
                    .Select(node => new { id = node.Name.ToString(), instances = node.Multimesh.VisibleInstanceCount,
                        surfaces = node.Multimesh.Mesh.GetSurfaceCount(), crafted = node.Multimesh.Mesh.SurfaceGetMaterial(0) is ShaderMaterial }).ToArray();
                var report = new { bedroomStorage = dresser.BedroomStorage, blockedBedroomRoutes = dresser.BlockedBedroomRoutes(), level = dresser.ActiveStoreyIndex, levels = dresser.AvailableStoreyCount, deckWorldY = dresser.ActiveDeckWorldY, fixtureBatches, geometryErrorM, cells, doors, overlaps = audit.Overlaps, kit = dresser.AuthoredKitId, sourceRoomCells = dresser.AuthoredRoomRoles,
                    coreFurniture = dresser.EssentialRoomFixtures, doorwayConflicts = audit.DoorClips,
                    initiallyVisible, finishes, gpuInstanceReadback = graphical, layers = mask?.GetLayers(), visibleSlabs = slabs.Multimesh.VisibleInstanceCount, realFurniture = dresser.RealPropsMatchedCount,
                    rooms = dresser.ActiveRoomCount, visibleRooms = dresser.ActiveVisibleRoomCount, doorsOpened = dresser.ActiveInteriorDoorCount,
                    distinctFurnitureMeshes = dresser.RealPropsGlbTypes, availableFurnitureMeshes = dresser.AvailableRealPropGlbs };
                File.WriteAllText(Path.Combine(output, "furnished-room.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
                if (dresser.BlockedBedroomRoutes() != 0 || dresser.ActiveStoreyIndex != level || (model != null && dresser.AuthoredKitId != model) || geometryErrorM > 0.025f || audit.Overlaps != 0 || audit.DoorClips != 0 || mask == null || !slabs.Multimesh.UseCustomData || dresser.RealPropsMatchedCount <= 0 || (graphical && finishes.Count == 0))
                    throw new InvalidDataException(JsonSerializer.Serialize(report));
                if (graphical)
                {
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var viewportImage = GetViewport().GetTexture().GetImage();
                    if (viewportImage.SavePng(Path.Combine(output, "furnished-room.png")) != Error.Ok) throw new IOException("Furnished room PNG failed.");
                    if (testWorld != null && argv.Contains("resident-services")) await CaptureResidentServices(dresser,output);
                    if (testWorld != null && argv.Contains("home-amenities")) await CaptureAmenities(dresser,output);
                    if (testWorld != null && argv.Contains("home-review")) await CaptureHome(dresser,testWorld,output);
                    if (testWorld != null && argv.Contains("shop-view")) await CaptureSalesFloor(testWorld, output);
                    if (testWorld != null && argv.Contains("civic-view")) await CaptureCivicRoom(testWorld, model, output, dresser.ActiveStoreyIndex, dresser.ActiveDeckWorldY);
                }
                if (testWorld != null && argv.Contains("retail-view")) await CheckRetail(testWorld,dresser,model,output,graphical);
                if (level > 0 && testWorld != null)
                {
                    var switchReport = VerifyFloorSwitch(dresser, level);
                    File.WriteAllText(Path.Combine(output, "storey-switch.json"), JsonSerializer.Serialize(switchReport));
                }
                GetTree().Quit();
            }
            catch (Exception ex) { GD.PushError(ex.ToString()); GetTree().Quit(1); }
        }

        private static void ReviewAllStoreys(GodotInteriorDresser dresser, ReviewWorld world, string output)
        {
            var floors = new List<object>();
            int available = dresser.AvailableStoreyCount;
            for (int level = 1; level < available; level++)
            {
                if (!dresser.InspectStorey(level)) throw new InvalidDataException($"Could not inspect floor {level}.");
                float error = world.RoomErrorMetres(dresser);
                var audit = dresser.AuditActiveFurniture();
                if (dresser.BlockedBedroomRoutes() != 0 || error > 0.025f || audit.Overlaps != 0 || audit.DoorClips != 0)
                    throw new InvalidDataException($"Floor {level}: geometry {error}, overlaps {audit.Overlaps}, conflicts {audit.DoorClips}.");
                if (dresser.HomeFitSamples != null) ReviewHome(dresser, output, $"-L{level}");
                floors.Add(new { level, error, wardrobes = dresser.BedroomStorage.Count, rooms = dresser.ActiveRoomCount, props = dresser.RealPropsMatchedCount,
                    deck = dresser.ActiveDeckWorldY, core = new Dictionary<string, string>(dresser.EssentialRoomFixtures) });
            }
            File.WriteAllText(Path.Combine(output, "storeys.json"), JsonSerializer.Serialize(floors));
        }

        private static object VerifyFloorSwitch(GodotInteriorDresser dresser, int level)
        {
            float upper = dresser.ActiveDeckWorldY;
            dresser.SetWalkedStorey(0, 0);
            float ground = dresser.ActiveDeckWorldY;
            if (dresser.ActiveStoreyIndex != 0 || upper - ground <= 1.5f)
                throw new InvalidDataException("Ground and inspected deck coincide.");
            var probe = dresser.ReviewOccupiedFloorProbe();
            var before = new List<WallCollisionSegment>();
            dresser.AppendActiveBuildingWallSegments(null, before);
            if (!dresser.InspectStorey(level) || dresser.ActiveStoreyIndex != level)
                throw new InvalidDataException("Unable to inspect upper storey.");
            var after = new List<WallCollisionSegment>();
            dresser.AppendActiveBuildingWallSegments(null, after);
            if (!before.SequenceEqual(after) || !dresser.TryGetActiveInteriorFloorY(probe.X, probe.Y, out float physicalY) || physicalY > ground + 0.08f)
                throw new InvalidDataException("Inspection changed physical room walls or floor.");
            dresser.SetWalkedStorey(0, level);
            if (dresser.BlockedBedroomRoutes() != 0 || dresser.ActiveStoreyIndex != level || MathF.Abs(dresser.ActiveDeckWorldY - upper) > 0.02f)
                throw new InvalidDataException("Walking storey did not match the selected deck.");
            return new { level, visualUpperY = upper, physicalGroundY = physicalY, groundDeckY = ground,
                collisionWallsPreserved = before.Count, walkingUpperY = dresser.ActiveDeckWorldY };
        }

        private ReviewWorld AddCatalogShell(ZomberaAssetPaths paths, string id, int level)
        {
            var path = System.Environment.GetEnvironmentVariable("ZOMBERA_KIT_REVIEW_INDEX") ?? paths.KitIndexPath;
            var library = new GodotKitLibrary(path);
            var kit = library.Entries.FindIndex(e => e.Name == id);
            if (kit < 0) throw new InvalidDataException($"Unknown shell {id} in {path}");
            var upper = library.GroundFloors[id].GetUpperFloor(level);
            var mesh = upper == null ? GodotKitBuildingStreamer.BuildGroundFloorCutawayMesh(library.Full(kit)) : library.Full(kit);
            var basis = Basis.FromEuler(new(0f, 0.41f, 0f)) * Basis.FromScale(new(1.05f, 1f, 0.93f));
            var shell = new MeshInstance3D { Name = "CutawayReview", Mesh = mesh,
                MaterialOverride = GodotKitLibrary.CreateBuildingMaterial(), Transform = new(basis, Vector3.Zero) };
            var kitRoot = new Node3D { Name = "KitBuildings" };
            AddChild(kitRoot);
            kitRoot.AddChild(shell);
            var bounds = shell.GlobalTransform * mesh.GetAabb();
            var camera = GetNode<Camera3D>("Camera3D");
            var center = bounds.GetCenter();
            center.Y = upper?.BaseY ?? 0f;
            camera.Size = Mathf.Max(11.8f, Mathf.Max(bounds.Size.X, bounds.Size.Z) * 0.95f);
            camera.Position = center + new Vector3(5.5f, 21.5f, 9f);
            camera.LookAt(center);
            if (OS.GetEnvironment("ZOMBERA_REVIEW_LANDING") == "1")
            {
                var band = KitLandingGraphics.Plan(library.GroundFloors[id]).Find(b => b.Level == level);
                if (band.Width <= 0f) throw new InvalidDataException($"{id} has no public stairwell marking on level {level}.");
                var focus = shell.GlobalTransform * band.Center;
                var forward = (basis * band.Forward).Normalized();
                camera.Projection = Camera3D.ProjectionType.Perspective;
                camera.Fov = 54f;
                camera.LookAtFromPosition(focus + Vector3.Up * 1.55f - forward, focus, forward);
            }
            return new ReviewWorld(library.GroundFloors[id], basis, shell, library, kit);
        }

        private sealed partial class ReviewWorld(KitGroundFloor building, Basis shellBasis, MeshInstance3D shell, GodotKitLibrary library, int kit) : IGodotWorldBuilder
        {
            internal float RoomErrorMetres(GodotInteriorDresser dresser)
            {
                var cells = dresser.ActiveReviewRooms.ToDictionary(room => room.RoomId);
                float maxError = 0f;
                var toLocal = Basis.FromEuler(new Vector3(0f, Mathf.Pi - 0.41f, 0f)) * shellBasis;
                var floor = (KitFloorPlan)building.GetUpperFloor(dresser.ActiveStoreyIndex) ?? building;
                foreach (var room in floor.Rooms)
                for (int i = 0; i < room.Rects.Length; i++)
                {
                    var rect = room.Rects[i];
                    var name = i == 0 ? room.Id : $"{room.Id}#{i}";
                    var a = toLocal * new Vector3(rect[0], 0f, rect[1]);
                    var b = toLocal * new Vector3(rect[2], 0f, rect[3]);
                    if (!cells.TryGetValue(name, out var cell)) return float.MaxValue;
                    float dx = (a.X + b.X) * 0.5f - cell.CenterX;
                    float dz = (a.Z + b.Z) * 0.5f - cell.CenterZ;
                    maxError = Mathf.Max(maxError, Mathf.Sqrt(dx * dx + dz * dz));
                    maxError = Mathf.Max(maxError, Mathf.Abs(Mathf.Abs(b.X - a.X) - cell.Width));
                    maxError = Mathf.Max(maxError, Mathf.Abs(Mathf.Abs(b.Z - a.Z) - cell.Depth));
                }
                return maxError;
            }

            public int RoadTriangleCount => 0;
            public int RoadJunctionCount => 0;
            public int RenderedBuildingCount => 1;
            public int LoadedKitCount => 1;
            public Vector2 ComputeCityFocus(LoadedWorldSimScene scene) => Vector2.Zero;
            public void BuildLightingAndSky(Node3D parent) { }
            public void BuildWorld(Node3D parent, LoadedWorldSimScene world, ZomberaAssetPaths paths, Vector2 focus) { }
            public void UpdateStreaming(Vector2 focusXZ, float dt) { }
            public void ApplyAtmosphere(float hours, WeatherPreset weather, Vector3? focus = null) { }
            public void ApplyGraphicsPreset(bool highQuality) { }
            public void SetBuildingRoofCutaway(int index, int maxFloor)
            {
                if (maxFloor == int.MaxValue) return;
                var full = library.Full(kit);
                shell.Mesh = building.GetUpperFloor(maxFloor) == null ? GodotKitBuildingStreamer.BuildGroundFloorCutawayMesh(full) : full;
            }
            public void TriggerVfxEvent(string kind, Vector3 worldPos, float scale = 1f) { }
        }

        private static SortedDictionary<string, int> ReadFinishes(MultiMesh mesh)
        {
            var counts = new SortedDictionary<string, int>();
            for (var i = 0; i < mesh.VisibleInstanceCount; i++)
            {
                int layer = Mathf.RoundToInt(mesh.GetInstanceCustomData(i).R) - 1;
                if (layer < 0) continue;
                string key = ((GodotKitLibrary.Finish)layer).ToString();
                counts[key] = counts.GetValueOrDefault(key) + 1;
            }
            return counts;
        }
    }
}
