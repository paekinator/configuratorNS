# Build and launch the local AI demo

The Unity player and the local service are separate. The service reads the workspace configuration and retains its SQLite database and usage ledger in the workspace. No service credential or database is copied into the Windows player package.

Validation status: authored demos and live prompt, image and follow-up responses have passed real Unity construction checks. The tested bedroom photo's main furniture arrangement and palette are reproduced within the modular catalogue's limits. See `VALIDATION.txt` for the tested builds, evidence and current limitations.

With this project already open in Unity, queue a Windows build from PowerShell:

    ./Tools/AI-Demo/Request-Build.ps1 -CheckOnly
    ./Tools/AI-Demo/Request-Build.ps1

The editor consumes Temp/ai-demo-build.request when it is out of Play mode and has finished compiling. It does not end Play mode automatically. Progress and the executable path are written to Logs/ai-demo/windows-build-report.json.

The build uses a temporary copy of the saved Assets/Scenes/ConfiguratorScene.unity file. The open scene is never saved or replaced: unsaved scene edits are excluded from the build and remain in the editor. Scripts and other saved assets use their current workspace versions. Build output is a fresh Builds/AI-Demo-Windows-... directory; an existing directory is never overwritten.

After the report says succeeded:

    ./Tools/AI-Demo/Start-Demo.ps1 -CheckOnly
    ./Tools/AI-Demo/Start-Demo.ps1

The launcher requires Node.js 24 or newer, reuses a healthy local service on port 8787 or starts Backend/server.mjs hidden, then opens the Windows player. It leaves the service running so short-code sharing keeps working. New service logs and its process ID are stored under Logs/ai-demo; no secrets are printed. The service itself controls API access and the persistent spending cap described in Backend/README.md.

Create a player-only ZIP using the directory from the report:

    ./Tools/AI-Demo/Package-Demo.ps1 -BuildDirectory './Builds/AI-Demo-Windows-YYYYMMDD-HHMMSS-fff' -CheckOnly
    ./Tools/AI-Demo/Package-Demo.ps1 -BuildDirectory './Builds/AI-Demo-Windows-YYYYMMDD-HHMMSS-fff'

Packaging uses an explicit Unity runtime allowlist and writes a SHA-256 file. It excludes Backend, credentials, service configuration, SQLite files, logs, project sources and Unity debugging folders. Start-Player.cmd in the ZIP starts only the player; another computer needs a separately configured service for AI and short shared IDs. Full configuration codes work without that service.

For direct orchestration, the exact request body is:

    {"outputName":"AI-Demo-Windows-review","development":false}

Write it to Temp/ai-demo-build.request only when a build is intended. The outputName is limited to letters, digits, hyphens and underscores. A queued request waits through script compilation and Play mode.
