# Builds the LAB+MELEE-only version of the two partial files that Direct Control has
# already wrapped in IsManualAttacker guards. Every Direct-Control-only expression is
# reverted to the pre-DC text, exactly as Direct Control's own patch records it
# (artifacts/direct-control/apply/direct-control.diff, base blob b1fe42b1b / 2506a57b4).
# No OTHER code is added; nothing else in the file is touched.
$ErrorActionPreference = 'Stop'
$live = 'A:\Zombera'
$out  = 'C:\Users\codyc\AppData\Local\Temp\claude\combat-commit\target'

$edits = @(
    @{
        File = 'Assets/01_Game/05_Combat/Management/CombatEncounterManager.cs'
        Pairs = @(
            @(
                "            if (alignAttackerToDefenderBeforeAttack && smoothFacingDuringWindup`n                && !IsManualAttacker(state.PendingAttacker))`n",
                "            if (alignAttackerToDefenderBeforeAttack && smoothFacingDuringWindup)`n"
            ),
            @(
                "                if (!IsManualAttacker(initiator)) initiator.Controller?.Stop();`n                if (!IsManualAttacker(target)) target.Controller?.Stop();`n",
                "                initiator.Controller?.Stop();`n                target.Controller?.Stop();`n"
            )
        )
    },
    @{
        File = 'Assets/01_Game/05_Combat/Management/CombatEncounterManager.Resolution.cs'
        Pairs = @(
            @(
                "            // A directly controlled unit never swings on the encounter's clock — the player swings by clicking.`n            // It counts as busy, so the turn is handed to its opponent in this same tick and the opponent's`n            // cadence is unchanged; the manual side can never be the one BeginEncounterSwing is called for.`n            if (IsManualAttacker(attacker) || _swingClock.IsSwinging(attacker.GetInstanceID(), now))`n            {`n                if (IsManualAttacker(defender) || _swingClock.IsSwinging(defender.GetInstanceID(), now))`n",
                "            if (_swingClock.IsSwinging(attacker.GetInstanceID(), now))`n            {`n                if (_swingClock.IsSwinging(defender.GetInstanceID(), now))`n"
            ),
            @(
                "                if (!IsManualAttacker(attacker)) attacker.Controller?.Stop();`n                if (!IsManualAttacker(defender)) defender.Controller?.Stop();`n",
                "                attacker.Controller?.Stop();`n                defender.Controller?.Stop();`n"
            ),
            @(
                "            // The mouse owns a directly controlled attacker's facing; its opponent is still aligned.`n            if (alignAttackerToDefenderBeforeAttack && !IsManualAttacker(attacker))`n",
                "            if (alignAttackerToDefenderBeforeAttack)`n"
            ),
            @(
                "            if (alignAttackerToDefenderBeforeAttack && !IsManualAttacker(attacker))`n",
                "            if (alignAttackerToDefenderBeforeAttack)`n",
                1
            )
        )
    }
)

New-Item -ItemType Directory -Force -Path $out | Out-Null
foreach ($e in $edits) {
    $src = Join-Path $live ($e.File -replace '/', '\')
    $text = [System.IO.File]::ReadAllText($src)
    foreach ($p in $e.Pairs) {
        $want = if ($p.Count -ge 3) { $p[2] } else { 1 }
        $n = ([regex]::Matches($text, [regex]::Escape($p[0]))).Count
        if ($n -ne $want) { throw "expected exactly $want match(es), found $n in $($e.File) for: $($p[0].Split("`n")[0])" }
        $text = $text.Replace($p[0], $p[1])
    }
    $dst = Join-Path $out (Split-Path -Leaf $e.File)
    [System.IO.File]::WriteAllText($dst, $text)
    Write-Host "wrote $dst"
}
