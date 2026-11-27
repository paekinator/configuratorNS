[CmdletBinding()]
param([string]$PlayerPath, [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
$projectDirectory = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$backendDirectory = Join-Path $projectDirectory 'Backend'
$reportPath = Join-Path $projectDirectory 'Logs/ai-demo/windows-build-report.json'
if (-not $PlayerPath) {
    if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) { throw 'Build the demo first, or supply -PlayerPath.' }
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if ($report.status -ne 'succeeded') { throw 'The latest demo build did not succeed. Supply a previous successful -PlayerPath if needed.' }
    $PlayerPath = $report.playerPath
}
if (-not (Test-Path -LiteralPath $PlayerPath -PathType Leaf)) { throw 'The Windows demo executable was not found.' }
$PlayerPath = (Resolve-Path -LiteralPath $PlayerPath).Path
$node = (Get-Command node -ErrorAction Stop).Source
$nodeVersion = & $node --version
if ([int]($nodeVersion.TrimStart('v').Split('.')[0]) -lt 24) { throw 'Node.js 24 or newer is required for the workspace service.' }
if (-not (Test-Path -LiteralPath (Join-Path $backendDirectory 'server.mjs'))) { throw 'The workspace Backend/server.mjs is unavailable.' }
Write-Output "Player: $PlayerPath"
Write-Output 'Service: http://127.0.0.1:8787'
Write-Output 'The backend, database and credentials stay in the workspace.'
if ($CheckOnly) { return }

function Get-DemoHealth {
    try {
        $result = Invoke-RestMethod -Uri 'http://127.0.0.1:8787/health' -TimeoutSec 2
        if ($result.service -eq 'neospace-demo' -and $result.status -eq 'ok') { return $result }
    } catch { }
    return $null
}
$health = Get-DemoHealth
if (-not $health) {
    $logDirectory = Join-Path $projectDirectory 'Logs/ai-demo'
    New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $stdout = Join-Path $logDirectory "service-$stamp.out.log"
    $stderr = Join-Path $logDirectory "service-$stamp.err.log"
    $serverPath = Join-Path $backendDirectory 'server.mjs'
    if ($serverPath.Contains('"')) { throw 'The service path cannot contain a double quote.' }
    $priorHost = $env:HOST
    $priorPort = $env:PORT
    try {
        $env:HOST = '127.0.0.1'
        $env:PORT = '8787'
        $start = @{
            FilePath = $node; ArgumentList = ('"' + $serverPath + '"')
            WorkingDirectory = $backendDirectory; WindowStyle = 'Hidden'; PassThru = $true
            RedirectStandardOutput = $stdout; RedirectStandardError = $stderr
        }
        $service = Start-Process @start
    } finally {
        $env:HOST = $priorHost
        $env:PORT = $priorPort
    }
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        Start-Sleep -Milliseconds 500
        $health = Get-DemoHealth
        if ($health) { break }
        if ($service.HasExited) { throw "The local service exited. Read $stderr" }
    }
    if (-not $health) { throw "The local service did not become ready. Read $stderr" }
    Set-Content -LiteralPath (Join-Path $logDirectory 'service.pid') -Value $service.Id -Encoding ascii
}
if (-not $health.aiConfigured) { Write-Warning 'The service is running, but AI credentials are not configured. Local design sharing remains available.' }
# The player is the interactive app the user is launching; the background service stays hidden.
$player = Start-Process -FilePath $PlayerPath -WorkingDirectory (Split-Path -Parent $PlayerPath) -PassThru
Write-Output "Demo launched (process $($player.Id))."
