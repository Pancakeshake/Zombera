param(
    [Parameter(Mandatory = $true)][string]$Path,
    [string]$Match = '.*'
)

# Reports every GameObject in a prefab with its active flag and its parent, so a group left switched on
# can be read straight out of the file. Independent of Unity's API on purpose.

$lines = Get-Content -LiteralPath $Path

$goName = @{}
$goActive = @{}
$trGo = @{}
$trFather = @{}

for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -notmatch '^--- !u!(\d+) &(\d+)') { continue }
    $cls = $Matches[1]; $id = $Matches[2]
    for ($j = $i + 1; $j -lt [Math]::Min($i + 60, $lines.Count); $j++) {
        if ($lines[$j] -match '^--- ') { break }
        if ($cls -eq '1') {
            if ($lines[$j] -match '^  m_Name: (.*)$') { $goName[$id] = $Matches[1] }
            if ($lines[$j] -match '^  m_IsActive: (\d)$') { $goActive[$id] = $Matches[1] }
        }
        elseif ($cls -eq '4') {
            if ($lines[$j] -match '^  m_GameObject: \{fileID: (\d+)\}') { $trGo[$id] = $Matches[1] }
            if ($lines[$j] -match '^  m_Father: \{fileID: (\d+)\}') { $trFather[$id] = $Matches[1] }
        }
    }
}

$parentOf = @{}
foreach ($tr in $trGo.Keys) {
    if ($trFather.ContainsKey($tr)) { $parentOf[$trGo[$tr]] = $trFather[$tr] }
}

function Get-Path {
    param([string]$GoId, [int]$Depth = 0)
    if ($Depth -gt 30) { return '?' }
    $n = if ($goName.ContainsKey($GoId)) { $goName[$GoId] } else { '<unnamed>' }
    if (-not $parentOf.ContainsKey($GoId)) { return $n }
    $p = $parentOf[$GoId]
    if (-not $trGo.ContainsKey($p)) { return $n }
    return (Get-Path -GoId $trGo[$p] -Depth ($Depth + 1)) + '/' + $n
}

# EFFECTIVE visibility, not the object's own flag.
#
# Unity serialises m_IsActive as the object's LOCAL activeSelf. SetActive(false) on a group flips only that
# group's own flag — every descendant keeps m_IsActive: 1 in the file and is nonetheless invisible, because
# Unity composes the chain at load time. Reading the raw flags therefore reports a hidden group's contents as
# active, which is exactly wrong for the question "did the generator hide the ceiling".
#
# MEASURED on a generated 6x4: InteriorProps had m_IsActive: 0 and 68 of its descendants had 1, and every one
# of those descendants is off in the Editor.
function Test-EffectiveActive {
    param([string]$GoId, [int]$Depth = 0)
    if ($Depth -gt 30) { return $true }
    if ($goActive.ContainsKey($GoId) -and $goActive[$GoId] -eq '0') { return $false }
    if (-not $parentOf.ContainsKey($GoId)) { return $true }
    $p = $parentOf[$GoId]
    if (-not $trGo.ContainsKey($p)) { return $true }
    return (Test-EffectiveActive -GoId $trGo[$p] -Depth ($Depth + 1))
}

$re = [regex]$Match
$rows = @()
foreach ($id in $goName.Keys) {
    $full = Get-Path -GoId $id
    if (-not $re.IsMatch($full)) { continue }

    # The nearest ancestor group that is switched off, if any — that is what makes this object invisible.
    $offAt = '?'
    $probe = $id
    $guard = 0
    while ($probe -and $parentOf.ContainsKey($probe) -and $guard -lt 30) {
        $p = $parentOf[$probe]
        if (-not $trGo.ContainsKey($p)) { break }
        $pg = $trGo[$p]
        if ($goActive.ContainsKey($pg) -and $goActive[$pg] -eq '0') {
            $offAt = if ($goName.ContainsKey($pg)) { $goName[$pg] } else { '<unnamed>' }
            break
        }
        $probe = $pg
        $guard++
    }

    $rows += [pscustomobject]@{
        Own    = if ($goActive.ContainsKey($id)) { $goActive[$id] } else { '?' }
        Active = if (Test-EffectiveActive -GoId $id) { '1' } else { '0' }
        OffBy  = $offAt
        Depth  = ($full.Split('/').Count - 1)
        Path   = $full
    }
}

$rows | Sort-Object Path | Format-Table -AutoSize
Write-Host ("effectively ACTIVE: {0}   effectively OFF: {1}" -f `
    ($rows | Where-Object { $_.Active -eq '1' }).Count, `
    ($rows | Where-Object { $_.Active -eq '0' }).Count)
