# OrchRecipeValidate.ps1 - semantic validation of actual CLI output and the Blender report.
# Exit code 0 alone is never success. Details name fields and counts, never raw output.

if (-not (Test-Path function:ConvertFrom-OrchUnityCliOutput)) { . (Join-Path $PSScriptRoot 'OrchUnityCliOutput.ps1') }

function New-OrchRecipeCheck {
    param([string] $Name, [bool] $Ok, [string] $Detail = '')
    return [ordered]@{ name = $Name; ok = [bool]$Ok; detail = [string]$Detail }
}

function Test-OrchRecipeProp {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function Get-OrchRecipeResultText {
    param([string] $Stdout, [string] $TestStateRoot = '')
    $text = [string]$Stdout
    $trimmed = $text.Trim()
    if ([string]::IsNullOrWhiteSpace($trimmed)) { return [pscustomobject]@{ Text = ''; Json = $null } }
    $output = ConvertFrom-OrchUnityCliOutput -Text $trimmed -TestStateRoot $TestStateRoot
    if ($output.Format -eq 'table') {
        $value = $output.Result
        $resultText = ''
        if ($value -is [string]) { $resultText = [string]$value }
        elseif ($null -ne $value) { $resultText = ($value | ConvertTo-Json -Compress -Depth 8) }
        return [pscustomobject]@{ Text = $resultText; Json = $output.Json }
    }
    try {
        $parsed = ConvertFrom-Json -InputObject $trimmed
        if ($parsed -is [string]) { return [pscustomobject]@{ Text = [string]$parsed; Json = $null } }
        if (Test-OrchRecipeProp $parsed 'result') {
            $value = $parsed.result
            if ($value -is [string]) { return [pscustomobject]@{ Text = [string]$value; Json = $parsed } }
            return [pscustomobject]@{ Text = ($value | ConvertTo-Json -Compress -Depth 8); Json = $parsed }
        }
        if (Test-OrchRecipeProp $parsed 'data') {
            $data = $parsed.data
            if (Test-OrchRecipeProp $data 'result') {
                $value = $data.result
                # `unity command eval` nests the evaluated value one level deeper.
                if (Test-OrchRecipeProp $value 'result') { $value = $value.result }
                if ($value -is [string]) { return [pscustomobject]@{ Text = [string]$value; Json = $parsed } }
                return [pscustomobject]@{ Text = ($value | ConvertTo-Json -Compress -Depth 8); Json = $parsed }
            }
        }
        return [pscustomobject]@{ Text = $trimmed; Json = $parsed }
    } catch { }
    $lines = @($trimmed -split "`r?`n")
    for ($i = $lines.Count - 1; $i -ge 0 -and $i -ge ($lines.Count - 5000); $i--) {
        $line = $lines[$i].Trim()
        if (-not ($line.StartsWith('{') -and $line.EndsWith('}'))) { continue }
        try {
            $parsed = ConvertFrom-Json -InputObject $line
            if (Test-OrchRecipeProp $parsed 'result') {
                $value = $parsed.result
                if ($value -is [string]) { return [pscustomobject]@{ Text = [string]$value; Json = $parsed } }
                return [pscustomobject]@{ Text = ($value | ConvertTo-Json -Compress -Depth 8); Json = $parsed }
            }
            if ((Test-OrchRecipeProp $parsed 'data') -and (Test-OrchRecipeProp $parsed.data 'result')) {
                $value = $parsed.data.result
                if (Test-OrchRecipeProp $value 'result') { $value = $value.result }
                if ($value -is [string]) { return [pscustomobject]@{ Text = [string]$value; Json = $parsed } }
                return [pscustomobject]@{ Text = ($value | ConvertTo-Json -Compress -Depth 8); Json = $parsed }
            }
        } catch { }
    }
    return [pscustomobject]@{ Text = $trimmed; Json = $null }
}

function Test-OrchRecipeUnityVersion {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $text = (Get-OrchRecipeResultText $Stdout).Text.Trim()
    $present = (-not [string]::IsNullOrWhiteSpace($text))
    [void]$checks.Add((New-OrchRecipeCheck 'version.present' $present $(if ($present) { '' } else { 'no result text' })))
    $plausible = $false
    if ($present -and $text -notmatch '[\r\n]') {
        $plausible = [regex]::IsMatch($text, '^\d{4}\.\d{1,2}\.\d{1,3}[abfp]\d{1,2}$')
    }
    [void]$checks.Add((New-OrchRecipeCheck 'version.plausible' $plausible $(if ($plausible) { '' } else { 'result is not a plausible Unity version' })))
    return [pscustomobject]@{ Ok = $plausible; Checks = @($checks); ErrorCode = if ($plausible) { '' } else { 'version' } }
}

function Test-OrchRecipeHarnessStatus {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $text = (Get-OrchRecipeResultText $Stdout).Text
    $required = @('armed', 'isPlaying', 'compiling', 'jobRunning', 'restorePending', 'leaveInPlayMode')
    $allOk = $true
    foreach ($key in $required) {
        $valid = [regex]::IsMatch($text, "(?im)(?:^|\s)$key=(True|False)(?=\s|$)")
        $present = [regex]::IsMatch($text, "(?im)(?:^|\s)$key=(\S*)")
        $ok = $valid
        $detail = ''
        if (-not $present) { $detail = 'missing' }
        elseif (-not $valid) { $detail = 'malformed' }
        if (-not $ok) { $allOk = $false }
        [void]$checks.Add((New-OrchRecipeCheck "status.$key" $ok $detail))
    }
    $runIdOk = [regex]::IsMatch($text, '(?im)(?:^|\s)runId=(\S+)')
    $latestOk = [regex]::IsMatch($text, '(?im)(?:^|\s)latest=')
    if (-not $runIdOk) { $allOk = $false }
    if (-not $latestOk) { $allOk = $false }
    [void]$checks.Add((New-OrchRecipeCheck 'status.runId' $runIdOk 'missing runId'))
    [void]$checks.Add((New-OrchRecipeCheck 'status.latest' $latestOk 'missing latest'))
    [void]$checks.Add((New-OrchRecipeCheck 'status.observation-only' $true 'observation does not mean the harness passed'))
    return [pscustomobject]@{ Ok = $allOk; Checks = @($checks); ErrorCode = if ($allOk) { '' } else { 'status' } }
}

function Test-OrchRecipeHarnessSelfCheck {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $text = (Get-OrchRecipeResultText $Stdout).Text
    $matches = [regex]::Matches($text, '(?m)^SelfCheck failures=(\d+) -> (\S.*)$')
    $markerOk = ($matches.Count -eq 1)
    [void]$checks.Add((New-OrchRecipeCheck 'selfcheck.marker' $markerOk $(if ($markerOk) { '' } else { 'expected exactly one SelfCheck failures=N -> path line' })))
    $zeroOk = $false; $pathOk = $false; $failLines = [regex]::IsMatch($text, '(?m)^FAIL ')
    if ($markerOk) {
        $zeroOk = ([int]$matches[0].Groups[1].Value -eq 0)
        $pathOk = ($matches[0].Groups[2].Value -match '(?i)selfcheck\.txt\s*$')
    }
    if ($failLines) { $zeroOk = $false }
    [void]$checks.Add((New-OrchRecipeCheck 'selfcheck.zero-failures' $zeroOk $(if ($zeroOk) { '' } else { 'failures is not zero or a FAIL line is present' })))
    [void]$checks.Add((New-OrchRecipeCheck 'selfcheck.path' $pathOk $(if ($pathOk) { '' } else { 'result path is not selfcheck.txt' })))
    $ok = ($markerOk -and $zeroOk -and $pathOk)
    return [pscustomobject]@{ Ok = $ok; Checks = @($checks); ErrorCode = if ($ok) { '' } else { 'selfcheck' } }
}

function Test-OrchRecipeUnityStatus {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $raw = [string]$Stdout
    $norm = (($raw -replace '\\\\', '\') -replace '/', '\')
    $projectOk = [regex]::IsMatch($norm, '(?i)A:\\+Zombera')
    [void]$checks.Add((New-OrchRecipeCheck 'status.project' $projectOk $(if ($projectOk) { '' } else { 'project path A:\Zombera is not reported' })))
    $version = [regex]::Match($norm, '\b\d{4}\.\d{1,2}\.\d{1,3}[abfp]\d{1,2}\b')
    $versionOk = $version.Success
    [void]$checks.Add((New-OrchRecipeCheck 'status.editor' $versionOk $(if ($versionOk) { $version.Value } else { 'no plausible editor version' })))
    $state = [regex]::Match($norm, '(?i)(?:"state"\s*:\s*"([^"]+)"|\bstate\s*[=:]\s*([A-Za-z_]+))')
    $stateOk = $true; $stateDetail = 'state not reported'
    if ($state.Success) {
        $value = if ($state.Groups[1].Success) { $state.Groups[1].Value } else { $state.Groups[2].Value }
        $stateOk = ($value -ieq 'ready')
        $stateDetail = "state=$value"
    }
    [void]$checks.Add((New-OrchRecipeCheck 'status.state' $stateOk $stateDetail))
    $ok = ($projectOk -and $versionOk -and $stateOk)
    return [pscustomobject]@{ Ok = $ok; Checks = @($checks); ErrorCode = if ($ok) { '' } else { 'status' } }
}

function Test-OrchRecipeEvalPing {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $text = (Get-OrchRecipeResultText $Stdout).Text.Trim()
    $ok = ($text -ceq '1')
    [void]$checks.Add((New-OrchRecipeCheck 'ping.value' $ok $(if ($ok) { '' } else { 'expected result 1' })))
    return [pscustomobject]@{ Ok = $ok; Checks = @($checks); ErrorCode = if ($ok) { '' } else { 'ping' } }
}

function Test-OrchRecipeEditorState {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $text = (Get-OrchRecipeResultText $Stdout).Text
    $allOk = $true
    foreach ($key in @('isCompiling', 'isPlaying', 'isPaused')) {
        $matches = [regex]::Matches($text, "(?im)(?:^|\s)$key=(True|False)(?=\s|$)")
        $present = [regex]::IsMatch($text, "(?im)(?:^|\s)$key=")
        $ok = ($matches.Count -eq 1)
        $detail = ''
        if (-not $present) { $detail = 'missing' } elseif ($matches.Count -ne 1) { $detail = 'duplicated or malformed' }
        if (-not $ok) { $allOk = $false }
        [void]$checks.Add((New-OrchRecipeCheck "editor.$key" $ok $detail))
    }
    $dirty = [regex]::Matches($text, '(?im)(?:^|\s)(?:dirtyOpenScenes|dirtyOpenSceneCount|dirtyScenes)=(\d{1,6})(?=\s|$)')
    $dirtyOk = ($dirty.Count -eq 1)
    [void]$checks.Add((New-OrchRecipeCheck 'editor.dirtyOpenScenes' $dirtyOk $(if ($dirtyOk) { $dirty[0].Groups[1].Value } else { 'missing or malformed dirtyOpenScenes' })))
    if (-not $dirtyOk) { $allOk = $false }
    return [pscustomobject]@{ Ok = $allOk; Checks = @($checks); ErrorCode = if ($allOk) { '' } else { 'editor-state' } }
}

function Test-OrchRecipeCompileCheck {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $text = [string]$Stdout
    $document = ConvertFrom-OrchRecipeJsonText $text
    $result = Get-OrchRecipeEnvelopeResult $document
    $diagOk = $null; $errorsOk = $null; $successOk = $null
    if ($null -ne $result -and $result -is [pscustomobject]) {
        if ($null -ne $result.PSObject.Properties['diagnostics']) { $diagOk = (@($result.diagnostics).Count -eq 0) }
        if ($null -ne $result.PSObject.Properties['errors']) { $errorsOk = (@($result.errors).Count -eq 0) }
        if ($null -ne $result.PSObject.Properties['success']) { $successOk = [bool]$result.success }
    }
    $badLine = [regex]::IsMatch($text, '(?i)\b(?:error|warning)\s+CS\d+')
    [void]$checks.Add((New-OrchRecipeCheck 'compile.no-diagnostics' ($null -eq $diagOk -or $diagOk) $(if ($false -eq $diagOk) { 'diagnostics are not empty' } else { '' })))
    [void]$checks.Add((New-OrchRecipeCheck 'compile.no-errors' ($null -eq $errorsOk -or $errorsOk) $(if ($false -eq $errorsOk) { 'errors are not empty' } else { '' })))
    [void]$checks.Add((New-OrchRecipeCheck 'compile.no-error-lines' (-not $badLine) $(if ($badLine) { 'error/warning CS line present' } else { '' })))
    $marker = [regex]::IsMatch($text, '(?i)(no\s+diagnostics|0\s+diagnostics|diagnostics\s*[:=]\s*0|0\s+errors?|errors\s*[:=]\s*0|compiled successfully|compile\s+ok)')
    $signal = ($diagOk -eq $true) -or ($errorsOk -eq $true) -or ($successOk -eq $true) -or $marker
    [void]$checks.Add((New-OrchRecipeCheck 'compile.signal' $signal $(if ($signal) { '' } else { 'no clean compile result was reported' })))
    $ok = ((-not $badLine) -and ($diagOk -ne $false) -and ($errorsOk -ne $false) -and ($successOk -ne $false) -and $signal)
    return [pscustomobject]@{ Ok = $ok; Checks = @($checks); ErrorCode = if ($ok) { '' } else { 'compile' } }
}

function Get-OrchRecipePngInfo {
    param([string] $Path)
    $info = Get-Item -LiteralPath $Path -Force
    if ($info.Length -le 0 -or $info.Length -gt 67108864) { return $null }
    $bytes = [IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -lt 33) { return $null }
    $signature = @(137, 80, 78, 71, 13, 10, 26, 10)
    for ($i = 0; $i -lt 8; $i++) { if ([int]$bytes[$i] -ne $signature[$i]) { return $null } }
    $width = ([int]$bytes[16] -shl 24) -bor ([int]$bytes[17] -shl 16) -bor ([int]$bytes[18] -shl 8) -bor [int]$bytes[19]
    $height = ([int]$bytes[20] -shl 24) -bor ([int]$bytes[21] -shl 16) -bor ([int]$bytes[22] -shl 8) -bor [int]$bytes[23]
    return [pscustomobject]@{ Width = $width; Height = $height; Length = [long]$bytes.Length }
}

function Test-OrchRecipeScreenshot {
    param([string] $Stdout, $Plan)
    $checks = New-Object System.Collections.ArrayList
    $text = (Get-OrchRecipeResultText $Stdout).Text
    $blocked = [regex]::Match($text, '(?im)^RECIPE_BLOCKED reason=([a-z0-9-]{1,80})\s*$')
    if ($blocked.Success) {
        [void]$checks.Add((New-OrchRecipeCheck 'screenshot.not-blocked' $false ('blocked: ' + $blocked.Groups[1].Value)))
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'screenshot-blocked' }
    }
    $marker = [regex]::Match($text, '(?im)^RECIPE_OK path=(.+?) bytes=(\d+) width=(\d+) height=(\d+)\s*$')
    $markerOk = $marker.Success
    [void]$checks.Add((New-OrchRecipeCheck 'screenshot.marker' $markerOk $(if ($markerOk) { '' } else { 'expected one RECIPE_OK marker' })))
    if (-not $markerOk) { return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'screenshot-format' } }
    $expected = $null
    foreach ($output in @($Plan.outputs)) { if ([string]$output.name -eq 'png') { $expected = [string]$output.path } }
    $pathOk = $false
    if (-not [string]::IsNullOrWhiteSpace($expected)) {
        $pathOk = ([IO.Path]::GetFullPath([string]$marker.Groups[1].Value).Equals([IO.Path]::GetFullPath($expected), [StringComparison]::OrdinalIgnoreCase))
    }
    [void]$checks.Add((New-OrchRecipeCheck 'screenshot.path' $pathOk $(if ($pathOk) { '' } else { 'reported path is not the planned run-directory output' })))
    $fileOk = $false; $pngOk = $false; $sizeOk = $false
    if ($pathOk -and [IO.File]::Exists($expected)) {
        $info = Get-Item -LiteralPath $expected -Force
        $fileOk = ((($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -eq 0) -and $info.Length -gt 0)
        $sizeOk = ([long]$info.Length -eq [long]$marker.Groups[2].Value)
        $png = Get-OrchRecipePngInfo $expected
        $pngOk = ($null -ne $png -and $png.Width -eq [int]$marker.Groups[3].Value -and $png.Height -eq [int]$marker.Groups[4].Value)
    }
    [void]$checks.Add((New-OrchRecipeCheck 'screenshot.file' $fileOk $(if ($fileOk) { '' } else { 'PNG is missing, linked or empty' })))
    [void]$checks.Add((New-OrchRecipeCheck 'screenshot.size' $sizeOk $(if ($sizeOk) { '' } else { 'reported byte count does not match the file' })))
    [void]$checks.Add((New-OrchRecipeCheck 'screenshot.png' $pngOk $(if ($pngOk) { '' } else { 'file is not a PNG with the reported dimensions' })))
    $ok = ($pathOk -and $fileOk -and $sizeOk -and $pngOk)
    return [pscustomobject]@{ Ok = $ok; Checks = @($checks); ErrorCode = if ($ok) { '' } else { 'screenshot' } }
}

function Test-OrchRecipeBlenderPing {
    param([string] $Stdout)
    $checks = New-Object System.Collections.ArrayList
    $text = (Get-OrchRecipeResultText $Stdout).Text
    $matches = [regex]::Matches($text, '(?m)^RECIPE_OK\s*$')
    $ok = ($matches.Count -eq 1)
    [void]$checks.Add((New-OrchRecipeCheck 'blender.marker' $ok $(if ($ok) { '' } else { 'expected exactly one RECIPE_OK line' })))
    return [pscustomobject]@{ Ok = $ok; Checks = @($checks); ErrorCode = if ($ok) { '' } else { 'blender-ping' } }
}

function Read-OrchRecipeBlenderReport {
    param([string] $Path, [int] $ExpectedCount, [int] $ExpectedFaces, [string[]] $InputNames, [DateTime] $RunStartUtc)
    $checks = New-Object System.Collections.ArrayList
    $fail = { param($name, $detail) [void]$checks.Add((New-OrchRecipeCheck $name $false $detail)) }
    if (-not [IO.File]::Exists($Path)) {
        & $fail 'report.exists' 'missing report'
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'report-missing' }
    }
    $info = Get-Item -LiteralPath $Path -Force
    if (($info.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or $info.Length -le 0 -or $info.Length -gt 1048576) {
        & $fail 'report.file' 'report is linked, empty or too large'
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'report-bad' }
    }
    if ($info.LastWriteTimeUtc -lt $RunStartUtc.AddSeconds(-5)) { & $fail 'report.fresh' 'report predates this run' }
    else { [void]$checks.Add((New-OrchRecipeCheck 'report.fresh' $true)) }
    try { $doc = [IO.File]::ReadAllText($Path, [Text.Encoding]::UTF8) | ConvertFrom-Json }
    catch {
        & $fail 'report.json' 'report is not valid JSON'
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'report-json' }
    }
    $schemaOk = ((Test-OrchRecipeProp $doc 'schema') -and [string]$doc.schema -ceq 'orch.recipe.blender-fbx-audit/1')
    [void]$checks.Add((New-OrchRecipeCheck 'report.schema' $schemaOk $(if ($schemaOk) { '' } else { 'schema mismatch' })))
    if (-not (Test-OrchRecipeProp $doc 'files')) {
        & $fail 'report.files' 'missing files array'
        return [pscustomobject]@{ Ok = $false; Checks = @($checks); ErrorCode = 'report-files' }
    }
    $rows = @($doc.files)
    $expected = if ($ExpectedCount -gt 0) { $ExpectedCount } else { @($InputNames).Count }
    $countOk = ($rows.Count -eq $expected)
    [void]$checks.Add((New-OrchRecipeCheck 'report.count' $countOk "rows=$($rows.Count) expected=$expected"))
    $inputCountOk = ($null -ne $doc.PSObject.Properties['inputCount'] -and [int]$doc.inputCount -eq $expected)
    [void]$checks.Add((New-OrchRecipeCheck 'report.inputCount' $inputCountOk "inputCount=$($doc.inputCount) expected=$expected"))
    if ($null -ne $doc.PSObject.Properties['expectedCount'] -and $null -ne $doc.expectedCount) {
        $declaredOk = ([int]$doc.expectedCount -eq $expected)
        [void]$checks.Add((New-OrchRecipeCheck 'report.expectedCount' $declaredOk "declared=$($doc.expectedCount) expected=$expected"))
    }
    $allPassed = ($null -ne $doc.PSObject.Properties['checks'] -and (Test-OrchRecipeProp $doc.checks 'allFilesPassed') -and [bool]$doc.checks.allFilesPassed)
    [void]$checks.Add((New-OrchRecipeCheck 'report.allFilesPassed' $allPassed $(if ($allPassed) { '' } else { 'adapter did not mark every file as passed' })))
    $generatedOk = $false
    if (Test-OrchRecipeProp $doc 'generatedUtc') {
        try {
            $generated = [DateTime]::Parse([string]$doc.generatedUtc, [Globalization.CultureInfo]::InvariantCulture,
                [Globalization.DateTimeStyles]::RoundtripKind).ToUniversalTime()
            $generatedOk = ($generated -ge $RunStartUtc.AddSeconds(-120) -and $generated -le [DateTime]::UtcNow.AddSeconds(300))
        } catch { $generatedOk = $false }
    }
    [void]$checks.Add((New-OrchRecipeCheck 'report.generatedUtc' $generatedOk $(if ($generatedOk) { '' } else { 'stale or unparseable generatedUtc' })))
    $rowOk = $true; $firstBad = ''
    foreach ($row in $rows) {
        $name = if (Test-OrchRecipeProp $row 'name') { [string]$row.name } else { '<unnamed>' }
        $bad = ''
        if ((Test-OrchRecipeProp $row 'error') -and -not [string]::IsNullOrWhiteSpace([string]$row.error)) { $bad = 'audit-error' }
        elseif (-not (Test-OrchRecipeProp $row 'verts') -or [int]$row.verts -le 0) { $bad = 'verts' }
        elseif (-not (Test-OrchRecipeProp $row 'polys') -or [int]$row.polys -le 0) { $bad = 'faces' }
        elseif (-not (Test-OrchRecipeProp $row 'weighted') -or [int]$row.weighted -ne [int]$row.verts) { $bad = 'weight-coverage' }
        elseif (-not (Test-OrchRecipeProp $row 'bones') -or [int]$row.bones -le 0) { $bad = 'bones' }
        elseif (-not (Test-OrchRecipeProp $row 'bound') -or -not [bool]$row.bound) { $bad = 'armature-binding' }
        elseif (-not (Test-OrchRecipeProp $row 'uv') -or -not [bool]$row.uv) { $bad = 'uv' }
        elseif (-not (Test-OrchRecipeProp $row 'base') -or [string]::IsNullOrWhiteSpace([string]$row.base)) { $bad = 'basecolor' }
        elseif ($ExpectedFaces -gt 0 -and [int]$row.polys -ne $ExpectedFaces) { $bad = 'expected-faces' }
        if ($bad) { $rowOk = $false; if (-not $firstBad) { $firstBad = "$name=$bad" } }
    }
    [void]$checks.Add((New-OrchRecipeCheck 'report.rows' $rowOk $firstBad))
    $namesOk = $false
    if ($rows.Count -gt 0) {
        $actualNames = @($rows | ForEach-Object { ([string]$_.name).ToLowerInvariant() } | Sort-Object)
        $wantedNames = @($InputNames | ForEach-Object { ([string]$_).ToLowerInvariant() } | Sort-Object)
        $namesOk = (($actualNames -join '|') -ceq ($wantedNames -join '|'))
    }
    [void]$checks.Add((New-OrchRecipeCheck 'report.names' $namesOk 'report names do not match the input directory'))
    $ok = $true
    foreach ($c in $checks) { if (-not [bool]$c.ok) { $ok = $false } }
    return [pscustomobject]@{ Ok = $ok; Checks = @($checks); ErrorCode = if ($ok) { '' } else { 'report-validation' } }
}
