# OwnedOutputGuard.ps1 - one list of pipeline-owned outputs, matched by path tail.
# Pure helpers: no file, process, environment or network access.

$script:OrchOwnedOutputPatterns = @(
    [pscustomobject]@{ Tail = 'Assets/00_Scenes/00_Game/World.unity'; Owner = 'World Builder (orch asset world)'; Folder = $false }
    [pscustomobject]@{ Tail = 'Assets/00_Scenes/01_Test_Dev/World_Gen/World_Gen.unity'; Owner = 'World Builder (orch asset world)'; Folder = $false }
    [pscustomobject]@{ Tail = 'Assets/01_Game/02_World/Streaming/Resources/NavMeshTiles'; Owner = 'World Builder'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/01_Game/02_World/Streaming/FenceProxies'; Owner = 'World Builder'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/02_Shared/Prefabs/Building/Buildings_Modular_Complete'; Owner = 'house generator (orch asset house)'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/02_Shared/Proxies/Buildings_Complete'; Owner = 'house generator'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/02_Shared/Proxies/HouseChunks'; Owner = 'house generator'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/Resources/World/StreamedCityCatalog.asset'; Owner = 'house generator'; Folder = $false }
    [pscustomobject]@{ Tail = 'Assets/01_Game/03_Characters/Clothing'; Owner = 'UMA garment pipeline (orch asset garment)'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/00_Inbox/Models'; Owner = 'garment / weapon / zombie exporters'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/02_Shared/Animations/UMA_Baked'; Owner = 'UAL to UMA baker (orch asset anim)'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/02_Shared/Animations/UAL_Converted'; Owner = 'UAL to UMA baker (orch asset anim)'; Folder = $true }
    [pscustomobject]@{ Tail = 'Assets/02_Shared/Animations/Zombie_Baked'; Owner = 'UAL to UMA baker (orch asset anim)'; Folder = $true }
)

function ConvertTo-OrchOwnedPathText {
    param([string] $Path)
    if ([string]::IsNullOrWhiteSpace($Path)) { return '' }
    $text = $Path.Replace('/', '\')
    $text = [regex]::Replace($text, '\\{2,}', '\')
    return $text.TrimEnd('\')
}

function Get-OrchOwnedOutputMatch {
    param([string] $Path)
    $text = ConvertTo-OrchOwnedPathText $Path
    if ([string]::IsNullOrWhiteSpace($text)) { return $null }
    foreach ($pattern in $script:OrchOwnedOutputPatterns) {
        $tail = ConvertTo-OrchOwnedPathText $pattern.Tail
        if ([string]::IsNullOrWhiteSpace($tail)) { continue }
        $escaped = [regex]::Escape($tail)
        if ($pattern.Folder) {
            $regex = '(?i)(^|\\)' + $escaped + '(\\|$)'
        } else {
            $regex = '(?i)(^|\\)' + $escaped + '(\.meta)?$'
        }
        if ([regex]::IsMatch($text, $regex)) {
            return [pscustomobject]@{ Tail = $tail; Owner = [string]$pattern.Owner; Folder = [bool]$pattern.Folder }
        }
    }
    return $null
}

function Get-OwnedOutputPathProblem {
    param([string] $Path)
    $match = Get-OrchOwnedOutputMatch $Path
    if ($null -eq $match) { return '' }
    return "owned pipeline output for $($match.Owner): $($match.Tail)"
}

function Get-OrchOwnedBriefOutputIndex {
    param([string] $Line, $Pattern)
    $text = ConvertTo-OrchOwnedPathText $Line
    $tail = ConvertTo-OrchOwnedPathText $Pattern.Tail
    if ([string]::IsNullOrWhiteSpace($text) -or [string]::IsNullOrWhiteSpace($tail)) { return -1 }
    $regex = '(?i)(^|[^a-z0-9_])' + [regex]::Escape($tail) + '(?=$|[^a-z0-9_])'
    $match = [regex]::Match($text, $regex)
    $index = if ($match.Success) { $match.Index + $match.Groups[1].Length } else { -1 }
    if ($Pattern.Folder) { return $index }
    $leaf = @($tail -split '\\' | Where-Object { $_ })[-1]
    if ([string]::IsNullOrWhiteSpace($leaf)) { return $index }
    $leafRegex = '(?i)(^|[^a-z0-9_])' + [regex]::Escape($leaf) + '(?=$|[^a-z0-9_])'
    $leafMatch = [regex]::Match($text, $leafRegex)
    if ($leafMatch.Success) {
        $leafIndex = $leafMatch.Index + $leafMatch.Groups[1].Length
        if ($index -lt 0 -or $leafIndex -lt $index) { $index = $leafIndex }
    }
    return $index
}

function Get-OrchOwnedBriefWriteIndex {
    param([string] $Line)
    $pattern = '(?i)(\b(?:write|edit|modify|patch|overwrite|save|replace|delete|move|hand-edit|set-content|out-file|add-content|copy-item|move-item|remove-item)\b|\bcopy\b[^\r\n]*\bto\b|(^|\s)>>?\s*["'']?(?:[A-Za-z]:[\\/]|\.{0,2}[\\/]|Assets[\\/]))'
    $match = [regex]::Match($Line, $pattern)
    if (-not $match.Success) { return -1 }
    return $match.Index
}

function Test-OrchOwnedBriefNegated {
    param([string] $Line)
    return [regex]::IsMatch($Line, '(?i)(\b(?:never|do not|don''t|dont|must not|read-only|readonly)\b|\bno writes?\b)')
}

function Get-OwnedOutputBriefProblem {
    param([string] $Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $lines = @($Text -split "`r?`n")
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $line = [string]$lines[$i]
        $writeIndex = Get-OrchOwnedBriefWriteIndex $line
        if ($writeIndex -lt 0) { continue }
        if (Test-OrchOwnedBriefNegated $line) { continue }
        foreach ($pattern in $script:OrchOwnedOutputPatterns) {
            $outputIndex = Get-OrchOwnedBriefOutputIndex $line $pattern
            if ($outputIndex -lt 0 -or $writeIndex -ge $outputIndex) { continue }
            $tail = ConvertTo-OrchOwnedPathText $pattern.Tail
            return "line $($i + 1) writes owned pipeline output for $($pattern.Owner): $tail"
        }
    }
    return ''
}
