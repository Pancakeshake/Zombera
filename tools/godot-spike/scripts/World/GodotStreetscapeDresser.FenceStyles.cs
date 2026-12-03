// Shared fence panel/post prototypes used by cold placement and persistent street-cache restoration.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotStreetscapeDresser
    {
        private void PublishFenceLayout()
        {
            var layout = new StreetFenceLayout();
            foreach (var cell in _cells.Values)
            foreach (var panel in cell.Panels)
            {
                var def = _fenceStyles[panel.Style];
                var a = new Vector2(panel.A.X,panel.A.Z);
                var b = new Vector2(panel.B.X,panel.B.Z);
                var pad = (b-a).Normalized() * def.PostWidth * 0.40f;
                layout.Add(new StreetFenceSpan(a-pad,b+pad,def.Name,def.H,Mathf.Max(def.Thickness,def.PostWidth)*0.5f,OpaqueFence(def)));
            }
            layout.Publish(_scene.Buildings);
        }

        private static bool OpaqueFence(FenceStyleDef style) =>
            style.H >= 1.5f && !style.Name.Contains("Chainlink",System.StringComparison.OrdinalIgnoreCase) &&
            !style.Name.StartsWith("BoundaryPalisade",System.StringComparison.Ordinal);

        private string SelectBoundary(string prefab, Vector3[] points)
        {
            if (points.Length < 2) return prefab;
            var anchor = new Vector2(points[0].X,points[0].Z);
            bool nearStreet = false;
            for (int i=1;i<points.Length && !nearStreet;i++)
            {
                var midpoint = (points[i-1]+points[i])*0.5f;
                nearStreet = _fields.RoadEdgeDist(midpoint.X,midpoint.Z) < GodotStreetscapeFields.RoadFarM;
            }
            return StreetFenceSelector.Select(prefab, anchor, _fields.NearestDistrict(anchor.X,anchor.Y), nearStreet, _scene.Seed);
        }

        private int AddSheetBoundary(string name)
        {
            var finish=name switch
            {
                "BoundaryColorbond_Green" => new Color(70/255f,110/255f,70/255f),
                "BoundaryColorbond_Blue" => new Color(60/255f,90/255f,140/255f),
                "BoundaryColorbond_Red" => new Color(160/255f,50/255f,40/255f),
                _ => new Color(150/255f,150/255f,150/255f)
            };
            var skin = SlotFinish(StreetFenceMeshes.Sheet,finish);
            var frame = SlotFinish(StreetFenceMeshes.PaintedSteel,finish);
            var post = new BoxMesh {Size=Vector3.One,Material=frame};
            return AddBoundaryStyle(name,1.80f,0.092f,0.075f,0.092f,StreetFenceMeshes.RibbedSheet(skin,frame),post,false);
        }

        private int AddBrickBoundary(string name)
        {
            var brick = SlotFinish(StreetFenceMeshes.Brick, new Color(160/255f,50/255f,40/255f));
            var cap = GD.Load<Material>("res://assets/shared_surface_library/Walls/concrete_wall/concrete_wall.tres");
            var pier = StreetFenceMeshes.Masonry(brick,cap);
            return AddBoundaryStyle(name, 1.62f, 0.28f, 0.34f, 0.42f, StreetFenceMeshes.Masonry(brick,cap), pier, true);
        }

        private int AddPalisadeBoundary(string name)
        {
            var steel = SlotFinish(StreetFenceMeshes.PaintedSteel, new Color(40/255f,40/255f,42/255f));
            var post = new BoxMesh {Size=Vector3.One,Material=steel};
            return AddBoundaryStyle(name, 1.48f, 0.095f, 0.067f, 0.087f, StreetFenceMeshes.Palisade(steel), post, false);
        }

        private static ShaderMaterial SlotFinish(string path, Color color)
        {
            var material=(ShaderMaterial)GD.Load<ShaderMaterial>(path).Duplicate();
            material.SetShaderParameter("finish",color);
            return material;
        }

        private int AddBoundaryStyle(string name, float height, float thickness, float postWidth,
            float pierWidth, Mesh panel, Mesh post, bool stepped)
        {
            var postId=AddProto(new ProtoMesh {Name="FencePost_"+name,Mesh=post,VisibleM=380f,BaseH=1f});
            _fenceStyles.Add(new FenceStyleDef {Name=name,H=height,Panel=panel,Post=postId,Thickness=thickness,
                PostWidth=postWidth,PierWidth=pierWidth,SeparateCap=false,Stepped=stepped});
            return _fenceStyles.Count-1;
        }

        private int AddWireBoundary(string name)
        {
            var metal = GD.Load<ShaderMaterial>(StreetFenceMeshes.Galvanised);
            var mesh = StreetFenceMeshes.ChainLink(metal);
            var post = new CylinderMesh { TopRadius = 0.5f, BottomRadius = 0.5f, Height = 1f,
                RadialSegments = 8, Rings = 0, Material = metal };
            return AddBoundaryStyle(name, 1.65f, 0.06f, 0.060f, 0.086f, mesh, post, false);
        }
    }
}
