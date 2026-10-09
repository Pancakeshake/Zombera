# Points the 9 Terrain tree entries of WorldNatureProfile.asset at the GameReady3D Post Apocalyptic prototypes.
#
# Each entry's "Prefab: {fileID: N, guid: G, type: 3}" line needs BOTH halves replaced: the guid selects the
# asset, but fileID selects the object INSIDE it (the prefab's root GameObject). Swapping only the guid is the
# trap - the reference then resolves to null while still LOOKING correct in a diff, because the old prefab's
# local file id does not exist in the new asset. Measured: 9/9 entries read back as PREFAB NULL that way.
#
# The (fileID, guid) pairs below came from AssetDatabase.TryGetGUIDAndLocalFileIdentifier on each prefab root,
# not from parsing the prefab YAML.
[CmdletBinding()]
param(
    [string]$ProfilePath = 'A:\Zombera\Assets\02_Shared\ScriptableObjects\World\Profiles\WorldNatureProfile.asset'
)

$ErrorActionPreference = 'Stop'

# StableId (as written by the first pass) -> @{ FileID; Guid } for the prototype that entry must point at.
# Size classes: base 1.0x / _Size16 1.6x / _Size23 2.3x, matching the densities 90 / 30 / 15 per km2.
$map = [ordered]@{
    'Pine_A'       = @{ FileID = '8217416933018633728'; Guid = '245402e12d167c8439bf8f3864974f8b' }
    'Pine_B'       = @{ FileID = '591695286834232199';  Guid = 'a44a88ad43d6d0c4cbd806b12048994a' }
    'Pine_C'       = @{ FileID = '4275914823583322883'; Guid = '73b48752b88110148858eca0bdda90cd' }
    'Pine_A_Large' = @{ FileID = '3352596319508614492'; Guid = 'b9d4ec9b99195884b85ae79a3d5f5521' }
    'Pine_B_Large' = @{ FileID = '4821025105428309029'; Guid = '0040ba41a9d177c46a084bc53750ef0f' }
    'Pine_C_Large' = @{ FileID = '7959347565768129953'; Guid = 'dcec37bd19af2bc44a4baec0f31c7177' }
    'Pine_A_Huge'  = @{ FileID = '5281538662571128710'; Guid = 'd01e5cd7121ccae48b90fa3d886d97fe' }
    'Pine_B_Huge'  = @{ FileID = '4796659609322645658'; Guid = 'fbb39795c7ee02340b488bfbf76625ee' }
    'Pine_C_Huge'  = @{ FileID = '6459104434572935840'; Guid = 'ee9981616e09f95429458d81dc7d497f' }
}

# The ga tree prototypes: none of these guids may survive.
$retired = @(
    '7ce099bbea9ec9e43a0854aba5fa2ae5', '688f1a969d736fe489b7377784b78d22', '3d162de7e595f564197fefdfe15dbc69',
    'a111558b1a0f4d04e93a46d2b844361a', '9d46b135c30393445b9a6e49f0bf550a', '42b6a3d994f22e04a8d99c619c108f17',
    '0f93eb3762e5b34488349d434e421937', '9bd21181b5d435b4b9cd73b9c6195178', '4a4c3043d4d64af4ca7f3858b2aac512'
)

$text = Get-Content -LiteralPath $ProfilePath -Raw
$before = $text

$changed = 0
foreach ($stableId in $map.Keys) {
    $new = $map[$stableId]
    $idAnchor = "StableId: $stableId`n"
    if ($text -notmatch [regex]::Escape($idAnchor)) { Write-Warning "StableId anchor not found: $stableId"; continue }

    $idIdx = $text.IndexOf($idAnchor)
    $prefabStart = $text.IndexOf('Prefab: {fileID:', $idIdx)
    if ($prefabStart -lt 0) { throw "no Prefab line after $stableId" }
    $prefabEnd = $text.IndexOf('}', $prefabStart) + 1

    $replacement = "Prefab: {fileID: $($new.FileID), guid: $($new.Guid), type: 3}"
    $text = $text.Substring(0, $prefabStart) + $replacement + $text.Substring($prefabEnd)
    $changed++
}

if ($text -eq $before) { throw 'nothing changed - refusing to write' }

$leftover = $retired | Where-Object { $text -match $_ }
if ($leftover) { throw ('retired guid(s) still present: ' + ($leftover -join ', ')) }

Set-Content -LiteralPath $ProfilePath -Value $text -NoNewline -Encoding UTF8
"entriesRewritten      = $changed"
"retiredGuidsRemaining = 0"
''
'=== resulting entries ==='
Select-String -LiteralPath $ProfilePath -Pattern 'StableId:|Prefab: \{fileID' |
    ForEach-Object { '  ' + $_.Line.Trim() }
