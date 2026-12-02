<#
.SYNOPSIS
  Parity test: the C# BuildingKitMatcher/BuildingKitAssigner port must pick the same Layout_Kit and wall tint as
  the viewer's scripts/orch/world-viewer/building-kit-matcher.js for every building of a wb-par seed.
  Builds a throwaway harness in %TEMP% (never under the Godot project: Godot compiles every .cs it finds),
  runs both sides, diffs the per-building "kit tint" lines. Exit 0 = identical, 1 = mismatches, 2 = setup error.
#>
param(
    [string]$Seed = 'seed-1',
    [string]$ViewerDir = 'A:\ZomberaTemp\wb-par\viewer-current',
    [int]$Count = 0  # 0 = all buildings
)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$world = Join-Path $repo 'tools\godot-spike\scripts\World'
$jsMatcher = Join-Path $repo 'scripts\orch\world-viewer\building-kit-matcher.js'
$sceneJson = Join-Path $ViewerDir "$Seed\scene\scene.json"
$kitIndex = Join-Path $ViewerDir 'kit\index.json'
foreach ($p in @($jsMatcher, $sceneJson, $kitIndex)) { if (-not (Test-Path $p)) { Write-Error "missing $p"; exit 2 } }
$n = if ($Count -gt 0) { $Count } else { 1000000 }

