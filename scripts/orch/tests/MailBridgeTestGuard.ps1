# MailBridgeTestGuard.ps1 - shared test-only fake-bridge/tripwire guard. No module loads.
# The caller must define the fake Start-OrchMailBridge after all modules load and include
# the literal marker '__FAKE_MAIL_BRIDGE__'. Assert-MailBridgeTestFake checks that function
# is still installed; the real Start-OrchMailBridge tripwire blocks a lost fake.
function New-MailBridgeTestGuard {
    param([string] $Root)
    $dir = Join-Path $Root 'bridge-guard'
    if (-not [IO.Directory]::Exists($dir)) { $null = [IO.Directory]::CreateDirectory($dir) }
    $state = [pscustomobject]@{
        BridgeTripwire = Join-Path $dir 'real-bridge-tripwire.txt'
        DshTripwire = Join-Path $dir 'dsh-tripwire.txt'
        DshEntry = Join-Path $dir 'fake-dsh-tripwire.js'
        SavedBridge = $env:ORCH_TEST_MAIL_BRIDGE_TRIPWIRE
        SavedDsh = $env:ORCH_MAIL_DSH_ENTRY
        SavedDshTrip = $env:ORCH_TEST_MAIL_DSH_TRIPWIRE
    }
    $env:ORCH_TEST_MAIL_BRIDGE_TRIPWIRE = $state.BridgeTripwire
    $env:ORCH_MAIL_DSH_ENTRY = $state.DshEntry
    $env:ORCH_TEST_MAIL_DSH_TRIPWIRE = $state.DshTripwire
    $text = @'
const fs = require('fs');
try { fs.writeFileSync(process.env.ORCH_TEST_MAIL_DSH_TRIPWIRE, 'dsh called'); } catch (e) { }
process.exit(3);
'@
    [IO.File]::WriteAllText($state.DshEntry, $text, (New-Object Text.UTF8Encoding($false)))
    return $state
}

function Assert-MailBridgeTestFake {
    $cmd = Get-Command Start-OrchMailBridge -CommandType Function -ErrorAction SilentlyContinue
    if ($null -eq $cmd) { return $false }
    return [bool]$cmd.ScriptBlock.ToString().Contains('__FAKE_MAIL_BRIDGE__')
}

function Complete-MailBridgeTestGuard {
    param($State)
    $result = [pscustomobject]@{
        BridgeHit = [bool](Test-Path $State.BridgeTripwire)
        DshHit = [bool](Test-Path $State.DshTripwire)
    }
    $env:ORCH_TEST_MAIL_BRIDGE_TRIPWIRE = $State.SavedBridge
    $env:ORCH_MAIL_DSH_ENTRY = $State.SavedDsh
    $env:ORCH_TEST_MAIL_DSH_TRIPWIRE = $State.SavedDshTrip
    return $result
}
