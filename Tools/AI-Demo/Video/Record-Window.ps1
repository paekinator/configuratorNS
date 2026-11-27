[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$OutputPath,
    [string]$WindowTitle = 'configurator',
    [ValidateSet('Window', 'Desktop')][string]$CaptureMode = 'Window',
    [int]$CropX = -1,
    [int]$CropY = -1,
    [int]$CropWidth = -1,
    [int]$CropHeight = -1,
    [ValidateSet(30, 60)][int]$FrameRate = 30,
    [ValidateRange(1, 900)][int]$MaximumSeconds = 300,
    [string]$FFmpegPath
)
$ErrorActionPreference = 'Stop'
$workspace = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '../../..')).Path
if (-not $FFmpegPath) {
    $candidates = @(Get-ChildItem -LiteralPath (Join-Path $workspace 'Logs/ai-demo/video-tools') -File -Filter ffmpeg.exe -Recurse)
    if ($candidates.Count -ne 1) { throw 'Supply -FFmpegPath; exactly one portable FFmpeg was not found.' }
    $FFmpegPath = $candidates[0].FullName
}
$FFmpegPath = (Resolve-Path -LiteralPath $FFmpegPath).Path
$OutputPath = [IO.Path]::GetFullPath($OutputPath)
if (Test-Path -LiteralPath $OutputPath) { throw 'Use a fresh output filename; recordings are never overwritten.' }
if ([IO.Path]::GetExtension($OutputPath) -ne '.mkv') { throw 'Capture to .mkv, then encode the reviewed edit to MP4.' }
$stopPath = $OutputPath + '.stop'
if (Test-Path -LiteralPath $stopPath) { throw 'A stop marker exists for this name. Use a fresh filename.' }
New-Item -ItemType Directory -Path (Split-Path -Parent $OutputPath) -Force | Out-Null
if ($CaptureMode -eq 'Desktop') {
    if ($CropX -lt 0 -or $CropY -lt 0 -or $CropWidth -lt 1 -or $CropHeight -lt 1) {
        throw 'Desktop mode requires an explicitly observed application rectangle: -CropX -CropY -CropWidth -CropHeight.'
    }
    $source = 'ddagrab=framerate=' + $FrameRate + ':video_size=' + $CropWidth + 'x' + $CropHeight + ':offset_x=' + $CropX + ':offset_y=' + $CropY + ':draw_mouse=1'
} else {
    if ($WindowTitle -notmatch '^[A-Za-z0-9 _.-]+$') { throw 'WindowTitle must contain only letters, digits, spaces, underscores, periods and hyphens.' }
    $source = 'gfxcapture=window_title=^' + [Regex]::Escape($WindowTitle) + '$:max_framerate=' + $FrameRate + ':capture_border=0:capture_cursor=1'
}
# Modern Windows Graphics Capture follows Unity's DirectX swapchain correctly.
# Legacy gdigrab title= can silently return a frozen GDI surface for this app.
$captureArguments = @('-hide_banner', '-loglevel', 'warning', '-n',
    '-f', 'lavfi', '-i', $source, '-vf', 'hwdownload,format=bgra',
    '-t', [string]$MaximumSeconds, '-an', '-c:v', 'libx264', '-preset', 'veryfast',
    '-crf', '14', '-pix_fmt', 'yuv420p', '-fps_mode', 'cfr',
    '-progress', ($OutputPath + '.progress.log'), '-nostats', $OutputPath)
if (@($captureArguments | Where-Object { $_.Contains('"') }).Count) { throw 'Capture arguments cannot contain double quotes.' }
$start = [Diagnostics.ProcessStartInfo]::new()
$start.FileName = $FFmpegPath
$start.Arguments = ($captureArguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WindowStyle = [Diagnostics.ProcessWindowStyle]::Hidden
$start.RedirectStandardInput = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$capture = [Diagnostics.Process]::new()
$capture.StartInfo = $start
if (-not $capture.Start()) { throw 'FFmpeg failed to start.' }
$started = [DateTime]::UtcNow
$stdout = $capture.StandardOutput.ReadToEndAsync()
$stderr = $capture.StandardError.ReadToEndAsync()
@{ startedUtc = $started.ToString('o'); processId = $capture.Id; outputPath = $OutputPath;
    stopPath = $stopPath; frameRate = $FrameRate; captureMode = $CaptureMode; source = $source } |
    ConvertTo-Json | Set-Content -LiteralPath ($OutputPath + '.session.json') -Encoding utf8
Write-Output "Recording started. Create this file to stop cleanly: $stopPath"
try {
    while (-not $capture.HasExited) {
        if (Test-Path -LiteralPath $stopPath) {
            $capture.StandardInput.WriteLine('q')
            $capture.StandardInput.Flush()
            $capture.WaitForExit()
            break
        }
        Start-Sleep -Milliseconds 250
    }
    $capture.WaitForExit()
    $stderr.Result | Set-Content -LiteralPath ($OutputPath + '.ffmpeg.log') -Encoding utf8
    $stdout.Result | Set-Content -LiteralPath ($OutputPath + '.stdout.log') -Encoding utf8
    if ($capture.ExitCode -ne 0) { throw "FFmpeg exited with code $($capture.ExitCode). Read $OutputPath.ffmpeg.log" }
    Write-Output "Capture completed: $OutputPath"
} finally {
    if (-not $capture.HasExited) {
        $capture.StandardInput.WriteLine('q')
        $capture.StandardInput.Flush()
        $capture.WaitForExit()
    }
    $capture.Dispose()
}
