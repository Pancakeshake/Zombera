// Bind the cliff kit's untextured rock surfaces to the same geology used on exposed terrain.
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitLibrary
    {
        private ShaderMaterial _naturalStone;

        private void ApplyNaturalRockSurface(Mesh mesh)
        {
            if (mesh is not ArrayMesh rock) return;
            _naturalStone ??= GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Ground/bedrock/natural_rock.tres");
            if (_naturalStone == null) return;
            for (var i = 0; i < rock.GetSurfaceCount(); i++)
            {
                if (rock.SurfaceGetMaterial(i) is not StandardMaterial3D src || src.AlbedoTexture != null ||
                    src.NormalEnabled || src.RoughnessTexture != null || src.MetallicTexture != null ||
                    src.VertexColorUseAsAlbedo || src.Transparency != BaseMaterial3D.TransparencyEnum.Disabled) continue;
                rock.SurfaceSetMaterial(i, _naturalStone);
            }
        }
    }
}
