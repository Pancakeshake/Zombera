$ErrorActionPreference = 'Stop'

. (Join-Path $PSScriptRoot 'TestLabGuard.ps1')
Assert-OrchLabSuite $PSScriptRoot

# Behavioral regression test for the Grand Orchestrator task prompt.
# The real New-OrchGrandPlanTurnTask body is loaded from the production file and
# called with isolated fakes; the rendered Open decisions section is the contract.

function Fail([string] $Detail) {
    [Console]::Error.WriteLine('FAIL ' + $Detail)
    exit 1
}

function Assert-True($Condition, [string] $Detail) {
    if (-not $Condition) { throw $Detail }
}

try {
    $testDir = $PSScriptRoot
    $workDir = Split-Path -Parent $testDir
    $orchPath = Join-Path $workDir 'OrchThreadGrandPlan.ps1'

    if (-not [IO.File]::Exists($orchPath)) { Fail ('missing file: ' + $orchPath) }

    # State lives under this package's isolated test-state root, unique to this run.
    $labRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..')).TrimEnd('\')
    $script:TestStateRoot = Join-Path $labRoot ('test-state\grandplan-decisions-' + [Guid]::NewGuid().ToString('N'))
    $script:FakeRoot = $script:TestStateRoot
    $script:FakeThreadDir = Join-Path $script:TestStateRoot 'threads\grandplan'
    $script:FakeHandoffRoot = Join-Path $script:TestStateRoot 'handoff'
    $script:FakeLab = Join-Path $script:TestStateRoot 'lab'
    $script:FakeSnapshotRoot = Join-Path $script:TestStateRoot 'snapshot'
    $null = [IO.Directory]::CreateDirectory($script:FakeRoot)
    $null = [IO.Directory]::CreateDirectory($script:FakeThreadDir)
    $null = [IO.Directory]::CreateDirectory($script:FakeHandoffRoot)
    $null = [IO.Directory]::CreateDirectory($script:FakeLab)
    $null = [IO.Directory]::CreateDirectory($script:FakeSnapshotRoot)

    # Parse the production file, never dot-source the file itself. Load every
    # function definition text into this test scope, then override the dependencies.
    $tokens = $null
    $parseErrors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile($orchPath, [ref]$tokens, [ref]$parseErrors)
    if ($null -ne $parseErrors -and $parseErrors.Count -gt 0) {
        Fail ('parse errors in ' + $orchPath + ': ' + [string]$parseErrors[0].Message)
    }

    $functionNodes = @($ast.FindAll({
        param($Node)
        $Node -is [System.Management.Automation.Language.FunctionDefinitionAst]
    }, $true))
    if ($functionNodes.Count -eq 0) { Fail ('no function definitions found in ' + $orchPath) }
    foreach ($functionNode in $functionNodes) {
        . ([scriptblock]::Create([string]$functionNode.Extent.Text))
    }

    # Isolated fakes. None of these touch real orch state.
    function Get-OrchThreadDir {
        param([string] $Root, [string] $Name)
        if (-not [IO.Directory]::Exists($script:FakeThreadDir)) { $null = [IO.Directory]::CreateDirectory($script:FakeThreadDir) }
        return $script:FakeThreadDir
    }

    function Get-OrchThreadHandoffRoot {
        param([string] $Root)
        return $script:FakeHandoffRoot
    }

    function Get-OrchThreadRulesText {
        return 'rules: static test rules'
    }

    function Get-OrchThreadStatusText {
        param([string] $Root)
        return 'store=ok'
    }

    function Get-OrchReadState {
        param([string] $Root)
        return [pscustomobject]@{ State = $script:FakeState }
    }

    function Read-OrchThreadMessages {
        param([string] $Root, [string] $Name, [int] $Last = 0)
        return @()
    }

    function Get-OrchGrandPlanLab {
        param([string] $Root)
        return $script:FakeLab
    }

    function New-OrchGrandPlanSourceSnapshot {
        param([string] $Root, [string] $Lab, [string] $IndexPath)
        return [pscustomobject]@{
            repoRoot = Join-Path $script:FakeSnapshotRoot 'repo'
            root = $script:FakeSnapshotRoot
            mapPath = Join-Path $script:FakeSnapshotRoot 'map.json'
            carrierPath = Join-Path $script:FakeSnapshotRoot 'carrier.md'
            rulesPath = Join-Path $script:FakeSnapshotRoot 'rules.md'
            indexPath = Join-Path $script:FakeHandoffRoot 'INDEX.md'
            indexAvailable = $false
        }
    }

    function Add-OrchSharedPromptPolicy {
        param([string] $Root, [string] $Text, [string] $Role)
        return $Text
    }

    function Write-OrchTextAtomic {
        param([string] $Path, [string] $Text)
    }

    # Loaded functions created from extent text have no script-file association, so
    # their automatic $PSScriptRoot is empty. The production policy-root line calls
    # Join-Path with that value; this narrow shim keeps the unmodified real body from
    # throwing there while delegating every normal path to the real cmdlet.
    function Join-Path {
        param([string] $Path, [string] $ChildPath)
        if ([string]::IsNullOrEmpty($Path)) { return $ChildPath }
        return Microsoft.PowerShell.Management\Join-Path -Path $Path -ChildPath $ChildPath
    }

    function New-Decision([string] $Id, [string] $Question, [string] $State) {
        return [pscustomobject]@{ id = $Id; question = $Question; state = $State }
    }

    function Get-OpenDecisionsSection([string] $Text, [string] $Name) {
        $startMarker = '## Open decisions'
        $endMarker = '## Last 20 grandplan messages'
        $start = $Text.IndexOf($startMarker)
        Assert-True ($start -ge 0) ($Name + ': rendered text is missing ' + $startMarker)
        $end = $Text.IndexOf($endMarker, $start + $startMarker.Length)
        Assert-True ($end -ge 0) ($Name + ': rendered text is missing ' + $endMarker)
        $section = $Text.Substring($start + $startMarker.Length, $end - $start - $startMarker.Length)
        return $section.Trim()
    }

    function Invoke-Case([string] $Name, $State, [object[]] $OpenDecisions, [object[]] $ClosedDecisions) {
        try {
            $script:FakeState = $State
            $result = New-OrchGrandPlanTurnTask -Root $script:FakeRoot -Text $script:UserText

            Assert-True ($null -ne $result) ($Name + ': result is null')
            Assert-True ($null -ne $result.PSObject.Properties['Text']) ($Name + ': result has no Text property')
            $text = [string]$result.Text
            Assert-True (-not [string]::IsNullOrWhiteSpace($text)) ($Name + ': rendered text is empty')
            Assert-True ($text.Contains($script:UserText)) ($Name + ': user text was not preserved verbatim')

            $section = Get-OpenDecisionsSection $text $Name
            Assert-True (-not [string]::IsNullOrWhiteSpace($section)) ($Name + ': Open decisions section is empty')
            Assert-True (-not $section.Contains('System.Object[]')) ($Name + ': rendered Open decisions section contains System.Object[]')

            if ($Name -eq 'zero') {
                Assert-True ($section -ceq '(none)') ($Name + ': expected exactly (none), got: ' + $section)
            } else {
                $lines = @($section -split "\r?\n")
                Assert-True ($lines.Count -eq $OpenDecisions.Count) ($Name + ': expected ' + [string]$OpenDecisions.Count + ' decision line(s), got ' + [string]$lines.Count)
                for ($i = 0; $i -lt $OpenDecisions.Count; $i++) {
                    $decision = $OpenDecisions[$i]
                    $expected = '- ' + [string]$decision.id + ': ' + [string]$decision.question
                    Assert-True ($lines[$i] -ceq $expected) ($Name + ': decision line mismatch; expected: ' + $expected + '; got: ' + $lines[$i])
                    Assert-True ($lines[$i] -cmatch '^- .+?: .+$') ($Name + ': line does not match decision format: ' + $lines[$i])
                    Assert-True ($lines[$i].Contains([string]$decision.id)) ($Name + ': line is missing decision id: ' + [string]$decision.id)
                    Assert-True ($lines[$i].Contains([string]$decision.question)) ($Name + ': line is missing decision question: ' + [string]$decision.question)
                }
                foreach ($closed in @($ClosedDecisions)) {
                    Assert-True (-not $section.Contains([string]$closed.id)) ($Name + ': closed decision id leaked: ' + [string]$closed.id)
                    Assert-True (-not $section.Contains([string]$closed.question)) ($Name + ': closed decision question leaked: ' + [string]$closed.question)
                }
            }

            Write-Output ('PASS ' + $Name)
        } catch {
            $detail = [string]$_.Exception.Message
            if (-not $detail.StartsWith($Name + ': ')) { $detail = $Name + ': ' + $detail }
            Fail $detail
        }
    }

    # The user text includes a newline, both quote styles, non-ASCII characters, a
    # literal heading line, and a literal System.Object[] marker. Non-ASCII is built
    # from char codes so the test source stays encoding-safe on Windows PowerShell 5.1.
    $nonAscii = [string]([char]0x4F60) + [string]([char]0x597D) + [string]([char]0x00E9)
    $script:UserText = "user line one with `"double quotes`" and 'single quotes'`n## Open decisions`nSystem.Object[] must survive as literal user text.`nUnicode: $nonAscii`nuser last line"

    $closedZero = New-Decision 'D-CLOSED-ZERO' 'Closed zero decision must not render' 'closed'
    $answeredZero = New-Decision 'D-ANSWERED-ZERO' 'Answered zero decision must not render' 'answered'
    $zeroState = [pscustomobject]@{ decisions = @($closedZero, $answeredZero) }
    Invoke-Case 'zero' $zeroState @() @($closedZero, $answeredZero)

    $openOne = New-Decision 'D-1' 'Which worker should route this turn?' 'open'
    $closedOne = New-Decision 'D-CLOSED-ONE' 'Closed one decision must not render' 'closed'
    $oneState = [pscustomobject]@{ decisions = @($openOne, $closedOne) }
    Invoke-Case 'one' $oneState @($openOne) @($closedOne)

    $openA = New-Decision 'D-2' 'Ship which build?' 'open'
    $openB = New-Decision 'D-10' 'Route where: local or cloud?' 'open'
    $closedMulti = New-Decision 'D-CLOSED-MULTI' 'Closed multi decision must not render' 'closed'
    $multipleState = [pscustomobject]@{ decisions = @($openA, $openB, $closedMulti) }
    Invoke-Case 'multiple' $multipleState @($openA, $openB) @($closedMulti)

    Write-Output 'ALL PASS'
    exit 0
} catch {
    [Console]::Error.WriteLine('FAIL ' + $_.Exception.Message)
    exit 1
}
