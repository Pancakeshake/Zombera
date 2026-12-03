// Matches streamed near/far cutouts to the full extent of the editable mesh set.
using Godot;

namespace Zombera.GodotSpike
{
    public partial class GodotTerrainContactMap
    {
        private ShaderMaterial _farTerrain;
        private Vector2I _editableSize;
        private Image _editableCells;
        private ImageTexture _editableCellsTexture;
        private bool _editableCellsDirty;
        internal ShaderMaterial EditableMaterial { get; private set; }
        internal static ShaderMaterial ActiveEditableMaterial => _activeId != 0
            && GodotObject.InstanceFromId(_activeId) is GodotTerrainContactMap map ? map.EditableMaterial : null;

        internal void BindEditableTerrain(ShaderMaterial near, ShaderMaterial far, float width, float depth)
        {
            EditableMaterial = near;
            _farTerrain = far;
            _editableSize = new Vector2I(Mathf.CeilToInt(width / EditM), Mathf.CeilToInt(depth / EditM));
            near.SetShaderParameter("edit_chunk_metres", (float)EditM);
            far.SetShaderParameter("edit_chunk_metres", (float)EditM);
            GodotEditableTerrainChunk.ApplyHoleUniforms(near);
        }

        private void MarkEditableCell(Vector2I cell)
        {
            if (cell.X < 0 || cell.Y < 0 || cell.X >= _editableSize.X || cell.Y >= _editableSize.Y) return;
            _editableCells ??= Image.CreateEmpty(_editableSize.X, _editableSize.Y, false, Image.Format.R8);
            _editableCells.SetPixel(cell.X, cell.Y, Colors.White);
            _editableCellsDirty = true;
        }

        private void UploadEditableCells()
        {
            if (!_editableCellsDirty) return;
            if (_editableCellsTexture == null)
            {
                _editableCellsTexture = ImageTexture.CreateFromImage(_editableCells);
                EditableMaterial.SetShaderParameter("edited_cells", _editableCellsTexture);
                _farTerrain.SetShaderParameter("edited_cells", _editableCellsTexture);
            }
            else _editableCellsTexture.Update(_editableCells);
            EditableMaterial.SetShaderParameter("has_edits", true);
            _farTerrain.SetShaderParameter("has_edits", true);
            _editableCellsDirty = false;
        }

        private void ClearEditableCells()
        {
            _editableCells?.Fill(Colors.Black);
            EditableMaterial?.SetShaderParameter("has_edits", false);
            _farTerrain?.SetShaderParameter("has_edits", false);
            _editableCellsDirty = false;
        }

        private void RefreshEditsOnTile(Vector2I tile)
        {
            if (_edited.Count == 0) return;
            var rect = new Rect2((Vector2)(tile * TileM), Vector2.One * TileM);
            var first = ((rect.Position - Vector2.One) / EditM).Floor();
            var last = (rect.End / EditM).Floor();
            for (var z = (int)first.Y; z <= (int)last.Y; z++)
            for (var x = (int)first.X; x <= (int)last.X; x++)
                if (_edited.TryGetValue(new Vector2I(x, z), out var chunk)) chunk.RebaseOnStreamedTile(rect);
        }
    }
}
