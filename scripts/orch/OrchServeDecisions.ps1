# OrchServeDecisions.ps1 - the local decisions page. A typed answer, not a button, is the consent.
# Windows PowerShell 5.1 only. The page carries the same token and loopback checks as the dashboard.
. (Join-Path $PSScriptRoot 'OrchUsagePageLogo.ps1')

function ConvertTo-OrchHtmlText {
    param([string] $Text)
    return [System.Net.WebUtility]::HtmlEncode([string]$Text)
}

function Get-OrchServeDecisionsHtml {
    param([string] $Root, [string] $Token, [int] $Port)
    $read = Get-OrchReadState $Root
    $open = @($read.State.decisions | Where-Object { [string]$_.state -eq 'open' })
    $rows = New-Object System.Text.StringBuilder
    foreach ($d in @($open)) {
        $id = ConvertTo-OrchHtmlText ([string]$d.id)
        $question = ConvertTo-OrchHtmlText ([string]$d.question)
        $options = ''
        if (Test-OrchProp $d 'options') {
            $opts = @($d.options | ForEach-Object { [string]$_ } | Where-Object { $_ })
            if ($opts.Count -gt 0) { $options = '<div class="opts">options: ' + (ConvertTo-OrchHtmlText ($opts -join ' | ')) + '</div>' }
        }
        [void]$rows.AppendLine("<li class=`"decision`"><button type=`"button`" class=`"pick`" data-id=`"$id`">select</button><div><strong>$id</strong><div>$question</div>$options<div class=`"chosen`"></div></div></li>")
    }
    if ($open.Count -eq 0) { [void]$rows.AppendLine('<li class="empty">(no open decisions)</li>') }
    $cfg = 'window.__ORCH_CTRL__={"token":"' + $Token + '","port":' + $Port + '};'
    $icon = Get-OrchUsageLogoDataUri 'orch-icon-64'
    $iconLink = ''
    if ($icon) { $iconLink = '<link rel="icon" type="image/png" href="' + $icon + '">' }
    $html = @"
<!DOCTYPE html>
<html><head><meta charset="utf-8"><title>ORCH decisions</title>
$iconLink
<style>
body{font-family:Segoe UI,Arial,sans-serif;background:#10151f;color:#e8eef7;margin:0;padding:24px}
h1{font-size:20px;margin:0 0 4px}p.note{color:#9fb0c6;margin:0 0 18px}
ul{list-style:none;padding:0}li.decision{display:flex;gap:12px;background:#172030;border:1px solid #2b3a52;border-radius:8px;padding:12px;margin:0 0 10px}
li.empty{color:#9fb0c6}.pick{background:#2b6cb0;color:#fff;border:0;border-radius:6px;padding:8px 10px;height:36px;cursor:pointer}
.chosen{color:#7fd18b;font-size:12px}.opts{color:#9fb0c6;font-size:13px;margin-top:4px}
textarea{width:100%;height:110px;background:#0b1018;color:#e8eef7;border:1px solid #2b3a52;border-radius:8px;padding:10px;font:14px Consolas,monospace}
.row{margin:12px 0;display:flex;gap:10px;align-items:center}
.send{background:#2f855a;color:#fff;border:0;border-radius:6px;padding:10px 16px;cursor:pointer}
#status{color:#f6ad55;min-height:20px}
</style></head><body>
<h1>User decisions</h1>
<p class="note">Select a decision, type your own words, then send. A button alone never answers.</p>
<ul id="decisions">
$($rows.ToString())
</ul>
<textarea id="words" placeholder="Type the user's words exactly..."></textarea>
<div class="row"><button type="button" class="send" id="send">Send typed words</button><span id="status"></span></div>
<script>
$cfg
var selected = '';
var statusBox = document.getElementById('status');
document.querySelectorAll('button.pick').forEach(function (b) {
  b.addEventListener('click', function () {
    selected = b.getAttribute('data-id');
    document.querySelectorAll('.chosen').forEach(function (c) { c.textContent = ''; });
    b.parentElement.querySelector('.chosen').textContent = 'selected';
    statusBox.textContent = 'Selected ' + selected + '. Type your words.';
  });
});
document.getElementById('send').addEventListener('click', async function () {
  var words = document.getElementById('words').value;
  if (!selected) { statusBox.textContent = 'Select a decision first.'; return; }
  if (!words.trim()) { statusBox.textContent = 'Typed words are required; a button cannot answer.'; return; }
  try {
    var r = await fetch('/api/action', {
      method: 'POST',
      headers: {'Content-Type': 'application/json', 'X-Orch-Token': window.__ORCH_CTRL__.token},
      body: JSON.stringify({action: 'decide-answer', id: selected, words: words})
    });
    var body = await r.json();
    if (!r.ok || !body.ok) { statusBox.textContent = 'Refused: ' + (body.error || r.status); return; }
    statusBox.textContent = 'Answered ' + selected + ' with user.say seq=' + body.userSeq;
    setTimeout(function () { location.reload(); }, 700);
  } catch (e) { statusBox.textContent = 'Request failed: ' + e; }
});
</script>
</body></html>
"@
    return $html
}
