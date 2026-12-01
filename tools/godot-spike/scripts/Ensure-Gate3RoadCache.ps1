<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch ZRD1 Road Network Mesh Binary Disk Cache patcher (EXP-040).
  Applied ONLY on the ephemeral godot/integrated-gate3 merge branch right after merging Track A
  (zero modification to wt-godot-claude or Track A history): wraps BuildRoadNetworkMesh() in
  ZomberaSceneBuilder.cs with GodotRoadMeshDiskCache.TryLoad / Save (~600ms -> ~25ms on HIT).
  Windows PowerShell 5.1 compatible.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$WorktreeDir,
    [switch]$NoCommit
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$changed = New-Object System.Collections.ArrayList

$rel = 'tools/godot-spike/scripts/ZomberaSceneBuilder.cs'
$full = Join-Path $WorktreeDir ($rel -replace '/', '\')
if (Test-Path -LiteralPath $full) {
    $norm = ([System.IO.File]::ReadAllText($full)).Replace("`r`n", "`n")
    $orig = $norm
    $startAnchor = "        public MeshInstance3D BuildRoadNetworkMesh(Node3D parent, LoadedWorldSimScene scene, Vector2 focus, float radius = 2200f)`n        {`n            var bin = RoadMeshStreamBuilder.BuildBinary(scene, focus.X, focus.Y, radius, out var tris, out var juncs, out _);"
    $arrAnchor = "            var arrays = new Godot.Collections.Array();"
    if ($norm -notmatch 'GodotRoadMeshDiskCache' -and $norm.Contains($startAnchor) -and $norm.Contains($arrAnchor)) {
        $hitBlock = @'
        public MeshInstance3D BuildRoadNetworkMesh(Node3D parent, LoadedWorldSimScene scene, Vector2 focus, float radius = 2200f)
        {
            var node = new MeshInstance3D { Name = "ZomberaRoads", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            var rdCacheDir = GodotRoadMeshDiskCache.ResolveCacheDirectory();
            var rdFp = GodotRoadMeshDiskCache.ComputeFingerprint(scene, focus, radius, out var rdFpSum);
            Vector3[] verts; Vector3[] norms; Color[] cols; int tris; int juncs;
            if (GodotRoadMeshDiskCache.TryLoad(rdCacheDir, rdFp, out var rdHit, out var rdHitMs))
            {
                RoadTriangleCount = tris = rdHit.Tris; RoadJunctionCount = juncs = rdHit.Juncs;
                verts = rdHit.Verts; norms = rdHit.Norms; cols = rdHit.Cols;
                GD.Print($"[RoadMeshCache] HIT road-{rdFp.Substring(0, 16)}.zrd1 ({rdHit.FileBytes / 1048576.0:F2} MB, tris={tris}, juncs={juncs}) in {rdHitMs} ms");
                if (tris <= 0) { parent.AddChild(node); return node; }
            }
            else
            {
            var bin = RoadMeshStreamBuilder.BuildBinary(scene, focus.X, focus.Y, radius, out tris, out juncs, out _);
'@.Replace("`r`n", "`n")
        $oldNodeBlock = "            var node = new MeshInstance3D { Name = `"ZomberaRoads`", CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };`n            if (tris <= 0 || bin.Length < 16 + tris * 27 * 4)"
        $newNodeBlock = "            if (tris <= 0 || bin.Length < 16 + tris * 27 * 4)"
        $oldDecls = "            var verts = new Vector3[vertCount];`n            var norms = new Vector3[vertCount];`n            var cols = new Color[vertCount];"
        $newDecls = "            verts = new Vector3[vertCount];`n            norms = new Vector3[vertCount];`n            cols = new Color[vertCount];"
        $saveClose = @'
            if (GodotRoadMeshDiskCache.Save(rdCacheDir, rdFp, tris, juncs, verts, norms, cols, out var rdSaveMs, out var rdBytes))
                GD.Print($"[RoadMeshCache] MISS ({rdFpSum}) SAVED road-{rdFp.Substring(0, 16)}.zrd1 ({rdBytes / 1048576.0:F2} MB) in {rdSaveMs} ms");
            }

            var arrays = new Godot.Collections.Array();
'@.Replace("`r`n", "`n")
        $norm = $norm.Replace($startAnchor, $hitBlock).Replace($oldNodeBlock, $newNodeBlock).Replace($oldDecls, $newDecls).Replace($arrAnchor, $saveClose)
    }
    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($full, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($rel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($r in $changed) { $null = & git -C $WorktreeDir add -- $r 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-040 ZRD1 road mesh binary disk cache' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
} | ConvertTo-Json -Compress
