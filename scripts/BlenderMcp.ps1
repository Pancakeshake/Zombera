<#
.SYNOPSIS
    Sends one command to the BlenderMCP addon and prints its JSON response.

.DESCRIPTION
    The addon (scripts/addons/blender_mcp.py, class BlenderMCPServer) listens on
    localhost:9876. Protocol, read from the source rather than guessed:

      * Request is a SINGLE raw JSON object {"type": "...", "params": {...}}.
        There is no length prefix and no newline framing - the server appends every
        recv() into a buffer and calls json.loads on the whole thing, so one write is
        one command.
      * The command is handed to a queue drained by a timer on Blender's MAIN thread,
        so it only runs while Blender is up with a GUI. `blender --background` refuses
        to start the server at all ("commands would never execute").
      * Responses are raw JSON too, and can be large (a viewport screenshot), so we
        read until the accumulated text parses instead of assuming one packet.

    Requires Blender running with a GUI and the addon's server started.

.NOTES
    Python source is read with [IO.File]::ReadAllText, NOT Get-Content -Raw.
    Measured: Get-Content -Raw hands back a string carrying the provider's note
    properties (PSPath/PSDrive/...), and PowerShell 5.1's ConvertTo-Json then
    serializes it as {"value": "..."} instead of a bare string. The addon receives a
    dict where it expects code and dies with
    "exec() arg 1 must be a string, bytes or code object".

.EXAMPLE
    powershell -File scripts\BlenderMcp.ps1 -Command ping

.EXAMPLE
    powershell -File scripts\BlenderMcp.ps1 -Code "import bpy; print(len(bpy.data.objects))"

.EXAMPLE
    powershell -File scripts\BlenderMcp.ps1 -CodeFile artifacts\uma-export\inspect.py
#>
param(
    [string]$Command = 'execute_code',
    [string]$Code,
    [string]$CodeFile,
    [string]$ParamsJson,
    [int]$Port = 9876,
    [int]$TimeoutMs = 600000
)

$ErrorActionPreference = 'Stop'

# ---------------------------------------------------------------- build the request
if ($ParamsJson) {
    $paramsJsonText = $ParamsJson
}
elseif ($CodeFile) {
    if (-not (Test-Path $CodeFile)) { throw "code file not found: $CodeFile" }
    $resolved = (Resolve-Path $CodeFile).Path
    $paramsJsonText = @{ code = [System.IO.File]::ReadAllText($resolved) } |
        ConvertTo-Json -Compress -Depth 5
}
elseif ($PSBoundParameters.ContainsKey('Code')) {
    $paramsJsonText = @{ code = [string]$Code } | ConvertTo-Json -Compress -Depth 5
}
else {
    $paramsJsonText = '{}'
}

$payload = '{"type":"' + $Command + '","params":' + $paramsJsonText + '}'
$payloadBytes = [System.Text.Encoding]::UTF8.GetBytes($payload)

# ---------------------------------------------------------------- send
$client = New-Object System.Net.Sockets.TcpClient
try {
    $client.Connect('127.0.0.1', $Port)
}
catch {
    throw "Cannot reach the BlenderMCP server on 127.0.0.1:$Port. Is Blender open with a GUI and the BlenderMCP server started? ($($_.Exception.Message))"
}

$stream = $client.GetStream()
$stream.ReadTimeout = $TimeoutMs
$stream.WriteTimeout = $TimeoutMs
$stream.Write($payloadBytes, 0, $payloadBytes.Length)
$stream.Flush()

# ---------------------------------------------------------------- read until it parses
$builder = New-Object System.Text.StringBuilder
$chunk = New-Object byte[] 65536
$deadline = (Get-Date).AddMilliseconds($TimeoutMs)
$idle = 0
$text = ''

while ((Get-Date) -lt $deadline) {
    if ($client.Available -gt 0) {
        $read = $stream.Read($chunk, 0, $chunk.Length)
        if ($read -le 0) { break }
        [void]$builder.Append([System.Text.Encoding]::UTF8.GetString($chunk, 0, $read))
        $idle = 0
        $text = $builder.ToString()
        try { $null = $text | ConvertFrom-Json; break } catch { }
        continue
    }

    Start-Sleep -Milliseconds 100
    $idle++

    # ~3 s of silence with a complete-looking object: stop rather than burn the deadline.
    if ($idle -gt 30) {
        $text = $builder.ToString()
        break
    }
}

$client.Close()

if ([string]::IsNullOrWhiteSpace($text)) {
    throw "No response from BlenderMCP within $TimeoutMs ms (command '$Command')."
}

$text
