<#
.SYNOPSIS
  Idempotent Gate 3 integrated-branch ZSTR1 Streetscape Binary Disk Cache patcher (EXP-038 / EXP-062).
  Applied ONLY on the ephemeral godot/integrated-gate3 merge branch right after merging Track A:
    1. Installs GodotStreetscapeDresser.DiskCache.cs from WorldCache template with EXP-062 wildcard
       SHA256 content-hashing over ALL GodotStreetscapeDresser*.cs partials (+ GodotStreetscapeFields.cs)
       via ProjectSettings.GlobalizePath("res://scripts/World") so any edit or new partial auto-invalidates ZSTR1.
    2. Patches GodotStreetscapeDresser.cs ctor so _ground/_scene/_focus/_carparkRect initialize
       first, checks ZSTR1 cache BEFORE GodotStreetscapeFields (1.2s) & LoadAll (2.6s), and saves
       on MISS (while always running RenderCommercialCarpark & RenderShopfronts fresh).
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

$dresserRel = 'tools/godot-spike/scripts/World/GodotStreetscapeDresser.cs'
$partialRel = 'tools/godot-spike/scripts/World/GodotStreetscapeDresser.DiskCache.cs'
$tmplFull = Join-Path $PSScriptRoot 'WorldCache\GodotStreetscapeDresser.DiskCache.cs.tmpl'
$dresserFull = Join-Path $WorktreeDir ($dresserRel -replace '/', '\')
$partialFull = Join-Path $WorktreeDir ($partialRel -replace '/', '\')
$wildcardStreetHashPatched = $false

if ((Test-Path -LiteralPath $dresserFull) -and (Test-Path -LiteralPath $tmplFull)) {
    $tmplNorm = ([System.IO.File]::ReadAllText($tmplFull)).Replace("`r`n", "`n")
    $wildcardHelper = @'
            return Resolve(name);
        }

        // EXP-062: Wildcard SHA256 content-hash over ALL GodotStreetscapeDresser*.cs partials (+ GodotStreetscapeFields.cs)
        // in the active worktree via ProjectSettings.GlobalizePath("res://scripts/World"), so editing or adding ANY partial
        // (Lines.Crossings.cs, AbandonedCurb.Vehicles.cs, Carpark.Forecourt.cs, etc.) auto-invalidates stale street-*.zstr1 caches.
        public static string CombineWildcardStreetFingerprint(string baseFp, out int wildcardCount) =>
            CombineWildcardStreetFingerprintFromDir(baseFp, Godot.ProjectSettings.GlobalizePath("res://scripts/World"), out wildcardCount);

        public static string CombineWildcardStreetFingerprintFromDir(string baseFp, string worldDir, out int wildcardCount)
        {
            wildcardCount = 0;
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"ZSTR1-WILDCARD-v2:{baseFp ?? ""}\n"));
            if (string.IsNullOrEmpty(worldDir) || !Directory.Exists(worldDir))
                return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();

            var files = Directory.GetFiles(worldDir, "GodotStreetscapeDresser*.cs", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.OrdinalIgnoreCase);
            foreach (var path in files)
            {
                AppendNormalizedFileHash(sha, path);
                wildcardCount++;
            }
            var fieldsPath = Path.Combine(worldDir, "GodotStreetscapeFields.cs");
            if (File.Exists(fieldsPath))
            {
                AppendNormalizedFileHash(sha, fieldsPath);
                wildcardCount++;
            }
            return Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
        }

        private static void AppendNormalizedFileHash(System.Security.Cryptography.IncrementalHash sha, string path)
        {
            var name = Path.GetFileName(path);
            var normalized = File.ReadAllText(path).Replace("\r\n", "\n");
            var bytes = System.Text.Encoding.UTF8.GetBytes(normalized);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes($"street-src:{name}:{bytes.Length}\n"));
            sha.AppendData(bytes);
            sha.AppendData(System.Text.Encoding.UTF8.GetBytes("\n"));
        }
    }
}
'@.Replace("`r`n", "`n")
    $tmplTail = "            return Resolve(name);`n        }`n    }`n}"
    if (-not $tmplNorm.Contains($tmplTail)) {
        throw "Unexpected template tail in $tmplFull (cannot inject EXP-062 wildcard street hash helper)"
    }
    $partialCs = ($tmplNorm.Replace($tmplTail, $wildcardHelper.TrimEnd("`n"))).Replace("`n", "`r`n")
    if (-not (Test-Path -LiteralPath $partialFull) -or [System.IO.File]::ReadAllText($partialFull) -ne $partialCs) {
        [System.IO.File]::WriteAllText($partialFull, $partialCs, $utf8NoBom)
        [void]$changed.Add($partialRel)
    }

    $norm = ([System.IO.File]::ReadAllText($dresserFull)).Replace("`r`n", "`n")
    $orig = $norm
    $oldBlock = @(
        '            var t0 = Time.GetTicksMsec();',
        '            _fields = new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);',
        '            var t1 = Time.GetTicksMsec();',
        '            _ground = scene.Terrain;',
        '            _scene = scene;',
        '            _focus = focus;',
        '            _carparkRect = PlanCommercialCarpark();',
        '            LoadAll(placementsDir);'
    ) -join "`n"
    $newBlock = @(
        '            _ground = scene.Terrain;',
        '            _scene = scene;',
        '            _focus = focus;',
        '            _carparkRect = PlanCommercialCarpark();',
        '            var t0 = Time.GetTicksMsec();',
        '            var scCacheDir = GodotStreetscapeDiskCache.ResolveCacheDirectory();',
        '            var scBaseFp = GodotStreetscapeDiskCache.ComputeFingerprint(placementsDir, vehiclesDir, scene, worldMax, _carparkRect, out var scFpSum);',
        '            var scFp = CombineWildcardStreetFingerprint(scBaseFp, out var scWildcardSrc);',
        '            scFpSum = $"{scFpSum} wsrc={scWildcardSrc}";',
        '            var t1 = t0;',
        '            if (!TryRestoreFromDiskCache(scCacheDir, scFp, out _))',
        '            {',
        '                _fields = new GodotStreetscapeFields(scene, data.Buildings, worldMax.X, worldMax.Y);',
        '                t1 = Time.GetTicksMsec();',
        '                LoadAll(placementsDir);',
        '                SaveToDiskCache(scCacheDir, scFp, scFpSum);',
        '            }'
    ) -join "`n"
    $legacyFpLine = '            var scFp = GodotStreetscapeDiskCache.ComputeFingerprint(placementsDir, vehiclesDir, scene, worldMax, _carparkRect, out var scFpSum);'
    $wildcardFpLines = @(
        '            var scBaseFp = GodotStreetscapeDiskCache.ComputeFingerprint(placementsDir, vehiclesDir, scene, worldMax, _carparkRect, out var scFpSum);',
        '            var scFp = CombineWildcardStreetFingerprint(scBaseFp, out var scWildcardSrc);',
        '            scFpSum = $"{scFpSum} wsrc={scWildcardSrc}";'
    ) -join "`n"

    if ($norm -notmatch 'TryRestoreFromDiskCache' -and $norm.Contains($oldBlock)) {
        $norm = $norm.Replace($oldBlock, $newBlock)
    } elseif ($norm -notmatch 'CombineWildcardStreetFingerprint' -and $norm.Contains($legacyFpLine)) {
        $norm = $norm.Replace($legacyFpLine, $wildcardFpLines)
    }
    $wildcardStreetHashPatched = ($norm -match 'CombineWildcardStreetFingerprint') -and ($partialCs -match 'GodotStreetscapeDresser\*\.cs')
    if ($norm -ne $orig) {
        [System.IO.File]::WriteAllText($dresserFull, $norm.Replace("`n", "`r`n"), $utf8NoBom)
        [void]$changed.Add($dresserRel)
    }
}

if ($changed.Count -gt 0 -and -not $NoCommit) {
    $prevEap = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try {
        foreach ($rel in $changed) { $null = & git -C $WorktreeDir add -- $rel 2>&1 }
        $null = & git -C $WorktreeDir commit -m 'chore(godot-qa): EXP-038/062 ZSTR1 streetscape disk cache with wildcard SHA256 partial hash' 2>&1
    } finally { $ErrorActionPreference = $prevEap }
}

[ordered]@{
    ok = $true; worktree = $WorktreeDir; patchedCount = $changed.Count; patchedFiles = @($changed.ToArray())
    wildcardStreetHashPatched = $wildcardStreetHashPatched
} | ConvertTo-Json -Compress
