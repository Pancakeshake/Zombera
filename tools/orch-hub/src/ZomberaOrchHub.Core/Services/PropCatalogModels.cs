namespace ZomberaOrchHub.Services;

internal sealed record PropSharedMatSlot(
    string Source,
    string Slot,
    string Group,
    string Id,
    string Tint,
    int[]? TintRgb,
    double DeltaEAfter,
    bool Close,
    bool KeptOriginal,
    string Surface,
    string CannotCarry,
    bool Textured);

internal sealed record PropLodLevel(string Level, int Tris, string File);

internal sealed record PropRecord(
    string Id,
    string AssetName,
    string Category,
    string Subcategory,
    string Stage,
    string Tool,
    string Status,
    string SourceRelpath,
    string PublishTime,
    int SourceTris,
    int FinalTris,
    double ReductionPct,
    double[] SizeM,
    double MaxDimM,
    double DiagonalM,
    int Rule1000Budget,
    int Diag1000Budget,
    double TrisPerMeter,
    double Rule1000Ratio,
    string Rule1000Status,
    string LodStatus,
    IReadOnlyList<PropLodLevel> LodLevels,
    int Lod1Target,
    int Lod2Target,
    string SharedMatStatus,
    string TexturePolicy,
    IReadOnlyList<PropSharedMatSlot> SharedMaterials,
    IReadOnlyList<string> Flags,
    IReadOnlyList<string> TextureFiles,
    string? PreviewPath,
    string? FbxPath,
    string? PropDir)
{
    public bool HasPreview => !string.IsNullOrEmpty(PreviewPath);
    public bool HasFbx => !string.IsNullOrEmpty(FbxPath);

    public object ToCardDto()
    {
        var enc = Uri.EscapeDataString(Id);
        return new
        {
            id = Id, assetName = AssetName, category = Category, subcategory = Subcategory,
            stage = Stage, tool = Tool, status = Status, sourceRelpath = SourceRelpath, publishTime = PublishTime,
            sourceTris = SourceTris, finalTris = FinalTris, reductionPct = ReductionPct,
            sizeM = SizeM, maxDimM = MaxDimM, diagonalM = DiagonalM,
            rule1000Budget = Rule1000Budget, diag1000Budget = Diag1000Budget,
            trisPerMeter = TrisPerMeter, rule1000Ratio = Rule1000Ratio, rule1000Status = Rule1000Status,
            lodStatus = LodStatus, lodCount = LodLevels.Count, lod1Target = Lod1Target, lod2Target = Lod2Target,
            sharedMatStatus = SharedMatStatus, texturePolicy = TexturePolicy, sharedSlotCount = SharedMaterials.Count,
            sharedSlots = SharedMaterials.Select(m => m.Slot).Where(s => !string.IsNullOrEmpty(s)).Distinct(StringComparer.OrdinalIgnoreCase).Take(6).ToArray(),
            flags = Flags, hasPreview = HasPreview, previewUrl = HasPreview ? $"/api/props/item/{enc}/preview" : "",
            hasFbx = HasFbx, fbxUrl = HasFbx ? $"/api/props/item/{enc}/fbx" : ""
        };
    }

    public object ToDetailDto()
    {
        var enc = Uri.EscapeDataString(Id);
        return new
        {
            ok = true, id = Id, assetName = AssetName, category = Category, subcategory = Subcategory,
            stage = Stage, tool = Tool, status = Status, sourceRelpath = SourceRelpath, publishTime = PublishTime,
            sourceTris = SourceTris, finalTris = FinalTris, reductionPct = ReductionPct,
            sizeM = SizeM, maxDimM = MaxDimM, diagonalM = DiagonalM,
            rule1000Budget = Rule1000Budget, diag1000Budget = Diag1000Budget,
            trisPerMeter = TrisPerMeter, rule1000Ratio = Rule1000Ratio, rule1000Status = Rule1000Status,
            lodStatus = LodStatus,
            lodLevels = LodLevels.Select(l => new { level = l.Level, tris = l.Tris, file = l.File }).ToArray(),
            lod1Target = Lod1Target, lod2Target = Lod2Target,
            sharedMatStatus = SharedMatStatus, texturePolicy = TexturePolicy,
            sharedMaterials = SharedMaterials.Select(m => new
            {
                source = m.Source, slot = m.Slot, group = m.Group, id = m.Id, tint = m.Tint, tintRgb = m.TintRgb,
                dEAfter = m.DeltaEAfter, close = m.Close, keptOriginal = m.KeptOriginal,
                surface = m.Surface, cannotCarry = m.CannotCarry, textured = m.Textured,
                albedoUrl = (!string.IsNullOrEmpty(m.Group) && !string.IsNullOrEmpty(m.Slot))
                    ? $"/api/props/shared-materials/tex/{Uri.EscapeDataString(m.Group)}/{Uri.EscapeDataString(m.Slot)}/albedo"
                    : ""
            }).ToArray(),
            flags = Flags,
            textures = TextureFiles.Select(f => new { file = f, url = $"/api/props/item/{enc}/texture/{Uri.EscapeDataString(f)}" }).ToArray(),
            hasPreview = HasPreview, previewUrl = HasPreview ? $"/api/props/item/{enc}/preview" : "",
            hasFbx = HasFbx, fbxUrl = HasFbx ? $"/api/props/item/{enc}/fbx" : ""
        };
    }

    public object ToViewerIndexDto()
    {
        var enc = Uri.EscapeDataString(Id);
        return new
        {
            id = Id,
            name = AssetName,
            category = Category,
            subcategory = Subcategory,
            stage = Stage,
            sharedMatStatus = SharedMatStatus,
            rule1000Status = Rule1000Status,
            lodStatus = LodStatus,
            finalTris = FinalTris,
            maxDimM = MaxDimM,
            hasPreview = HasPreview,
            previewUrl = HasPreview ? $"/api/props/item/{enc}/preview" : "",
            fbxUrl = HasFbx ? $"/api/props/item/{enc}/fbx" : "",
            path = $"{Category} / {Subcategory}"
        };
    }
}

