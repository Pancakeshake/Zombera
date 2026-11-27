# OrchUsagePageSlots.ps1 - the Slots tab: one row per chat with its editor booking,
# queue position or idle state. Read-only; Windows PowerShell 5.1 only. This file is
# self-contained so it can be dot-sourced without the other page files being loaded.
$script:OrchUsageSlotsCss = @'
.slots-list{display:flex;flex-direction:column}
.slots-row{display:grid;grid-template-columns:28px 10px minmax(0,1fr) auto;gap:5px 10px;align-items:center;padding:9px 2px;border-top:1px solid var(--grid)}
.slots-row:first-child{border-top:0}
.slots-rank{color:var(--muted);font-size:11.5px;font-variant-numeric:tabular-nums;text-align:right}
.slots-main{min-width:0}
.slots-title{font-weight:650;overflow-wrap:anywhere}
.slots-name{display:block;color:var(--muted);font-size:11px;overflow-wrap:anywhere}
.slots-state{font-size:11.5px;font-weight:650;white-space:nowrap}
.slots-meta{grid-column:3/5;color:var(--muted);font-size:11.5px;overflow-wrap:anywhere}
.slots-row.state-holding .slots-state{color:var(--green)}
.slots-row.state-booked .slots-state{color:var(--blue)}
.slots-row.state-queued .slots-state{color:var(--amber)}
.slots-row.state-idle .slots-state{color:var(--muted)}
.slots-row .chat-dot{display:inline-block;width:8px;height:8px;border-radius:50%;background:var(--muted)}
.slots-row.state-holding .chat-dot{background:var(--green)}
.slots-row.state-booked .chat-dot{background:var(--blue)}
.slots-row.state-queued .chat-dot{background:var(--amber)}
.slots-row.state-idle .chat-dot{background:var(--muted)}
.slots-head-actions{display:inline-flex;align-items:center;gap:6px;flex-wrap:wrap}
.slots-action-status{font-size:11.5px;color:var(--muted)}
.slots-row-end{display:inline-flex;align-items:center;gap:8px}
.slots-cancel-btn{padding:2px 8px;font-size:11px;border-color:rgba(248,113,113,.45);color:#fca5a5;background:rgba(248,113,113,.1)}
.slots-cancel-btn:hover:not(:disabled){background:rgba(248,113,113,.22);border-color:#f87171}
'@

function Get-OrchUsageSlotValue {
    param($Object, [string] $Name, $Default = $null)
    if ($null -eq $Object) { return $Default }
    if ($Object -is [System.Collections.IDictionary]) {
        if ($Object.Contains($Name)) { return $Object[$Name] }
        return $Default
    }
    $prop = $Object.PSObject.Properties[$Name]
    if ($null -ne $prop) { return $prop.Value }
    return $Default
}

function Test-OrchUsageSlotField {
    param($Object, [string] $Name)
    if ($null -eq $Object) { return $false }
    if ($Object -is [System.Collections.IDictionary]) { return $Object.Contains($Name) }
    return ($null -ne $Object.PSObject.Properties[$Name])
}

function Get-OrchUsageSlotSlug {
    param([string] $Value)
    $slug = ([string]$Value).ToLowerInvariant()
    $slug = [regex]::Replace($slug, '[^a-z0-9]+', '-').Trim('-')
    if ($slug.Length -gt 40) { $slug = $slug.Substring(0, 40).TrimEnd('-') }
    return $slug
}

function Get-OrchUsageSlotNumber {
    param($Value, [int] $Default = -1)
    $n = 0
    if ($null -ne $Value -and [int]::TryParse([string]$Value, [ref]$n)) { return $n }
    return $Default
}

function Test-OrchUsageSlotHold {
    param($HoldNames, $Slugs)
    foreach ($h in @($HoldNames)) {
        $hold = ([string]$h).Trim().ToLowerInvariant()
        if ([string]::IsNullOrWhiteSpace($hold)) { continue }
        if (-not $hold.StartsWith('chat:')) { return $true }
        $suffix = $hold.Substring(5)
        $holdSlug = Get-OrchUsageSlotSlug $suffix
        foreach ($s in @($Slugs)) {
            $slug = [string]$s
            if ([string]::IsNullOrWhiteSpace($slug)) { continue }
            if ($holdSlug -eq $slug -or $suffix -eq $slug) { return $true }
        }
    }
    return $false
}

function Find-OrchUsageSlotChat {
    param([string] $Owner, $NameMap, $TitleMap, $SlugMap)
    if ([string]::IsNullOrWhiteSpace($Owner)) { return -1 }
    $key = $Owner.Trim().ToLowerInvariant()
    if ($NameMap.ContainsKey($key)) { return [int]$NameMap[$key] }
    if ($TitleMap.ContainsKey($key)) { return [int]$TitleMap[$key] }
    $slug = Get-OrchUsageSlotSlug $key
    if (-not [string]::IsNullOrWhiteSpace($slug) -and $SlugMap.ContainsKey($slug)) { return [int]$SlugMap[$slug] }
    if ($key.Length -gt 5 -and $key.Substring(0, 5) -eq 'chat:') {
        $key = $key.Substring(5)
        if ($NameMap.ContainsKey($key)) { return [int]$NameMap[$key] }
        if ($TitleMap.ContainsKey($key)) { return [int]$TitleMap[$key] }
        $slug = Get-OrchUsageSlotSlug $key
        if (-not [string]::IsNullOrWhiteSpace($slug) -and $SlugMap.ContainsKey($slug)) { return [int]$SlugMap[$slug] }
    }
    return -1
}

function ConvertTo-OrchUsageSlotHtml {
    param($Value)
    if ($null -eq $Value) { return '' }
    return ([string]$Value).Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;').Replace('"', '&quot;')
}

function Get-OrchUsageSlots {
    param([string] $Root, $Chats, $Queue, $Holds, $EditorHolder)
    $result = [pscustomobject][ordered]@{ rows = @(); count = 0; error = '' }
    try {
        if (Test-Path function:Get-OrchUsageOverride) {
            $injected = Get-OrchUsageOverride $Root 'ORCH_TEST_SLOTS_ERROR'
            if (-not [string]::IsNullOrWhiteSpace([string]$injected)) { throw [string]$injected }
        }

        $queueItems = @(Get-OrchUsageSlotValue $Queue 'queueActive' @())
        if ($queueItems.Count -eq 0 -and $null -ne $Queue -and -not ($Queue -is [System.Collections.IDictionary])) {
            $list = @($Queue)
            if ($list.Count -gt 0 -and (Test-OrchUsageSlotField $list[0] 'owner')) { $queueItems = $list }
        }
        if ($null -eq $Holds) { $Holds = Get-OrchUsageSlotValue $Queue 'holds' @() }

        $holdNames = @()
        foreach ($h in @($Holds)) {
            $holdName = [string](Get-OrchUsageSlotValue $h 'name' '')
            if (-not [string]::IsNullOrWhiteSpace($holdName)) { $holdNames += $holdName.Trim() }
        }

        $chatRows = @()
        $nameMap = @{}
        $titleMap = @{}
        $slugMap = @{}
        $inputIndex = 0
        foreach ($c in @($Chats)) {
            if ($null -eq $c) { $inputIndex++; continue }
            $name = [string](Get-OrchUsageSlotValue $c 'name' '')
            $title = [string](Get-OrchUsageSlotValue $c 'title' '')
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            if ([string]::IsNullOrWhiteSpace($name)) { $name = $title }
            $nameSlug = Get-OrchUsageSlotSlug $name
            $titleSlug = Get-OrchUsageSlotSlug $title
            $row = [ordered]@{
                kind = 'chat'; name = $name; title = $title; entries = @()
                inputIndex = $inputIndex; nameSlug = $nameSlug; titleSlug = $titleSlug
                isHolder = $false; state = 'idle'; bookingId = ''; booking = ''; holder = ''
                bookSeq = 0; sortSeq = -1; sortInput = $inputIndex
            }
            $chatRows += ,$row
            $rowIndex = $chatRows.Count - 1
            $nameKey = $name.Trim().ToLowerInvariant()
            if ($nameKey -and -not $nameMap.ContainsKey($nameKey)) { $nameMap[$nameKey] = $rowIndex }
            $titleKey = $title.Trim().ToLowerInvariant()
            if ($titleKey -and -not $titleMap.ContainsKey($titleKey)) { $titleMap[$titleKey] = $rowIndex }
            if ($nameSlug -and -not $slugMap.ContainsKey($nameSlug)) { $slugMap[$nameSlug] = $rowIndex }
            if ($titleSlug -and -not $slugMap.ContainsKey($titleSlug)) { $slugMap[$titleSlug] = $rowIndex }
            $inputIndex++
        }

        $unmatched = [ordered]@{}
        $queueIndex = 0
        foreach ($q in @($queueItems)) {
            if ($null -eq $q) { $queueIndex++; continue }
            $owner = [string](Get-OrchUsageSlotValue $q 'owner' '')
            $stateText = [string](Get-OrchUsageSlotValue $q 'state' '')
            $id = [string](Get-OrchUsageSlotValue $q 'id' '')
            $booking = [string](Get-OrchUsageSlotValue $q 'booking' '')
            $holder = [string](Get-OrchUsageSlotValue $q 'holder' '')
            $bookSeq = Get-OrchUsageSlotNumber -Value (Get-OrchUsageSlotValue $q 'bookSeq' $null) -Default -1
            $isHolding = ($stateText.Trim().ToLowerInvariant() -in @('holding', 'queue.go', 'go'))
            if ($isHolding -and [string]::IsNullOrWhiteSpace($holder)) { $holder = $owner }
            $entry = [ordered]@{
                id = $id; owner = $owner; booking = $booking; holder = $holder
                state = $stateText; isHolding = [bool]$isHolding
                bookSeq = [int]$bookSeq; queueIndex = $queueIndex
            }
            $match = Find-OrchUsageSlotChat $owner $nameMap $titleMap $slugMap
            if ($match -ge 0) {
                $row = $chatRows[$match]
                $row['entries'] = @($row['entries']) + ,$entry
                $chatRows[$match] = $row
            } else {
                $display = $owner.Trim()
                if ([string]::IsNullOrWhiteSpace($display)) { $display = $id }
                if ([string]::IsNullOrWhiteSpace($display)) { $display = 'unknown' }
                $dedupe = Get-OrchUsageSlotSlug $display
                if ([string]::IsNullOrWhiteSpace($dedupe)) { $dedupe = $display.ToLowerInvariant() }
                if (-not $unmatched.Contains($dedupe)) {
                    $unmatched[$dedupe] = [ordered]@{
                        kind = 'unmatched'; name = $display; title = $display; entries = @()
                        inputIndex = ($chatRows.Count + $queueIndex); nameSlug = (Get-OrchUsageSlotSlug $display)
                        titleSlug = (Get-OrchUsageSlotSlug $display); isHolder = $false; state = 'idle'
                        bookingId = ''; booking = ''; holder = ''; bookSeq = 0; sortSeq = -1
                        sortInput = ($chatRows.Count + $queueIndex)
                    }
                }
                $u = $unmatched[$dedupe]
                $u['entries'] = @($u['entries']) + ,$entry
                $unmatched[$dedupe] = $u
            }
            $queueIndex++
        }

        $all = @()
        foreach ($r in @($chatRows)) { $all += ,$r }
        foreach ($k in @($unmatched.Keys)) { $all += ,$unmatched[$k] }

        $holderRow = $null
        $editorOwner = ''
        $editorId = ''
        $editorBooking = ''
        if ($null -ne $EditorHolder) {
            $editorOwner = [string](Get-OrchUsageSlotValue $EditorHolder 'owner' '')
            $editorId = [string](Get-OrchUsageSlotValue $EditorHolder 'id' '')
            $editorBooking = [string](Get-OrchUsageSlotValue $EditorHolder 'booking' '')
            if ([string]::IsNullOrWhiteSpace($editorOwner) -and -not [string]::IsNullOrWhiteSpace($editorId)) {
                foreach ($q in @($queueItems)) {
                    if ([string](Get-OrchUsageSlotValue $q 'id' '') -eq $editorId) {
                        $editorOwner = [string](Get-OrchUsageSlotValue $q 'owner' '')
                        break
                    }
                }
            }
            $match = Find-OrchUsageSlotChat $editorOwner $nameMap $titleMap $slugMap
            if ($match -ge 0) {
                $holderRow = $chatRows[$match]
            } else {
                $slug = Get-OrchUsageSlotSlug $editorOwner
                foreach ($r in @($all)) {
                    if ([string]$r['kind'] -ne 'unmatched') { continue }
                    if ($slug -and ($r['nameSlug'] -eq $slug -or $r['titleSlug'] -eq $slug)) { $holderRow = $r; break }
                }
            }
        }
        if ($null -eq $holderRow) {
            $bestSeq = [int]::MaxValue
            $bestIndex = [int]::MaxValue
            foreach ($r in @($all)) {
                foreach ($e in @($r['entries'])) {
                    if (-not [bool]$e['isHolding']) { continue }
                    $seq = [int]$e['bookSeq']
                    if ($seq -lt 0) { $seq = [int]::MaxValue }
                    $qi = [int]$e['queueIndex']
                    if ($seq -lt $bestSeq -or ($seq -eq $bestSeq -and $qi -lt $bestIndex)) {
                        $bestSeq = $seq; $bestIndex = $qi; $holderRow = $r
                    }
                }
            }
        }
        if ($null -eq $holderRow -and $null -ne $EditorHolder -and
            (-not [string]::IsNullOrWhiteSpace($editorOwner) -or -not [string]::IsNullOrWhiteSpace($editorId))) {
            $display = $editorOwner.Trim()
            if ([string]::IsNullOrWhiteSpace($display)) { $display = $editorId }
            $holderRow = [ordered]@{
                kind = 'editor'; name = $display; title = $display; entries = @()
                inputIndex = -1; nameSlug = (Get-OrchUsageSlotSlug $display); titleSlug = (Get-OrchUsageSlotSlug $display)
                isHolder = $true; state = 'holding a slot'; bookingId = ''; booking = ''; holder = ''
                bookSeq = 0; sortSeq = -1; sortInput = -1
            }
            $all = @($holderRow) + @($all)
        }
        if ($null -ne $holderRow) { $holderRow['isHolder'] = $true }

        foreach ($r in @($all)) {
            $entries = @($r['entries'])
            $hasHolding = $false
            $chosen = $null
            $sorted = @($entries | Sort-Object @{ Expression = { $s = [int]$_['bookSeq']; if ($s -lt 0) { [int]::MaxValue } else { $s } } },
                @{ Expression = { [int]$_['queueIndex'] } })
            foreach ($e in $sorted) {
                if ([bool]$e['isHolding']) {
                    $hasHolding = $true
                    if ($null -eq $chosen) { $chosen = $e }
                }
            }
            if ($null -eq $chosen -and $sorted.Count -gt 0) { $chosen = $sorted[0] }
            if ($null -ne $chosen) {
                $seq = [int]$chosen['bookSeq']
                $r['bookingId'] = [string]$chosen['id']
                $r['booking'] = [string]$chosen['booking']
                $r['holder'] = [string]$chosen['holder']
                $r['bookSeq'] = $(if ($seq -ge 0) { $seq } else { 0 })
                $r['sortSeq'] = $seq
            }
            if ([bool]$r['isHolder'] -or $hasHolding) {
                $r['state'] = 'holding a slot'
            } elseif ($entries.Count -gt 0) {
                $slugs = @($r['nameSlug'], $r['titleSlug']) | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) } | Select-Object -Unique
                if (Test-OrchUsageSlotHold $holdNames $slugs) { $r['state'] = 'queued behind a hold' }
                else { $r['state'] = 'booked' }
            } else {
                $r['state'] = 'idle'
            }
        }

        if ($null -ne $holderRow) {
            if (-not [string]::IsNullOrWhiteSpace($editorBooking)) { $holderRow['booking'] = $editorBooking }
            if (-not [string]::IsNullOrWhiteSpace($editorId)) { $holderRow['bookingId'] = $editorId }
            if (-not [string]::IsNullOrWhiteSpace($editorOwner)) { $holderRow['holder'] = $editorOwner }
            if ([string]::IsNullOrWhiteSpace([string]$holderRow['holder'])) {
                $fallback = [string]$holderRow['name']
                if ([string]::IsNullOrWhiteSpace($fallback)) { $fallback = [string]$holderRow['title'] }
                $holderRow['holder'] = $fallback
            }
        }

        $queueRows = @()
        $idleRows = @()
        foreach ($r in @($all)) {
            if ($null -ne $holderRow -and [object]::ReferenceEquals($r, $holderRow)) { continue }
            if ([string]$r['state'] -eq 'idle') { $idleRows += ,$r }
            else { $queueRows += ,$r }
        }
        $queueRows = @($queueRows | Sort-Object @{ Expression = { $s = [int]$_['sortSeq']; if ($s -lt 0) { [int]::MaxValue } else { $s } } },
            @{ Expression = { [int]$_['sortInput'] } })
        $idleRows = @($idleRows | Sort-Object @{ Expression = { ([string]$_['title']).ToLowerInvariant() } },
            @{ Expression = { ([string]$_['name']).ToLowerInvariant() } })

        $ordered = @()
        if ($null -ne $holderRow) { $ordered += ,$holderRow }
        foreach ($r in @($queueRows)) { $ordered += ,$r }
        foreach ($r in @($idleRows)) { $ordered += ,$r }

        $outRows = @()
        $rank = 0
        foreach ($r in @($ordered)) {
            $rank++
            $name = [string]$r['name']
            $title = [string]$r['title']
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            if ([string]::IsNullOrWhiteSpace($name)) { $name = $title }
            if ([string]::IsNullOrWhiteSpace($name)) { $name = '(untitled chat)' }
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            $outRows += ,([pscustomobject][ordered]@{
                name = $name; title = $title; state = [string]$r['state']
                bookingId = [string]$r['bookingId']; booking = [string]$r['booking']
                holder = [string]$r['holder']; bookSeq = [int]$r['bookSeq']; rank = [int]$rank
            })
        }
        $result.rows = @($outRows)
        $result.count = [int]@($outRows | Where-Object { [string]$_.state -ne 'idle' }).Count
    } catch {
        $result.rows = @()
        $result.count = 0
        $result.error = [string]$_.Exception.Message
    }
    return $result
}

