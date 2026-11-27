NEOSPACE AI design demo - Windows player

Extract the complete ZIP into one folder, then open Start-Player.cmd or configurator.exe.
Keep configurator_Data and the Unity runtime files beside the executable.

Click AI design at the top left. Sample bedroom loads an authored, editable
preview without API credit. Attach image accepts JPG/PNG files. Generate sends
the reference and prompt to the service; follow-up messages refine the design.
Live prompt, image and follow-up responses have been tested with real Unity
builds. The tested bedroom photo's layout and main colours are reproduced
using modular parts; shapes, upholstery, bedding and room details are approximate.
Share design gives a short ID or the full backup code. Save as reference adds
the current design and its thumbnail to the local example library.

AI design connects to the separate local service at http://127.0.0.1:8787.
On the development PC, Tools/AI-Demo/Start-Demo.ps1 starts or reuses that
workspace service and opens this player. This ZIP intentionally contains no
backend, provider credential, service access token, saved-design database or
usage ledger. The player can still edit and use full configuration codes
without an AI service.

For another computer, the application owner must supply an accessible service
separately. The owner can place a neospace-service.json beside configurator.exe:
{"serviceUrl":"https://YOUR-SERVICE-HOST","accessToken":"YOUR-DEMO-ACCESS-TOKEN"}
An access token is an application credential, never an OpenAI API key.
Do not redistribute a private service token in a public package.

Short shared design IDs resolve through the configured service and its database.
The longer NS1-/NSS1- configuration codes remain self-contained.

Generated structures use the existing part catalogue and connection checks.
Requested sizes may adapt to available dimensions, and custom-size panel
openings are reported. A geometry-valid design is not a structural load test.
