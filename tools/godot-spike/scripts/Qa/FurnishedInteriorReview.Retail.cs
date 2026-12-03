// Verify the actual fitted retail assets in the streamed room dresser, then frame the installed fixture.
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
        private async Task CheckRetail(ReviewWorld world,GodotInteriorDresser dresser,string model,string output,bool graphical)
        {
            var requested=OS.GetCmdlineUserArgs().FirstOrDefault(id=>RetailFixtureCatalog.All.Any(f=>f.Id==id));
            var fixture=RetailFixtureCatalog.All.First(f=>f.Kit==model && (requested==null || f.Id==requested));
            var rooms=dresser.EssentialRoomFixtures.Where(pair=>pair.Value==fixture.Id).Select(pair=>pair.Key).ToArray();
            if (rooms.Length==0) throw new InvalidDataException(model+" did not install "+fixture.Id);
            var parent=GetNode<Node3D>("ZomberaWalkableInteriors/InteriorRealProps");
            var batch=parent.GetChildren().OfType<MultiMeshInstance3D>().Single(b=>b.Name.ToString()=="PropMM_"+fixture.Id);
            var mm=batch.Multimesh;
            if (mm.Mesh.GetSurfaceCount()!=1 || mm.Mesh.SurfaceGetMaterial(0) is not ShaderMaterial || mm.VisibleInstanceCount<=0)
                throw new InvalidDataException(model+" invalid visible batch or shared material");
            if (graphical)
            {
                var hero=world.CheckRetailPositions(fixture,batch);
                var camera=GetNode<Camera3D>("Camera3D");
                var environment=GetNode<WorldEnvironment>("WorldEnvironment").Environment;
                environment.AmbientLightEnergy=.96f;
                environment.Sky=new Sky {SkyMaterial=new ProceduralSkyMaterial {
                    SkyTopColor=new(.55f,.66f,.78f), SkyHorizonColor=new(.86f,.87f,.84f),
                    GroundHorizonColor=new(.74f,.72f,.66f), GroundBottomColor=new(.32f,.31f,.29f) }};
                environment.ReflectedLightSource=Godot.Environment.ReflectionSource.Sky;
                var focus=hero*mm.Mesh.GetAabb().GetCenter();
                var outward=(hero.Basis*(fixture.Layout=="booths"?Vector3.Right:Vector3.Back)).Normalized();
                var side=outward.Cross(Vector3.Up);
                camera.Projection=Camera3D.ProjectionType.Orthogonal;
                camera.Size=.32f+Mathf.Max(fixture.Envelope.Y*1.18f,Mathf.Max(fixture.Envelope.X,fixture.Envelope.Z)*.94f);
                camera.LookAtFromPosition(focus+outward*1.55f+side*.72f+Vector3.Up*.83f,focus);
                await CaptureShopView(output,"fixture");
            }
            File.WriteAllText(Path.Combine(output,"retail.json"),JsonSerializer.Serialize(new {kit=model,rooms,fixture.Id,count=mm.VisibleInstanceCount,
                sharedSurfaces=mm.Mesh.GetSurfaceCount(),checkedGpuTransforms=graphical},new JsonSerializerOptions{WriteIndented=true}));
        }

        private sealed partial class ReviewWorld
        {
            internal Transform3D CheckRetailPositions(RetailFixtureCatalog.Fixture fixture,MultiMeshInstance3D batch)
            {
                var mm=batch.Multimesh;
                var bounds=mm.Mesh.GetAabb();
                var rooms=building.Rooms.Where(r=>Array.IndexOf(fixture.Rooms,r.Id)>=0).ToArray();
                Transform3D selected=Transform3D.Identity;
                float best=float.PositiveInfinity;
                for (int i=0; i<mm.VisibleInstanceCount; i++)
                {
                    var frame=batch.GlobalTransform*mm.GetInstanceTransform(i);
                    var local=shell.GlobalTransform.AffineInverse()*frame;
                    var owner=rooms.FirstOrDefault(r=>r.Rects.Any(rect=>ContainsFootprint(rect,bounds,local)));
                    if (owner==null) throw new InvalidDataException(fixture.Id+" outside intended room");
                    var r=owner.Rects[0];
                    var p=local*bounds.GetCenter();
                    float dist=new Vector2(p.X,p.Z).DistanceSquaredTo(new((r[0]+r[2])*.5f,(r[1]+r[3])*.5f));
                    if (dist<best){best=dist;selected=frame;}
                }
                return selected;
            }
        }
    }
}
