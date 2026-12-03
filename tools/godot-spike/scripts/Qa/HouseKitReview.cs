// Renders the same instanced kit meshes used by the city, with fixed lighting for art review.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class HouseKitReview : Node3D
    {
        private enum ReviewView { Exterior, Entrance, OpenEntrance, GroundFloor, Storefront, Approach, Distant, EntryLight, TradeSign, Stairwell, StairLanding }
        private bool _dusk;
        private BuildingEntryLights _entryLights;
        private Camera3D _camera;
        private MultiMesh _pool;
        private readonly List<MeshInstance3D> _approaches = new();
        private EntranceBloodStains _entranceStains;
        private bool _hideEntranceBlood;
        private bool _shopDoor;
        private bool _landingMark;
        private readonly ActiveEntranceMask _mask = new();
        private GodotEnterableBuildingVisuals _interaction;

        public override async void _Ready()
        {
            try
            {
                await RenderKits();
                GetTree().Quit();
            }
            catch (Exception error)
            {
                GD.PushError(error.ToString());
                GetTree().Quit(1);
            }
        }

        private async Task RenderKits()
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length == 0)
                throw new ArgumentException("Supply an output directory, followed by optional kit IDs.");
            var output = Path.GetFullPath(args[0]);
            Directory.CreateDirectory(output);
            var requested = new HashSet<string>(args[1..], StringComparer.Ordinal);
            _dusk = requested.Remove("--dusk");
            _hideEntranceBlood = requested.Remove("--hide-entrance-blood");
            _shopDoor = requested.Remove("--shop-door");
            _landingMark = requested.Remove("--landing-mark");
            SetReviewDay(requested);
            var view = ReadView(requested);
            var all = requested.Count == 0;
            var indexPath = System.Environment.GetEnvironmentVariable("ZOMBERA_KIT_REVIEW_INDEX") ??
                ZomberaWorldLocator.Resolve().KitIndexPath;
            var lib = new GodotKitLibrary(indexPath);
            if (lib.Count == 0) throw new InvalidDataException("Building kit index is empty.");
            if (requested.Remove("--stairs-only"))
            {
                CheckStoreys(lib);
                return;
            }
            if (DisplayServer.GetName() == "headless") HouseEntryLightReview.Check(this);
            var material = GodotKitLibrary.CreateBuildingMaterial();
            LoadReferencePrint(material);
            int layerCount = ((TextureLayered)material.GetShaderParameter("house_albedo")).GetLayers();
            if (!new GodotInteriorDresser().VerifyDirectionalCutawaySelfTest())
                throw new InvalidDataException("Camera-side cutaway geometry or surface keys failed.");
            if (DisplayServer.GetName() != "headless") SetUpReview(material, view);
            var coverage = new List<string> { "kit,exterior_vertices,full_vertices,surface_layers,ground_floor_entrances,interior_doors,ground_floor_windows,sign_faces,distant_vertices" };
            for (int i = 0; i < lib.Count; i++)
            {
                var id = lib.Entries[i].Name;
                if (!all && !requested.Remove(id)) continue;
                await ReviewKit(lib, i, view, material, layerCount, output, coverage);
            }
            if (requested.Count != 0) throw new ArgumentException("Unknown kit IDs: " + string.Join(", ", requested));
            File.WriteAllLines(Path.Combine(output, "coverage.csv"), coverage);
            GD.Print($"Validated {coverage.Count - 1} kit exteriors and interiors.");
        }

        private async Task ReviewKit(GodotKitLibrary lib, int i, ReviewView view, ShaderMaterial material,
            int layerCount, string output, List<string> coverage)
        {
            string id = lib.Entries[i].Name;
            var mesh = lib.Exterior(i);
            var distant = lib.DistantExterior(i);
            var layers = new SortedSet<int>();
            int exterior = CheckSurfaces(id, mesh, layers, layerCount);
            int distantCount = CheckSurfaces(id, distant, layers, layerCount);
            int full = CheckSurfaces(id, lib.Full(i), layers, layerCount);
            var groundFloor = GodotKitBuildingStreamer.BuildGroundFloorCutawayMesh(lib.Full(i));
            CheckSurfaces(id, groundFloor, layers, layerCount);
            lib.GroundFloors.TryGetValue(id, out var floor);
            int entrances = HouseKitEntranceReview.Check(id, floor);
            if (_camera == null && floor != null)
            {
                CheckSignFaces(id, floor.Signs, mesh);
                CheckSignFaces(id, floor.Signs, distant);
                HouseDoorLeafReview.Check(lib, i, floor, _shopDoor);
                BuildingEntryAccessReview.Check(id, floor);
                KitStairWalkReview.Check(floor);
            }
            coverage.Add($"{id},{exterior},{full},{string.Join(' ', layers)},{entrances},{floor?.InteriorDoors?.Length ?? 0},{floor?.Windows?.Length ?? 0},{floor?.Signs?.Length ?? 0},{distantCount}");
            if (_camera == null) return;
            _pool.Mesh = view switch { ReviewView.GroundFloor => groundFloor, ReviewView.Distant => distant, _ => mesh };
            FitEntries(id, view == ReviewView.GroundFloor ? null : floor);
            if (!FrameBuilding(lib, i, id, floor, view, material)) return;
            if (_dusk) LightReviewLot(i, floor, view);
            await Capture(Path.Combine(output, id + ".png"));
        }

        private static Vector3 NearestEntranceFocus(Vector3 eye, KitEntrance[] doors)
        {
            if (doors == null) return eye;
            float nearest = float.PositiveInfinity;
            var focus = eye;
            foreach (var door in doors)
            {
                var anchor = new Vector3(door.X, door.Y + 1f, door.Z);
                float squared = eye.DistanceSquaredTo(anchor);
                if (squared >= nearest) continue;
                nearest = squared;
                focus = anchor;
            }
            return focus;
        }

        private static void SetReviewDay(HashSet<string> requested)
        {
            const string prefix = "--surface-day=";
            foreach (var arg in requested)
            {
                if (!arg.StartsWith(prefix, StringComparison.Ordinal)) continue;
                if (!int.TryParse(arg.AsSpan(prefix.Length), out int day) || day < 1 || day > 999)
                    throw new ArgumentException("Choose a surface day between 1 and 999.");
                ZomberaMain.SetSurfaceExposureDay(day);
                requested.Remove(arg);
                return;
            }
        }

        private static ReviewView ReadView(HashSet<string> requested)
        {
            var entrance = requested.Remove("--entrance");
            var groundFloor = requested.Remove("--inside");
            var shop = requested.Remove("--storefront");
            var blade = requested.Remove("--trade-sign");
            var approach = requested.Remove("--approach");
            var open = requested.Remove("--open-entrance");
            var distant = requested.Remove("--distant");
            var lamp = requested.Remove("--entry-light");
            var stairs = requested.Remove("--stairwell");
            var landing = requested.Remove("--stair-landing");
            if (Convert.ToInt32(entrance) + Convert.ToInt32(groundFloor) + Convert.ToInt32(open) +
                Convert.ToInt32(shop) + Convert.ToInt32(blade) + Convert.ToInt32(approach) + Convert.ToInt32(distant) + Convert.ToInt32(lamp) +
                Convert.ToInt32(stairs) + Convert.ToInt32(landing) > 1)
                throw new ArgumentException("Choose one camera view per run.");
            if (stairs) return ReviewView.Stairwell;
            if (landing) return ReviewView.StairLanding;
            if (lamp) return ReviewView.EntryLight;
            if (distant) return ReviewView.Distant;
            if (approach) return ReviewView.Approach;
            if (shop) return ReviewView.Storefront;
            if (blade) return ReviewView.TradeSign;
            if (open) return ReviewView.OpenEntrance;
            if (entrance) return ReviewView.Entrance;
            return groundFloor ? ReviewView.GroundFloor : ReviewView.Exterior;
        }

        private void SetUpReview(ShaderMaterial material, ReviewView view)
        {
            _camera = SetUpStudio();
            if (_dusk) material.SetShaderParameter("night_windows", 1f);
            _pool = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true };
            var instance = new MultiMeshInstance3D { Multimesh = _pool, MaterialOverride = material };
            AddChild(instance);
            if (view == ReviewView.GroundFloor) instance.SetInstanceShaderParameter("clip_y", 2.15f);
        }

        private void FitEntries(string kit, KitGroundFloor floor)
        {
            _entranceStains ??= new EntranceBloodStains(this);
            int count = floor?.Doors?.Length ?? 0;
            for (int i = 0; i < count; i++)
            {
                if (i == _approaches.Count)
                {
                    var entry = new MeshInstance3D();
                    AddChild(entry);
                    _approaches.Add(entry);
                }
                var d = floor.Doors[i];
                var plan = BuildingEntryAccess.Fit(new Vector3(d.X, d.Y, d.Z), new Vector3(d.Nx, 0, d.Nz),
                    d.Width, d.Profile == "sectional", static (_, _) => 0f);
                plan.SetKitFinish(kit);
                _approaches[i].Mesh = BuildingEntryAccess.BuildVisual(plan);
                if (!_hideEntranceBlood) _entranceStains.Add(plan, Vector2.Zero);
            }
            for (int i = 0; i < _approaches.Count; i++) _approaches[i].Visible = i < count;
            _entranceStains.Flush();
            GD.Print($"[KitReview] {kit} dried entrance stains={_entranceStains.VisibleCount}");
        }

        private async Task Capture(string path)
        {
            _pool.InstanceCount = 1;
            _pool.SetInstanceTransform(0, Transform3D.Identity);
            _pool.SetInstanceCustomData(0, Colors.White);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (image.SavePng(path) != Error.Ok) throw new IOException($"Failed to save {path}.");
        }

        private static int CheckSurfaces(string id, Mesh mesh, SortedSet<int> layers, int layerCount)
        {
            if (mesh?.GetSurfaceCount() != 1) throw new InvalidDataException($"{id} did not batch into one surface.");
            var arrays = mesh.SurfaceGetArrays(0);
            var keys = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            if (keys.Length == 0 || keys.Length != arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array().Length)
                throw new InvalidDataException($"{id} is missing surface assignments.");
            foreach (var key in keys)
            {
                var role = Mathf.RoundToInt(key.Y);
                if (key.X < 1 || key.X > layerCount || role < 1 || role > 21)
                    throw new InvalidDataException($"{id} has an unmapped surface {key}.");
                layers.Add((int)key.X - 1);
            }
            return keys.Length;
        }

        private static void CheckSignFaces(string kit, KitSignFace[] signs, Mesh mesh)
        {
            if (signs is not { Length: > 0 }) return;
            var arrays = mesh.SurfaceGetArrays(0);
            var roles = arrays[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            var positions = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals = arrays[(int)Mesh.ArrayType.Normal].AsVector3Array();
            foreach (var sign in signs)
            {
                var normal = new Vector3(sign.Nx, 0, sign.Nz).Normalized();
                var right = Vector3.Up.Cross(normal);
                var center = new Vector3(sign.X, sign.Y, sign.Z) + normal * 0.003f;
                int vertices = 0;
                for (int i = 0; i < roles.Length; i++)
                {
                    if (Mathf.RoundToInt(roles[i].Y) != 18 || normals[i].Dot(normal) < 0.99f) continue;
                    var delta = positions[i] - center;
                    if (Mathf.Abs(delta.Dot(normal)) < 0.001f && Mathf.Abs(delta.Y) <= sign.Height * 0.5f + 0.001f &&
                        Mathf.Abs(delta.Dot(right)) <= sign.Width * 0.5f + 0.001f) vertices++;
                }
                if (vertices < 4) throw new InvalidDataException($"{kit} sign {sign.Id} has no fitted lettering.");
            }
        }

        private Camera3D SetUpStudio()
        {
            var environment = new Godot.Environment
            {
                BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = _dusk ? new Color(0.18f, 0.22f, 0.28f) : new Color(0.76f, 0.80f, 0.84f),
                AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = new Color(0.87f, 0.91f, 1f),
                AmbientLightEnergy = _dusk ? 0.18f : 0.65f,
                SsaoEnabled = true,
            };
            AddChild(new WorldEnvironment { Environment = environment });
            AddChild(new DirectionalLight3D
            {
                RotationDegrees = new Vector3(-44f, 32f, 0f),
                LightColor = new Color(1f, 0.94f, 0.84f), LightEnergy = _dusk ? 0.17f : 1.65f, ShadowEnabled = true,
                DirectionalShadowMaxDistance = 260f,
            });
            AddChild(new MeshInstance3D
            {
                Mesh = new PlaneMesh { Size = new Vector2(1000f, 1000f) },
                Position = new Vector3(0f, -0.025f, 0f),
                MaterialOverride = new StandardMaterial3D { AlbedoColor = new Color(0.49f, 0.52f, 0.51f), Roughness = 1 },
            });
            var camera = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Current = true };
            AddChild(camera);
            return camera;
        }

        private bool PrepareEntrance(string id, KitGroundFloor floor, ReviewView view, ShaderMaterial material,
            GodotKitLibrary library, int index)
        {
            if (floor?.Doors is { Length: > 0 })
            {
                int doorIndex = _shopDoor ? Array.FindIndex(floor.Doors, d => d.Profile == "storefront") : 0;
                if (doorIndex < 0) throw new InvalidDataException($"{id} has no glazed shop entrance.");
                var entry = floor.Doors[doorIndex];
                if (view == ReviewView.OpenEntrance)
                {
                    _interaction ??= new GodotEnterableBuildingVisuals();
                    _interaction.Initialize(this);
                    var proxy = new EnterableBuildingProxy { BuildingUse = HouseKitEntranceReview.IsResidential(id) ? "residential" : "service" };
                    if (!GodotKitBuildingStreamer.FitEntranceVisuals(library, index, floor, Transform3D.Identity, proxy))
                        throw new InvalidDataException($"{id} has an invalid ground-floor entrance.");
                    proxy.Doors[doorIndex].State = EnterableDoorState.Open;
                    proxy.Doors[doorIndex].CurrentAngleRad = -1.15f;
                    var active = new[] { proxy };
                    _mask.Sync(active, material);
                    _interaction.SyncProxies(active, hasKitWorld: true);
                    _pool.Mesh = library.Full(index);
                }
                FrameEntrance(_camera, new Vector3(entry.X, entry.Y + entry.Height * 0.5f, entry.Z),
                    new Vector3(entry.Nx, 0f, entry.Nz));
                return true;
            }
            var slots = library.GetArchMeta(index).ExteriorDoors;
            if (view == ReviewView.OpenEntrance || slots.Length == 0)
            {
                GD.Print($"{id}: no authored entrance to preview.");
                return false;
            }
            var first = slots[0];
            FrameEntrance(_camera, new Vector3(first.LocalX, first.MinY + 1f, first.LocalZ),
                new Vector3(first.OutX, 0f, first.OutZ));
            return true;
        }

        private static void FrameApproach(Camera3D camera, KitEntrance[] doors)
        {
            var d = Array.Find(doors, door => door.Profile == "sectional") ?? doors[0];
            var face = new Vector3(d.Nx, 0, d.Nz);
            var center = new Vector3(d.X, d.Y + d.Height * 0.37f, d.Z) + face * 0.9f;
            float distance = Mathf.Max(5.7f, d.Width * 1.55f);
            camera.Projection = Camera3D.ProjectionType.Perspective;
            camera.Fov = 52;
            camera.LookAtFromPosition(center + face * distance + Vector3.Up.Cross(face) * distance * 0.58f +
                Vector3.Up * distance * 0.34f, center, Vector3.Up);
        }

        private static void FrameShop(Camera3D camera, KitSignFace sign)
        {
            var normal = new Vector3(sign.Nx, 0, sign.Nz);
            var right = Vector3.Up.Cross(normal);
            var target = new Vector3(sign.X, Mathf.Max(1.9f, sign.Y - 1.30f), sign.Z);
            float distance = Mathf.Clamp(sign.Width * 1.48f, 10.0f, 22f);
            camera.Projection = Camera3D.ProjectionType.Perspective;
            camera.Fov = 43f;
            camera.LookAtFromPosition(target + normal * distance + right * (distance * 0.18f) +
                Vector3.Up * 0.42f, target, Vector3.Up);
        }

        private static void FrameTradeSign(Camera3D camera, KitSignFace blade, KitSignFace fascia)
        {
            var center = new Vector3(blade.X, blade.Y, blade.Z);
            var alongStreet = new Vector3(blade.Nx, 0, blade.Nz);
            var street = new Vector3(fascia.Nx, 0, fascia.Nz);
            camera.Projection = Camera3D.ProjectionType.Perspective;
            camera.Fov = 31f;
            camera.LookAtFromPosition(center + alongStreet * 1.85f + street * 0.70f - Vector3.Up * .11f, center, Vector3.Up);
        }

        private static void FrameEntrance(Camera3D camera, Vector3 center, Vector3 normal)
        {
            camera.Projection = Camera3D.ProjectionType.Perspective;
            camera.Fov = 36f;
            camera.LookAtFromPosition(center + normal * 4.8f + normal.Cross(Vector3.Up) * 0.9f + Vector3.Up * 0.22f,
                center, Vector3.Up);
        }

        private static void FrameEntryLight(Camera3D camera, KitEntrance[] doors)
        {
            var door = Array.Find(doors, d => d.Kind == "front_door" || d.Kind == "storefront")
                ?? Array.Find(doors, d => d.Profile is not ("service" or "sectional")) ?? doors[0];
            var face = new Vector3(door.Nx, 0f, door.Nz);
            var center = new Vector3(door.X, door.Y + 1.55f, door.Z);
            camera.Projection = Camera3D.ProjectionType.Perspective;
            camera.Fov = 36f;
            camera.LookAtFromPosition(center + face * 2.8f + face.Cross(Vector3.Up) * 0.45f, center, Vector3.Up);
        }

        private void Frame(Camera3D camera, Aabb bounds, bool interior)
        {
            var center = bounds.GetCenter();
            var direction = new Vector3(0.65f, interior ? 1.85f : 0.48f, 1f).Normalized();
            camera.LookAtFromPosition(center + direction * (bounds.Size.Length() + 10f), center, Vector3.Up);
            var view = GetViewport().GetVisibleRect().Size;
            var basis = camera.GlobalBasis.Inverse();
            float halfHeight = 0;
            for (var i = 0; i < 8; i++)
            {
                var corner = basis * (bounds.GetEndpoint(i) - center);
                var fitWidth = Mathf.Abs(corner.X) * view.Y / view.X;
                halfHeight = Mathf.Max(halfHeight, Mathf.Max(Mathf.Abs(corner.Y), fitWidth));
            }
            camera.Projection = Camera3D.ProjectionType.Orthogonal;
            camera.Size = halfHeight * 2.15f;
        }
    }
}
