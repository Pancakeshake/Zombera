# Focused display-boundary controls; dot-sourced by Test-Ctx.ps1.
. (Join-Path $PSScriptRoot '..\ctx\CtxCore.ps1')
. (Join-Path $PSScriptRoot '..\ctx\CtxView.ps1')
$apiToken = 'sk-' + ('A' * 32)
$boundaryLine = ('x' * 1100) + ' ' + $apiToken + ('z' * 900)
$clipped = Get-CtxClippedLine -Line $boundaryLine -MaxBytes 1200
if ($clipped.Contains($apiToken) -or $clipped.Contains('sk-AAAA')) { throw 'recognized API token leaked at clipping boundary' }
$showClipped = Get-CtxClippedLine -Line (('x' * 1900) + ' ' + $apiToken + ('z' * 900)) -MaxBytes 2000
if ($showClipped.Contains($apiToken) -or $showClipped.Contains('sk-AAAA')) { throw 'recognized API token leaked at show clipping boundary' }
$safeShort = 'short safe text 😀'
if ((Get-CtxClippedLine -Line $safeShort) -cne $safeShort) { throw 'safe short line changed' }
$pem = "-----BEGIN PRIVATE KEY-----`r`n" + ('BASE64BODYMARKER' * 20) + "`r`n-----END PRIVATE KEY-----"
$state = Join-Path $PSScriptRoot '..\..\..\test-state\ctx-redaction-boundary'
$null = New-Item -ItemType Directory -Path $state -Force
$pemPath = Join-Path $state ('pem-' + [guid]::NewGuid().ToString('N') + '.txt')
$longPem = "-----BEGIN PRIVATE KEY-----`r`n" + (('BASE64BODYMARKER' + "`r`n") * 40) + "-----END PRIVATE KEY-----`r`n" + (('safe tail line' + "`r`n") * 20)
[IO.File]::WriteAllText($pemPath, $longPem, (New-Object Text.UTF8Encoding($false)))
$before = (Get-FileHash -LiteralPath $pemPath -Algorithm SHA256).Hash
$scan = Get-CtxScan -Path $pemPath -HeadCount 3 -TailCount 3 -MaxMatter 2
$shown = (@($scan.Head) + @($scan.Tail) + @($scan.Matter | ForEach-Object { $_.Text })) -join "`r`n"
$viewPem = Join-Path $state ('view-pem-' + [guid]::NewGuid().ToString('N') + '.txt')
$longBlock = "-----BEGIN PRIVATE KEY-----`r`n" + (('LONGPEMBODYMARKER' + ('x' * 900) + "`r`n") * 12) + "-----END PRIVATE KEY-----`r`n"
[IO.File]::WriteAllText($viewPem, $longBlock, (New-Object Text.UTF8Encoding($false)))
$viewBefore = (Get-FileHash -LiteralPath $viewPem -Algorithm SHA256).Hash
$view = Get-CtxView -StdoutPath $viewPem -StderrPath '' -Id '20200101-000000-abcdef' -Command 'generic' -ExitCode 0 -Max 40
$viewAfter = (Get-FileHash -LiteralPath $viewPem -Algorithm SHA256).Hash
$after = (Get-FileHash -LiteralPath $pemPath -Algorithm SHA256).Hash
if ($shown.Contains('BASE64BODYMARKER')) { throw 'PEM body leaked from head/tail scan after markers were omitted' }
if ($view.Text.Contains('LONGPEMBODYMARKER')) { throw 'PEM body leaked from bounded compact view when end marker was outside byte budget' }
if ($before -cne $after) { throw 'display scan changed retained raw file hash' }
if ($viewBefore -cne $viewAfter) { throw 'compact view changed retained raw file hash' }
$suitePath = Join-Path $state ('suite-pem-' + [guid]::NewGuid().ToString('N') + '.txt')
$suiteText = "-----BEGIN PRIVATE KEY-----`r`n" + ((1..12 | ForEach-Object { 'FAIL LONGPEMBODYMARKER-' + $_ + ('x' * 700) }) -join "`r`n") + "`r`n12 passed, 1 failed`r`n-----END PRIVATE KEY-----`r`n" + ((1..45 | ForEach-Object { 'ordinary filler line ' + $_ }) -join "`r`n") + "`r`n14 passed, 1 failed`r`nFAIL ordinary visible control`r`n"
[IO.File]::WriteAllText($suitePath, $suiteText, (New-Object Text.UTF8Encoding($false)))
$suiteHash = (Get-FileHash -LiteralPath $suitePath -Algorithm SHA256).Hash
$suiteView = Get-CtxView -StdoutPath $suitePath -StderrPath '' -Id '20200101-000000-abcdef' -Command 'powershell -File Test-Fake.ps1' -ExitCode 1 -Max 40
if ($suiteView.Text.Contains('LONGPEMBODYMARKER')) { throw 'suite selector leaked PEM body text' }
if ($suiteView.Text.Contains('12 passed, 1 failed')) { throw 'suite selector surfaced a PEM-embedded summary' }
if (-not $suiteView.Text.Contains('14 passed, 1 failed')) { throw 'suite selector lost the ordinary summary line' }
if (-not $suiteView.Text.Contains('FAIL ordinary visible control')) { throw 'suite selector lost an ordinary FAIL control' }
if (-not $suiteView.Text.StartsWith('exit code: 1') -or $suiteView.Bytes -gt 7000 -or -not $suiteView.Text.Contains('full output: ctx show')) { throw 'suite view lost exit/hint or exceeded its byte budget' }
if ((Get-FileHash -LiteralPath $suitePath -Algorithm SHA256).Hash -cne $suiteHash) { throw 'suite display changed retained raw hash' }
$routeText = "-----BEGIN PRIVATE KEY-----`r`nsecret-listing-LONGPEMBODYMARKER`r`n-----END PRIVATE KEY-----`r`nordinary-entry`r`n"
$routePath = Join-Path $state ('selected-route-' + [guid]::NewGuid().ToString('N') + '.txt')
[IO.File]::WriteAllText($routePath, $routeText, (New-Object Text.UTF8Encoding($false)))
$routeHash = (Get-FileHash -LiteralPath $routePath -Algorithm SHA256).Hash
$listing = @(Get-CtxListingLines $routePath) -join "`r`n"
$git = @(Get-CtxGitLines $routePath 'git-status') -join "`r`n"
$diffstat = @(Get-CtxGitLines $routePath 'git-diffstat') -join "`r`n"
$gitlog = @(Get-CtxGitLines $routePath 'git-log') -join "`r`n"
if ($listing.Contains('LONGPEMBODYMARKER') -or $git.Contains('LONGPEMBODYMARKER') -or $diffstat.Contains('LONGPEMBODYMARKER') -or $gitlog.Contains('LONGPEMBODYMARKER')) { throw 'listing/git selector leaked PEM body text' }
if ((Get-FileHash -LiteralPath $routePath -Algorithm SHA256).Hash -cne $routeHash) { throw 'listing/git display changed retained raw hash' }
Write-Output 'passed: boundary token scrub, short safe bytes, PEM head/tail and bounded summary with unchanged raw hashes'
Write-Output 'passed: suite selection hides PEM FAIL/summary while keeping outside summary, FAIL, exit, hint and byte cap'
Write-Output 'passed: listing, git-status, git-diffstat and git-log selections mask PEM body text'
