[CmdletBinding()]
param(
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9_-]{0,95}$')]
    [string]$OutputName = ('AI-Demo-Windows-' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff')),
    [switch]$Development,
    [switch]$CheckOnly
)
$ErrorActionPreference = 'Stop'
$projectDirectory = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$trigger = Join-Path $projectDirectory 'Temp/ai-demo-build.request'
$report = Join-Path $projectDirectory 'Logs/ai-demo/windows-build-report.json'
$output = Join-Path $projectDirectory ('Builds/' + $OutputName)
if (Test-Path -LiteralPath $output) { throw 'Choose a new OutputName; the build does not overwrite previous output.' }
if (Test-Path -LiteralPath $trigger) { throw 'A build request is already queued. Let Unity consume it first.' }
Write-Output "Output: $output"
Write-Output "Report: $report"
Write-Output 'The open Unity editor will build after Play mode ends and compilation completes.'
Write-Output 'The saved ConfiguratorScene asset is used; unsaved open scene edits remain untouched and are excluded.'
if ($CheckOnly) { return }
if (-not (Test-Path -LiteralPath (Split-Path -Parent $trigger))) {
    throw 'Open this Unity project first; its Temp directory is unavailable.'
}
@{ outputName = $OutputName; development = [bool]$Development } |
    ConvertTo-Json | Set-Content -LiteralPath $trigger -Encoding utf8
Write-Output 'Build requested.'