internal sealed record SharedMaterialSlotInfo(
    int? Slice,
    string Slot,
    string Group,
    string Id,
    string SourceSet,
    double TileMetres,
    IReadOnlyList<string> Tints,
    double MetalShare,
    double TintShare,
    double SmoothP5,
    double SmoothP95,
    double AlbedoLumMedian,
    string? AlbedoPath,
    string? NormalPath,
    string? MaskPath)
{
    public object ToDto(int mappedPropCount, int convertedPropCount) => new
    {
        slice = Slice, slot = Slot, group = Group, id = Id, sourceSet = SourceSet,
        tileMetres = TileMetres, tints = Tints,
        metalShare = Math.Round(MetalShare, 3), tintShare = Math.Round(TintShare, 3),
        smoothP5 = Math.Round(SmoothP5, 3), smoothP95 = Math.Round(SmoothP95, 3),
        albedoLumMedian = Math.Round(AlbedoLumMedian, 3),
        hasAlbedo = !string.IsNullOrEmpty(AlbedoPath), hasNormal = !string.IsNullOrEmpty(NormalPath), hasMask = !string.IsNullOrEmpty(MaskPath),
        albedoUrl = !string.IsNullOrEmpty(AlbedoPath) ? $"/api/props/shared-materials/tex/{Uri.EscapeDataString(Group)}/{Uri.EscapeDataString(Slot)}/albedo" : "",
        normalUrl = !string.IsNullOrEmpty(NormalPath) ? $"/api/props/shared-materials/tex/{Uri.EscapeDataString(Group)}/{Uri.EscapeDataString(Slot)}/normal" : "",
        maskUrl = !string.IsNullOrEmpty(MaskPath) ? $"/api/props/shared-materials/tex/{Uri.EscapeDataString(Group)}/{Uri.EscapeDataString(Slot)}/mask" : "",
        mappedPropCount, convertedPropCount
    };
}

internal sealed record PaletteTintInfo(string Name, int[] Rgb, string Source, int Uses);