function Get-OrchUsageSlotsTabLabel {
    param($Slots)
    if ($null -eq $Slots) { return 'Slots' }
    $nested = Get-OrchUsageSlotValue $Slots 'slots' $null
    if ($null -ne $nested) { $Slots = $nested }
    $errorText = [string](Get-OrchUsageSlotValue $Slots 'error' '')
    if (-not [string]::IsNullOrWhiteSpace($errorText)) { return 'Slots' }
    $raw = Get-OrchUsageSlotValue $Slots 'count' $null
    if ($null -eq $raw) { return 'Slots' }
    $n = 0
    if (-not [int]::TryParse([string]$raw, [ref]$n) -or $n -lt 0) { return 'Slots' }
    return ('Slots (' + [string]$n + ')')
}

function Get-OrchUsageSlotsHtml {
    param($Slots)
    $data = $Slots
    if ($null -ne $Slots) {
        $nested = Get-OrchUsageSlotValue $Slots 'slots' $null
        if ($null -ne $nested) {
            $data = $nested
        } elseif (-not (Test-OrchUsageSlotField $Slots 'rows') -and -not (Test-OrchUsageSlotField $Slots 'error')) {
            $chats = Get-OrchUsageSlotValue $Slots 'chats' $null
            $orch = Get-OrchUsageSlotValue $Slots 'orch' $null
            if ($null -ne $chats -or $null -ne $orch) {
                $holds = Get-OrchUsageSlotValue $Slots 'holds' $null
                $editorHolder = Get-OrchUsageSlotValue $Slots 'editorHolder' $null
                if ($null -eq $editorHolder) {
                    $editor = Get-OrchUsageSlotValue $Slots 'editor' $null
                    if ($null -ne $editor) { $editorHolder = Get-OrchUsageSlotValue $editor 'holder' $null }
                }
                $root = [string](Get-OrchUsageSlotValue $Slots 'root' '')
                if ([string]::IsNullOrWhiteSpace($root)) { $root = [string](Get-OrchUsageSlotValue $Slots 'stateRoot' '') }
                if ([string]::IsNullOrWhiteSpace($root)) {
                    $chatData = Get-OrchUsageSlotValue $Slots 'chat' $null
                    if ($null -ne $chatData) { $root = [string](Get-OrchUsageSlotValue $chatData 'root' '') }
                }
                $data = Get-OrchUsageSlots -Root $root -Chats $chats -Queue $orch -Holds $holds -EditorHolder $editorHolder
            }
        }
    }

    $errorText = [string](Get-OrchUsageSlotValue $data 'error' '')
    $rows = @(Get-OrchUsageSlotValue $data 'rows' @())
    $html = '<section class="panel" id="panel-slots" role="tabpanel" aria-labelledby="tab-slots" hidden><div class="stack">'
    $html += '<section class="card" id="slots-card"><div class="card-head"><span>Slot queue · holder first, then queue order</span>'
    $html += '<span class="slots-head-actions"><span id="slots-action-status" class="slots-action-status" aria-live="polite"></span>'
    $html += '<button type="button" class="btn" id="slots-clear-old-btn" title="Cancel queued bookings older than 24 hours">Clear old (&gt;24h)</button>'
    $html += '<button type="button" class="btn secondary" id="slots-clear-all-btn" title="Cancel all queued non-holding bookings">Clear all queued</button></span></div>'
    $html += '<div id="slots-list" class="slots-list">'
    if (-not [string]::IsNullOrWhiteSpace($errorText)) {
        $html += '<div class="chat-error" id="slots-unavailable" role="alert">slots unavailable: ' + (ConvertTo-OrchUsageSlotHtml $errorText) + '</div>'
    } elseif ($rows.Count -eq 0) {
        $html += '<div class="empty" id="slots-empty">No chats in this state root.</div>'
    } else {
        $position = 0
        foreach ($row in @($rows)) {
            $position++
            $state = [string](Get-OrchUsageSlotValue $row 'state' 'idle')
            $class = 'idle'
            $dot = 'idle'
            switch ($state) {
                'holding a slot' { $class = 'holding'; $dot = 'holding' }
                'booked' { $class = 'booked'; $dot = 'booked' }
                'queued behind a hold' { $class = 'queued'; $dot = 'queued' }
                default { $state = 'idle'; $class = 'idle'; $dot = 'idle' }
            }
            $name = [string](Get-OrchUsageSlotValue $row 'name' '')
            $title = [string](Get-OrchUsageSlotValue $row 'title' '')
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            if ([string]::IsNullOrWhiteSpace($name)) { $name = $title }
            if ([string]::IsNullOrWhiteSpace($name)) { $name = '(untitled chat)' }
            if ([string]::IsNullOrWhiteSpace($title)) { $title = $name }
            $rank = Get-OrchUsageSlotNumber -Value (Get-OrchUsageSlotValue $row 'rank' $position) -Default $position
            if ($rank -lt 1) { $rank = $position }
            $bookingId = [string](Get-OrchUsageSlotValue $row 'bookingId' '')
            $booking = [string](Get-OrchUsageSlotValue $row 'booking' '')
            $holder = [string](Get-OrchUsageSlotValue $row 'holder' '')
            $metaParts = @()
            if (-not [string]::IsNullOrWhiteSpace($bookingId)) { $metaParts += ('booking ' + $bookingId) }
            if (-not [string]::IsNullOrWhiteSpace($booking)) { $metaParts += $booking }
            if (-not [string]::IsNullOrWhiteSpace($holder)) { $metaParts += ('holder ' + $holder) }
            if ($metaParts.Count -eq 0) {
                if ($state -eq 'idle') { $metaParts += 'no booking' } else { $metaParts += 'no booking record' }
            }
            $meta = $metaParts -join ' · '
            $html += '<div class="slots-row state-' + $class + '" data-slot-row="' + (ConvertTo-OrchUsageSlotHtml $name) +
                '" data-slot-state="' + (ConvertTo-OrchUsageSlotHtml $state) + '" data-slot-order="' + [string][int]$rank + '">'
            $html += '<span class="slots-rank">' + [string][int]$rank + '</span>'
            $html += '<span class="chat-dot ' + $dot + '" aria-hidden="true"></span>'
            $html += '<span class="slots-main"><span class="slots-title">' + (ConvertTo-OrchUsageSlotHtml $title) + '</span>'
            if ($name -ne $title) { $html += '<span class="slots-name">' + (ConvertTo-OrchUsageSlotHtml $name) + '</span>' }
            $html += '</span>'
            $html += '<span class="slots-row-end"><span class="slots-state">' + (ConvertTo-OrchUsageSlotHtml $state) + '</span>'
            if (-not [string]::IsNullOrWhiteSpace($bookingId) -and ($state -eq 'booked' -or $state -eq 'queued behind a hold')) {
                $html += '<button type="button" class="btn slots-cancel-btn" data-cancel-booking="' + (ConvertTo-OrchUsageSlotHtml $bookingId) + '" title="Cancel stale booking">Cancel</button>'
            }
            $html += '</span>'
            $html += '<span class="slots-meta">' + (ConvertTo-OrchUsageSlotHtml $meta) + '</span>'
            $html += '</div>'
        }
    }
    $html += '</div></section></div></section>'
    return $html
}
