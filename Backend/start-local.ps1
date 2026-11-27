[CmdletBinding()]
param([int]$Port = 8787)
$ErrorActionPreference = 'Stop'
$node = (Get-Command node -ErrorAction Stop).Source
$version = & $node --version
if ([int]($version.TrimStart('v').Split('.')[0]) -lt 24) { throw 'Install Node.js 24 or newer to run the local demo service.' }
$env:HOST = '127.0.0.1'
$env:PORT = $Port.ToString()
& $node (Join-Path $PSScriptRoot 'server.mjs')
exit $LASTEXITCODE
