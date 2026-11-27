// PropCatalogService.ViewerIndex.cs - Slim index of all FBX-backed props & shared materials for the 3D Asset Viewer.
namespace ZomberaOrchHub.Services;

public sealed partial class PropCatalogService
{
    public object GetViewerIndex(bool forceRefresh = false)
    {
        var snap = GetOrRefresh(forceRefresh);
        var props = snap.Props
            .Where(p => p.HasFbx)
            .OrderBy(p => p.AssetName, StringComparer.OrdinalIgnoreCase)
            .Select(p => p.ToViewerIndexDto())
            .ToList();

        var cats = snap.Props
            .Where(p => p.HasFbx)
            .GroupBy(p => p.Category, StringComparer.OrdinalIgnoreCase)
            .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var rep = g.FirstOrDefault(p => p.HasPreview);
                return new
                {
                    name = g.Key,
                    count = g.Count(),
                    previewUrl = rep is not null ? $"/api/props/item/{Uri.EscapeDataString(rep.Id)}/preview" : ""
                };
            }).ToList();

        var materials = snap.SharedSlots
            .Where(s => !string.IsNullOrEmpty(s.AlbedoPath))
            .OrderBy(s => s.Group, StringComparer.OrdinalIgnoreCase)
            .ThenBy(s => s.Slot, StringComparer.OrdinalIgnoreCase)
            .Select(s => new
            {
                id = "smat-" + PropCatalogParser.MakeSlug($"{s.Group}-{s.Slot}"),
                name = s.Slot,
                group = s.Group,
                slotId = s.Id,
                tileMetres = s.TileMetres,
                metalShare = Math.Round(s.MetalShare, 3),
                smoothMid = Math.Round((s.SmoothP5 + s.SmoothP95) * 0.5, 3),
                albedoUrl = $"/api/props/shared-materials/tex/{Uri.EscapeDataString(s.Group)}/{Uri.EscapeDataString(s.Slot)}/albedo",
                normalUrl = !string.IsNullOrEmpty(s.NormalPath)
                    ? $"/api/props/shared-materials/tex/{Uri.EscapeDataString(s.Group)}/{Uri.EscapeDataString(s.Slot)}/normal"
                    : ""
            }).ToList();

        return new
        {
            ok = true,
            generatedUtc = snap.GeneratedUtc,
            totalProps = props.Count,
            totalMaterials = materials.Count,
            categories = cats,
            props,
            materials
        };
    }
}
