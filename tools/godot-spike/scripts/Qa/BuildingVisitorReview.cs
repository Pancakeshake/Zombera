// Exercise the actual kit atlas, merged geometry, room graph and interactive floor directory.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class BuildingVisitorReview : Node
    {
        internal sealed record Print(string Code, float X, float Y, float Z, float Nx, float Nz, float Width, float Height);

        internal static List<Print> ReadPrints(Mesh mesh)
        {
            var prints = new List<Print>();
            var arr=mesh.SurfaceGetArrays(0);
            var verts=arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            var normals=arr[(int)Mesh.ArrayType.Normal].AsVector3Array();
            var keys=arr[(int)Mesh.ArrayType.TexUV2].AsVector2Array();
            var uv=arr[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            for (int i=0; i+3<verts.Length; i++)
            {
                int role=Mathf.RoundToInt(keys[i].Y);
                if (role is not (18 or 21)) continue;
                var code=KitDoorNotices.CodeAt(uv[i]);
                if (code==null) continue;
                if ((code=="EXIT") != (role==21) || KitDoorNotices.CodeAt(uv[i+3])!=code)
                    throw new InvalidDataException($"Plate {code} lost its atlas corners or surface role.");
                var center=(verts[i]+verts[i+2])*.5f; var n=normals[i];
                prints.Add(new(code,center.X,center.Y,center.Z,n.X,n.Z,verts[i].DistanceTo(verts[i+3]),verts[i].DistanceTo(verts[i+1])));
                i+=3;
            }
            return prints;
        }

        public override async void _Ready()
        {
            try
            {
                var args=OS.GetCmdlineUserArgs();
                var output=args[0]; Directory.CreateDirectory(output);
                var lib=new GodotKitLibrary(System.Environment.GetEnvironmentVariable("ZOMBERA_KIT_REVIEW_INDEX") ?? ZomberaWorldLocator.Resolve().KitIndexPath);
                if (args[1]=="plans") CheckPlans(lib,output);
                else if (args[1]=="prints") CheckPrints(lib,output,args[2..]);
                else
                {
                    var plan=new KitVisitorPlan(lib.GroundFloors[args[1]]);
                    var start=plan.Rooms.Values.First(r => r.Level==1 && r.ExitStep!=null && r.Source.Role!="Stairwell");
                    var ui=new BuildingVisitorDirectory(); AddChild(ui); ui.Open(0,plan,1,start); ui.TraceExit();
                    if (args.Length>2 && args[2]=="directions") ShowDirections(plan,ui,start);
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    await ToSignal(RenderingServer.Singleton,RenderingServer.SignalName.FramePostDraw);
                    using var frame=GetViewport().GetTexture().GetImage();
                    if (frame.SavePng(Path.Combine(output,"directory.png"))!=Error.Ok) throw new IOException("Directory capture failed.");
                }
                GetTree().Quit();
            }
            catch(Exception ex) { GD.PushError(ex.ToString()); GetTree().Quit(1); }
        }

        private static void ShowDirections(KitVisitorPlan plan,BuildingVisitorDirectory ui,KitVisitorPlan.Room start)
        {
            var ground=KitVisitorPlan.Route(start)[^1].From;
            ui.SelectRoom(ground); ui.SetStart();
            ui.Search("nonexistent-room-qa");
            if (ui.SearchResults.Count!=0) throw new InvalidDataException("Empty query results should clear the room list.");
            ui.Search(start.Label.ToUpperInvariant());
            if (!ui.SearchResults.Contains(start)) throw new InvalidDataException("Cross-storey search lost the upper room.");
            ui.SelectRoom(start); ui.TraceToSelected();
            if (ui.ViewedLevel!=start.Level || ui.RouteLength==0) throw new InvalidDataException("Could not trace to the selected room.");
        }

        private static void CheckPrints(GodotKitLibrary lib,string output,string[] kits)
        {
            foreach (var id in kits)
            {
                int k=lib.Entries.FindIndex(e=>e.Name==id);
                if (k<0) throw new InvalidDataException(id);
                var full=ReadPrints(lib.Full(k)); var near=ReadPrints(lib.Exterior(k));
                if (near.Any(p=>p.Code is not ("BAKE" or "CAFE" or "CHEM" or "RETAIL" or "MARKET")))
                    throw new InvalidDataException(id+" printed internal rooms on its street mesh.");
                File.WriteAllText(Path.Combine(output,id+".json"),JsonSerializer.Serialize(new {full,near}));
            }
        }

        private static void CheckPlans(GodotKitLibrary lib,string output)
        {
            var summary=new Dictionary<string,object>();
            foreach (var (id,kit) in lib.GroundFloors)
            {
                var plan=new KitVisitorPlan(kit);
                CheckPassageCollision(kit);
                int routes=0,high=0,roomPaths=0;
                foreach (var room in plan.Rooms.Values)
                {
                    var route=KitVisitorPlan.Route(room);
                    if (route.Count==0) continue;
                    var seen=new HashSet<KitVisitorPlan.Room>();
                    if (route[^1].Step.Kind is not ("exit" or "open exit") || route[^1].From.Level!=0) throw new InvalidDataException(id+" missing ground exit");
                    foreach (var (from,step) in route)
                        if (!seen.Add(from) || (step.To!=null && !from.Links.Exists(e=>e.To==step.To && e.At==step.At)))
                            throw new InvalidDataException(id+" invalid route transition");
                    var origin=route[^1].From;
                    var outbound=KitVisitorPlan.Between(origin,room);
                    if (origin!=room && (outbound.Count==0 || outbound[0].From!=origin || outbound[^1].Step.To!=room))
                        throw new InvalidDataException(id+" missing point-to-point route to "+room.Label);
                    if (outbound.Any(pair=>!pair.From.Links.Contains(pair.Step))) throw new InvalidDataException(id+" route crossed a wall");
                    roomPaths++;
                    routes++;
                    if (room.Level>0) high++;
                }
                summary[id]=new { floors=plan.Floors.Count,rooms=plan.Rooms.Count,routes,roomPaths,upperRoutes=high,stairs=plan.ConnectedStairs,exits=plan.ExitCount,
                    unlinked=plan.Rooms.Values.Where(r=>r.ExitStep==null).Select(r=>r.Source.Id).ToArray() };
            }
            File.WriteAllText(Path.Combine(output,"plans.json"),JsonSerializer.Serialize(summary));
        }

        private static void CheckPassageCollision(KitGroundFloor kit)
        {
            if (kit.ExteriorPassages is not { Length: > 0 }) return;
            var proxy=new EnterableBuildingProxy();
            if (!AuthoredBuildingPerimeter.TryFit(kit, Transform3D.Identity, proxy) || proxy.Doors.Count!=kit.Doors.Length)
                throw new InvalidDataException(kit.KitId+" open passage created an interactive door");
            var walls=new List<WallCollisionSegment>();
            proxy.Perimeter.AppendWalls(proxy,walls);
            foreach (var portal in kit.ExteriorPassages)
            {
                var center=new Vector2(portal.X,portal.Z);
                foreach (var wall in walls)
                {
                    var closest=Geometry2D.GetClosestPointToSegment(center,new(wall.Ax,wall.Az),new(wall.Bx,wall.Bz));
                    if (center.DistanceTo(closest)<.16f) throw new InvalidDataException(kit.KitId+" collision across open arch");
                }
            }
        }
    }
}
