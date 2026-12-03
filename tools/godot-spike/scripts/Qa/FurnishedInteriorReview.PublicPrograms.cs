// Render and validate the installed public room programs through the production dresser.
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
        private async Task CapturePublicPrograms(ReviewWorld world, string kit, string output)
        {
            if (GodotInteriorBindingsLoader.IsResidentialUse("courthouse") || GodotInteriorBindingsLoader.IsResidentialUse("warehouse")
                || GodotInteriorBindingsLoader.IsResidentialUse("funeral-home") || !GodotInteriorBindingsLoader.IsResidentialUse("farmhouse")
                || !GodotInteriorBindingsLoader.IsResidentialUse("townhouse-row-five") || !GodotInteriorBindingsLoader.IsResidentialUse("house-home-office"))
                throw new InvalidDataException("Building use conflates a civic and residential kit.");
            var root = GetNode<Node3D>("ZomberaWalkableInteriors/InteriorRealProps");
            var batches = root.GetChildren().OfType<MultiMeshInstance3D>().ToArray();
            var camera = GetNode<Camera3D>("Camera3D");
            var env = GetNode<WorldEnvironment>("WorldEnvironment").Environment;
            env.AmbientLightEnergy = .96f;
            // The city has an outdoor reflection sky. The little approval scene defines only a
            // flat backdrop, which leaves even nearby stainless and galvanised surfaces black.
            env.Sky = new Sky { SkyMaterial = new ProceduralSkyMaterial {
                SkyTopColor = new Color(.55f,.66f,.78f), SkyHorizonColor = new Color(.86f,.87f,.84f),
                GroundHorizonColor = new Color(.74f,.72f,.66f), GroundBottomColor = new Color(.32f,.31f,.29f)
            }};
            env.ReflectedLightSource = Godot.Environment.ReflectionSource.Sky;
            bool facilityView=OS.GetCmdlineUserArgs().Contains("facility-view");
            var programs=CivicProgram.InKit(kit).Where(p => CivicProgram.Facilities.Contains(p)==facilityView && world.HasCivicProgram(p)).ToArray();
            if (programs.Length==0) throw new InvalidDataException($"No requested program on the selected {kit} deck");
            foreach (var p in programs)
            {
                var selected = batches.Where(b => b.Name.ToString() == "PropMM_"+p.Primary ||
                    b.Name.ToString() == "PropMM_"+p.Companion || b.Name.ToString() == "PropMM_"+p.Seating);
                var fixtures = world.ReadCivicFixtures(selected,p.Role);
                world.VerifyProgramRooms(p,fixtures);
                var deckError=fixtures.Max(f=>Mathf.Abs(f.Frame.Origin.Y+f.Bounds.Position.Y*f.Frame.Basis.Y.Length() - world.ReviewDeckY - .022f));
                if(deckError>.012f) throw new InvalidDataException($"{p.Primary} is {deckError:F3} m away from its specified deck placement.");
                var primary = fixtures.Where(f => f.Id == p.Primary).ToList();
                var heroRoom = primary.GroupBy(f=>f.Room).OrderByDescending(g=>g.Count()).First().Key;
                var room = fixtures.Where(f=>f.Room == heroRoom).ToList();
                var centre = room.Aggregate(Vector3.Zero,(sum,f)=>sum+f.Center)/room.Count;
                var hero = room.Where(f=>f.Id==p.Primary).OrderBy(f=>f.Center.DistanceSquaredTo(centre)).First();
                var destination = Path.Combine(output,p.Round+"-"+p.Primary[6..]);
                Directory.CreateDirectory(destination);
                world.FrameProgramRoom(camera,heroRoom,hero,room.Count);
                await CaptureShopView(destination,"room");
                FrameProgramFixture(camera,hero,p.Layout,world);
                await CaptureShopView(destination,"fixture");
                if (p.Companion != null)
                {
                    var extra=room.First(f=>f.Id==p.Companion);
                    FrameProgramFixture(camera,extra,p.Layout,world);
                    await CaptureShopView(destination,"companion");
                }
                var counts=fixtures.GroupBy(f=>(f.Room,f.Id)).Select(g=>new {room=g.Key.Room,fixture=g.Key.Id,count=g.Count()});
                File.WriteAllText(Path.Combine(destination,"installed.json"),JsonSerializer.Serialize(new {
                    kit,round=p.Round,level=world.CivicLevel,heroRoom,counts,deckWorldY=world.ReviewDeckY,maxDeckErrorM=deckError,verifiedAllEightCorners=true
                },new JsonSerializerOptions{WriteIndented=true}));
            }
        }

        private static void FrameProgramFixture(Camera3D camera,CivicFixture hero,CivicLayout layout,ReviewWorld world)
        {
            var span = hero.Bounds.Size;
            if (layout == CivicLayout.Bowling)
            {
                var pins=hero.Frame*new Vector3(0,.22f,hero.Bounds.Position.Z+1.22f);
                var towards=(hero.Frame.Basis*Vector3.Back).Normalized();
                camera.Size=2.95f;
                camera.LookAtFromPosition(pins+towards*3.1f+towards.Cross(Vector3.Up)*.68f+Vector3.Up*1.55f,pins);
                return;
            }
            float sign = layout == CivicLayout.Court ? -1f : 1f;
            var front = (hero.Frame.Basis * Vector3.Back).Normalized()*sign;
            var side = front.Cross(Vector3.Up);
            camera.Size = Mathf.Clamp(Mathf.Max(span.X*.89f,Mathf.Max(span.Y*1.55f,span.Z*1.3f)),1.65f,4.7f);
            float d = Mathf.Clamp(Mathf.Max(span.X*.6f,span.Z*.9f),1.15f,2.9f);
            var a = world.BestInteriorView(hero, front*d, side*d*.57f);
            camera.LookAtFromPosition(a + Vector3.Up*d*.77f,hero.Center);
        }

        private sealed partial class ReviewWorld
        {
            internal void EnterReviewedFacility(GodotInteriorDresser dresser,string kit)
            {
                var programs=CivicProgram.Facilities.Where(p=>p.Kit==kit).ToArray();
                if(dresser.ActiveReviewRooms.Any(r=>r.IsVisible && programs.Any(p=>p.Owns(r.RoomId,r.Role)))) return;
                // The motel's street-accessed guest units are separate from the service wing.
                // Enter the actual wing through the same observer refresh as a spawned player.
                var target=building.Rooms.FirstOrDefault(r=>programs.Any(p=>p.Owns(r.Id,r.Role)));
                if(target==null) return;
                var cell=target.Rects[0];
                var at=shell.GlobalTransform*new Vector3((cell[0]+cell[2])*.5f,building.GroundY+.1f,(cell[1]+cell[3])*.5f);
                dresser.ActivateCutawayForOwnedSpawnNow(0,at);
            }

            internal int CivicLevel {get; private set;}
            private KitFloorPlan CivicDeck => (KitFloorPlan)building.GetUpperFloor(CivicLevel) ?? building;
            private float CivicFloorY => building.GetUpperFloor(CivicLevel)?.BaseY ?? building.GroundY;
            internal float ReviewDeckY {get; private set;}
            internal void SetCivicDeck(int level,float worldY)
            {
                CivicLevel=level;
                ReviewDeckY=worldY;
                // The active streamer clips the shell at the inspected deck's 1.28 m cutaway rim.
                if(level>0) shell.SetInstanceShaderParameter("clip_y",worldY+1.28f);
            }
            internal bool HasCivicProgram(CivicProgram p) => CivicDeck.Rooms.Any(r=>p.Owns(r.Id,r.Role));

            internal void VerifyProgramRooms(CivicProgram program,List<CivicFixture> fixtures)
            {
                var plans=CivicDeck.Rooms.Where(r=>program.Owns(r.Id,r.Role)).ToArray();
                if (fixtures.Count==0 || plans.Length==0) throw new InvalidDataException($"Missing {program.Primary}");
                foreach(var fixture in fixtures)
                    if(!program.Owns(fixture.Room,program.Role)) throw new InvalidDataException($"{fixture.Id} in incorrect {fixture.Room}");
                foreach(var plan in plans)
                {
                    if(!fixtures.Any(f=>f.Room==plan.Id && f.Id==program.Primary)) throw new InvalidDataException($"No {program.Primary} in {plan.Id}");
                    if(program.Companion!=null && !fixtures.Any(f=>f.Room==plan.Id && f.Id==program.Companion))
                        throw new InvalidDataException($"No {program.Companion} in {plan.Id}");
                }
                if(program.Layout==CivicLayout.Classroom) VerifyAudienceFacing(fixtures,program.Primary,program.Companion,Vector3.Forward);
                if(program.Layout==CivicLayout.Court) VerifyAudienceFacing(fixtures,program.Seating,program.Primary,Vector3.Back);
                if(program.Layout==CivicLayout.Nave) VerifyPewDirection(fixtures);
            }

            private static void VerifyAudienceFacing(List<CivicFixture> fixtures,string seats,string focus,Vector3 forward)
            {
                foreach(var group in fixtures.GroupBy(f=>f.Room))
                {
                    var board=group.Single(f=>f.Id==focus);
                    if (!group.Any(f=>f.Id==seats)) throw new InvalidDataException($"Missing {seats} in {group.Key}");
                    foreach(var desk in group.Where(f=>f.Id==seats))
                        if ((board.Center-desk.Center).Dot((desk.Frame.Basis*forward).Normalized()) < .1f)
                            throw new InvalidDataException($"{seats} faces away from {focus} in {group.Key}");
                }
            }

            private void VerifyPewDirection(List<CivicFixture> pews)
            {
                var rect=CivicDeck.Rooms.Single(r=>r.Id=="l0_chancel").Rects[0];
                var altar=shell.GlobalTransform*new Vector3((rect[0]+rect[2])*.5f,building.GroundY,(rect[1]+rect[3])*.5f);
                foreach (var pew in pews)
                    if((altar-pew.Center).Dot((pew.Frame.Basis*Vector3.Back).Normalized())<0f)
                        throw new InvalidDataException("Nave seating faces away from the chancel");
            }

            internal Vector3 BestInteriorView(CivicFixture hero, Vector3 front, Vector3 side)
            {
                var room = CivicDeck.Rooms.First(r=>r.Id==hero.Room);
                var inv = shell.GlobalTransform.AffineInverse();
                var target = inv*hero.Center;
                var cell = room.Rects.First(r=>target.X>=r[0] && target.Z>=r[1] && target.X<=r[2] && target.Z<=r[3]);
                var centre = shell.GlobalTransform*new Vector3((cell[0]+cell[2])*.5f,target.Y,(cell[1]+cell[3])*.5f);
                var view = inv*(hero.Center + front + side*(side.Dot(centre-hero.Center)>=0f ? 1f : -1f));
                view.X=Mathf.Clamp(view.X,cell[0]+.27f,cell[2]-.27f);
                view.Z=Mathf.Clamp(view.Z,cell[1]+.27f,cell[3]-.27f);
                return shell.GlobalTransform*view;
            }

            internal void FrameProgramRoom(Camera3D camera,string id,CivicFixture hero,int count)
            {
                var plan=CivicDeck.Rooms.First(r=>r.Id==id);
                var point=shell.GlobalTransform.AffineInverse()*hero.Center;
                var rect=plan.Rects.First(q=>point.X>=q[0] && point.X<=q[2] && point.Z>=q[1] && point.Z<=q[3]);
                var centre=shell.GlobalTransform*new Vector3((rect[0]+rect[2])*.5f,CivicFloorY+.38f,(rect[1]+rect[3])*.5f);
                var dir=(hero.Frame.Basis*Vector3.Back).Normalized();
                var extent=Mathf.Max(rect[2]-rect[0],rect[3]-rect[1]);
                float depth=Mathf.Clamp(extent*.16f,1.1f,3.6f);
                camera.Size=Mathf.Clamp(extent*.79f,3.4f,count>1?15f:9f);
                var target=count>1?centre:hero.Center.Lerp(centre,.38f);
                camera.LookAtFromPosition(target+dir*depth+dir.Cross(Vector3.Up)*depth*.33f+Vector3.Up*depth*2.45f,target);
            }
        }
    }
}
