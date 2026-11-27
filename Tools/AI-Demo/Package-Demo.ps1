[CmdletBinding()]
param([Parameter(Mandatory = $true)][string]$BuildDirectory, [switch]$CheckOnly)
$ErrorActionPreference = 'Stop'
$projectDirectory = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../..')).Path
$buildRoot = [IO.Path]::GetFullPath((Join-Path $projectDirectory 'Builds')) + [IO.Path]::DirectorySeparatorChar
$BuildDirectory = (Resolve-Path -LiteralPath $BuildDirectory).Path
if (-not $BuildDirectory.StartsWith($buildRoot, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The package source must be a subdirectory of this workspace Builds directory.'
}
foreach ($required in @('configurator.exe', 'UnityPlayer.dll', 'configurator_Data', 'build-report.json')) {
    if (-not (Test-Path -LiteralPath (Join-Path $BuildDirectory $required))) { throw "Incomplete Unity build: missing $required" }
}
$archive = $BuildDirectory + '.zip'
if (Test-Path -LiteralPath $archive) { throw 'The ZIP already exists. Use a fresh build directory to create another package.' }
# Explicit runtime allowlist: never sweep the workspace or package a service
# config, provider key, database, project source, logs or Unity DoNotShip data.
$allowed = @('configurator.exe', 'configurator_Data', 'UnityPlayer.dll', 'UnityCrashHandler64.exe',
    'GameAssembly.dll', 'baselib.dll', 'MonoBleedingEdge', 'D3D12', 'DirectML.dll',
    'dstorage.dll', 'dstoragecore.dll', 'build-report.json',
    'Start-Player.cmd', 'README-AI-Demo.txt')
Write-Output "Player package: $archive"
Write-Output 'Includes only Unity runtime files and non-secret player instructions.'
if ($CheckOnly) { return }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Start-Player.cmd') -Destination (Join-Path $BuildDirectory 'Start-Player.cmd')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README-AI-Demo.txt') -Destination (Join-Path $BuildDirectory 'README-AI-Demo.txt')
$files = foreach ($name in $allowed) {
    $candidate = Join-Path $BuildDirectory $name
    if (Test-Path -LiteralPath $candidate) { Get-Item -LiteralPath $candidate }
}
$sensitive = foreach ($item in $files) {
    if (-not $item.PSIsContainer) { continue }
    Get-ChildItem -LiteralPath $item.FullName -File -Recurse |
        Where-Object { $_.Name -like '.env*' -or $_.Name -eq 'neospace-service.json' -or
            $_.Extension -in @('.sqlite', '.sqlite3', '.db', '.pem', '.key') }
}
if ($sensitive) { throw 'A credential/configuration/database-like file exists inside the runtime output. Remove it from the build before packaging.' }
Compress-Archive -LiteralPath @($files.FullName) -DestinationPath $archive
$hash = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -LiteralPath ($archive + '.sha256') -Value ($hash + '  ' + (Split-Path -Leaf $archive)) -Encoding ascii
Write-Output "SHA-256: $hash"
