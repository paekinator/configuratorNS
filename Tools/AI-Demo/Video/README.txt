NEOSPACE demo recording tools

Portable FFmpeg is kept outside the distributed build and Git under:
Logs/ai-demo/video-tools/ffmpeg-9.0.2-essentials_build/bin/

Source: https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip
Gyan's Windows builds are linked by https://www.ffmpeg.org/download.html.
Archive SHA-256 was checked against the publisher's .sha256 file:
60f467265b1e312373dbcd92200c2618a74850f98d3d078e94296bb3fa2047ba

Start from the workspace root, after the desired configurator window is ready:

  ./Tools/AI-Demo/Video/Record-Window.ps1 -OutputPath './Logs/ai-demo/video/raw-take01.mkv' -MaximumSeconds 600

The helper captures only the named configurator window at native resolution
using modern Windows Graphics Capture (FFmpeg gfxcapture).
It creates a hidden FFmpeg process, uses 30fps H.264 CRF14, and never overwrites
an existing recording. No desktop capture is used by default. Close unrelated
overlapping windows and check any native file-dialog segment during review.

The .session.json records the UTC launch time, process ID and stop-file path.
The .progress.log provides live frame count, output time and dropped frames.
Wait until frames are advancing before starting the walkthrough.
To stop cleanly, create the exact .mkv.stop path shown in the console/session
record. FFmpeg receives q and finalizes the recording. The maximum duration
also stops it automatically. Keep the raw MKV as the recording master.

Do not use legacy gdigrab title= for this Unity app. A static probe appeared
correct, but longer captures proved that it returned a frozen GDI surface.
The original window-probe.mkv is diagnostic evidence only. Modern gfxcapture
reads the DirectX swapchain, with hwdownload converting frames for encoding.
Motion-test evidence: Logs/ai-demo/video-tools/gfx-motion.mkv.

Desktop fallback uses ddagrab and requires all four explicitly observed crop
arguments: -CropX -CropY -CropWidth -CropHeight. It never defaults to capturing
the entire screen. The application must stay foreground during such captures.

Editorial export suggestion: keep source pixels at 1:1 and pad a 1600x900
capture to 1920x1080 with 160px horizontal margins and y=80px. Use the bottom
100px for captions without covering controls. Keep all demonstrated operation
segments at 1x speed; identify cuts and authored sample content clearly.
FFmpeg includes drawtext, libass subtitles, libx264 and AMD h264_amf.

The recorder does not generate AI designs, modify the application, interact
with its controls, send API requests or capture system audio.

EDIT AND EXPORT

Render-Walkthrough.mjs creates a quiet NEOSPACE-styled 1920x1080,30fps MP4.
Source footage remains native1600x900 at x160/y80. Large chapter headings and
captions sit outside the software viewport. Intro/outro and optional comparison
cards are editorial stills. No audio, synthetic footage or speed-up is added.
The renderer uses the project's licensed DM Sans and Manrope source fonts.

Command (run --check first; this validates without rendering):

  node ./Tools/AI-Demo/Video/Render-Walkthrough.mjs --manifest EDIT.json --output ./Builds/Demo-Video-20261110 --check
  node ./Tools/AI-Demo/Video/Render-Walkthrough.mjs --manifest EDIT.json --output ./Builds/Demo-Video-20261110

Manifest shape:

{
  "outputName": "NEOSPACE-Demo-Walkthrough.mp4",
  "generationStatus": "authored-demo",
  "intro": {
    "title": "Build a room.\nKeep every part editable.",
    "subtitle": "A guided tour of the running NEOSPACE configurator.",
    "note": "Recorded software, edited between actions. Every operation plays at normal speed.\nThe bedroom is an authored sample; live AI generation is not demonstrated.",
    "durationSeconds": 7
  },
  "clips": [
    {
      "source": "raw-take01.mkv",
      "inSeconds": 4.0,
      "outSeconds": 15.0,
      "title": "Build the editable sample",
      "subtitle": "The authored bedroom assembles from existing frame parts, panels and accessories.",
      "label": "AUTHORED SAMPLE  /  1× SPEED"
    }
  ],
  "outro": {
    "title": "Ready for the next design.",
    "subtitle": "Editable parts. Flexible colour. Short codes.",
    "note": "Live AI generation and photo resemblance still require validation.",
    "durationSeconds": 7
  }
}

Source paths are absolute or relative to the manifest file. Each footage range
must be at least1second. Keep clip titles <=60characters and subtitles <=180.
intro/outro may be omitted to use truthful defaults. generationStatus defaults
to authored-demo; use live-ai-verified only with actual successful AI evidence.

Optional comparison object:
  "comparison": {
    "referenceImage": "reference.jpg",
    "viewportImage": "actual-software.png",
    "title": "Reference and actual software view",
    "leftLabel": "REFERENCE IMAGE",
    "rightLabel": "ACTUAL SOFTWARE VIEW",
    "note": "State exactly how this software result was produced; do not imply a live AI result for an authored example.",
    "durationSeconds": 7
  }

The exporter adds MP4 chapter metadata and writes .edit.json plus
.render-proof.json alongside the video. The proof records source file hashes,
trim ranges, normal1x speed, output duration/dimensions, chapters and SHA-256.
Intermediate segments, safe text files and fonts remain in a .render-* folder
under the output directory for inspection. Existing MP4 files are not replaced.