$tmp = Join-Path $env:TEMP ("kit-parity-" + [guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path (Join-Path $tmp 'cs') | Out-Null
$utf8 = New-Object System.Text.UTF8Encoding($false)
try {
    # JS side: the viewer matcher minus its imports, driven by the viewer's own neighbour-avoid loop.
    $js = (Get-Content $jsMatcher) | Where-Object { $_ -notmatch '^\s*import\s' }
    [IO.File]::WriteAllLines((Join-Path $tmp 'matcher.mjs'), $js, $utf8)
    $run = @'
import fs from 'fs';
import { USE_NAMES, candidatePoolFor, pickLayoutForBuilding, pickResidentialTintIndex } from './matcher.mjs';
const [, , N, sceneJson, kitIndex, outFile] = process.argv;
const scene = JSON.parse(fs.readFileSync(sceneJson, 'utf8'));
const kits = JSON.parse(fs.readFileSync(kitIndex, 'utf8'));
const byName = new Map(kits.map(k => [k.name, k]));
const NA = 28, TA = 64; const grid = new Map(); const names = [], tints = [], raw = [];
const avoid = new Map(), avoidT = new Set(), cache = new Map(); const out = [];
for (let i = 0; i < Math.min(+N, scene.buildings.length); i++) {
  const b = scene.buildings[i]; const [x, z, w, d] = b.rect; const F = Math.fround;
  const cx = F(F(x) + F(F(w) * 0.5)), cz = F(F(z) + F(F(d) * 0.5));
  const h = Math.fround(b.heightMeters ?? 4.5), fw = Math.fround(w), fd = Math.fround(d);
  let u = USE_NAMES.indexOf(String(b.use || '').toLowerCase()); if (u < 0) u = USE_NAMES.indexOf('other');
  raw.push([cx, cz]);
  const pool = candidatePoolFor(USE_NAMES[u] || 'house', fw, fd, h, byName, cache);
  avoid.clear(); avoidT.clear();
  const tower = h >= 14.5, r = tower ? TA : NA, span = tower ? 2 : 1, gx = Math.floor(cx / NA), gz = Math.floor(cz / NA);
  for (let dx = -span; dx <= span; dx++) for (let dz = -span; dz <= span; dz++) {
    const bk = grid.get((gx + dx) + ',' + (gz + dz)); if (!bk) continue;
    for (const ni of bk) {
      const ddx = raw[ni][0] - cx, ddz = raw[ni][1] - cz, d2 = ddx * ddx + ddz * ddz; if (d2 > r * r) continue;
      const nm = names[ni]; if (nm) { const p = avoid.get(nm); if (p === undefined || d2 < p) avoid.set(nm, d2); }
      if (tints[ni] > 0) avoidT.add(tints[ni]);
    }
  }
  const picked = pickLayoutForBuilding(pool, byName, cx, cz, fw, fd, h, avoid);
  names[i] = picked; tints[i] = pickResidentialTintIndex(cx, cz, u, h, avoidT);
  out.push((picked || '') + ' ' + tints[i]);
  const k = Math.floor(cx / NA) + ',' + Math.floor(cz / NA); if (!grid.has(k)) grid.set(k, []); grid.get(k).push(i);
}
fs.writeFileSync(outFile, out.join('\n'));
'@
    [IO.File]::WriteAllText((Join-Path $tmp 'run.mjs'), $run, $utf8)
    & node (Join-Path $tmp 'run.mjs') $n $sceneJson $kitIndex (Join-Path $tmp 'js.txt')
    if ($LASTEXITCODE -ne 0) { Write-Error 'node side failed'; exit 2 }

    # C# side: the real World/*.cs files compiled against a Godot.Color stub (no Godot runtime needed).
    $files = 'BuildingKitMatcher.cs', 'BuildingKitMatcher.Tables.cs', 'BuildingKitAssigner.cs', 'ResidentialPodiumGrader.cs', 'GodotWorldSceneData.cs'
    $compile = ($files | ForEach-Object { "    <Compile Include=`"$(Join-Path $world $_)`" />" }) -join "`n"
    $simProj = Join-Path $repo 'tools\orch-hub\src\ZomberaOrchHub.WorldSim\ZomberaOrchHub.WorldSim.csproj'
    $csproj = @"
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup><OutputType>Exe</OutputType><TargetFramework>net10.0</TargetFramework><Nullable>disable</Nullable><NoWarn>CS8632</NoWarn></PropertyGroup>
  <ItemGroup>
$compile
    <ProjectReference Include="$simProj" />
  </ItemGroup>
</Project>
"@
    [IO.File]::WriteAllText((Join-Path $tmp 'cs\parity.csproj'), $csproj, $utf8)
    $program = @'
using System; using System.IO; using System.Linq; using System.Text.Json; using Zombera.GodotSpike;
namespace Godot { public struct Color { public float R, G, B; public Color(float r, float g, float b) { R = r; G = g; B = b; } } }
static class P {
  static void Main(string[] a) {
    var n = int.Parse(a[0]);
    var data = GodotWorldSceneData.Load(a[1]);
    var kits = JsonDocument.Parse(File.ReadAllBytes(a[2])).RootElement.EnumerateArray()
      .Select(e => new KitEntry(e.GetProperty("name").GetString(), e.GetProperty("width").GetSingle(), e.GetProperty("depth").GetSingle(),
        e.GetProperty("height").GetSingle(), e.GetProperty("file").GetString())).ToList();
    var b = data.Buildings.Take(n).ToArray();
    var r = BuildingKitAssigner.Assign(b, kits, null);
    File.WriteAllLines(a[3], r.Select(x => (x.Kit >= 0 ? kits[x.Kit].Name : "") + " " + x.Tint));
  }
}
'@
    [IO.File]::WriteAllText((Join-Path $tmp 'cs\Program.cs'), $program, $utf8)
    & dotnet run -c Release --project (Join-Path $tmp 'cs\parity.csproj') -- $n $sceneJson $kitIndex (Join-Path $tmp 'cs.txt') | Out-Host
    if ($LASTEXITCODE -ne 0) { Write-Error 'C# side failed'; exit 2 }

    $a = Get-Content (Join-Path $tmp 'js.txt')
    $b = Get-Content (Join-Path $tmp 'cs.txt')
    $bad = 0
    for ($i = 0; $i -lt [Math]::Max($a.Count, $b.Count); $i++) {
        if ($a[$i] -ne $b[$i]) { if ($bad -lt 10) { Write-Host "  #$i js='$($a[$i])' cs='$($b[$i])'" }; $bad++ }
    }
    Write-Host "[PARITY] seed=$Seed buildings=$($a.Count) mismatches=$bad"
    if ($bad -gt 0) { exit 1 } else { exit 0 }
}
finally {
    Remove-Item -Recurse -Force $tmp -ErrorAction SilentlyContinue
}
