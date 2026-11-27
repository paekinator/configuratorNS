import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

// Edits actual captured footage only. All software clips retain normal speed.
// Intro/outro/comparison cards are explicitly editorial, with no generated video.
const workspace = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const argv = process.argv.slice(2);
const flag = name => { const i = argv.indexOf(name); return i < 0 ? undefined : argv[i + 1]; };
const manifestFile = flag('--manifest');
if (!manifestFile) throw new Error('Usage: node Render-Walkthrough.mjs --manifest EDIT.json [--output DIRECTORY] [--ffmpeg EXE] [--check]');
const manifestPath = path.resolve(manifestFile);
const manifestDirectory = path.dirname(manifestPath);
const edit = JSON.parse(fs.readFileSync(manifestPath, 'utf8').replace(/^\uFEFF/, ''));
const outputDirectory = path.resolve(flag('--output') || edit.outputDirectory || path.join(workspace, 'Builds/Demo-Video-20261110'));
const outputName = edit.outputName || 'NEOSPACE-Demo-Walkthrough.mp4';
if (!/^[A-Za-z0-9][A-Za-z0-9_.-]*\.mp4$/i.test(outputName)) throw new Error('outputName must be a simple MP4 filename.');
const outputPath = path.join(outputDirectory, outputName);
const ffmpeg = path.resolve(flag('--ffmpeg') || path.join(workspace, 'Logs/ai-demo/video-tools/ffmpeg-9.0.2-essentials_build/bin/ffmpeg.exe'));
const ffprobe = path.join(path.dirname(ffmpeg), 'ffprobe.exe');
for (const file of [ffmpeg, ffprobe]) if (!fs.existsSync(file)) throw new Error(`Missing tool: ${file}`);
if (fs.existsSync(outputPath)) throw new Error(`Output exists; choose a new name: ${outputPath}`);
const resolveAsset = value => path.isAbsolute(value) ? value : path.resolve(manifestDirectory, value);
const finite = (value, name) => { if (!Number.isFinite(value)) throw new Error(`${name} must be a finite number.`); return value; };
const text = (value, name, max = 180) => {
  if (typeof value !== 'string' || !value.trim() || value.length > max) throw new Error(`${name} must be 1-${max} characters.`);
  return value.trim();
};
function probe(file) {
  const result = spawnSync(ffprobe, ['-v', 'error', '-show_entries', 'stream=codec_type,codec_name,width,height,avg_frame_rate,r_frame_rate,nb_frames:format=duration,size', '-of', 'json', file], { encoding: 'utf8', windowsHide: true });
  if (result.status !== 0) throw new Error(`ffprobe failed: ${file}\n${result.stderr}`);
  return JSON.parse(result.stdout);
}
function wrap(value, width, maximumLines = 2) {
  const output = [];
  for (const paragraph of value.split('\n')) {
    let current = '';
    for (const word of paragraph.split(/\s+/).filter(Boolean)) {
      if (current && (current + ' ' + word).length > width) { output.push(current); current = word; }
      else current += (current ? ' ' : '') + word;
    }
    output.push(current);
  }
  if (output.length > maximumLines) throw new Error(`Text needs more than ${maximumLines} lines: ${value}`);
  return output.join('\n');
}
const FPS = 30;
const palette = { paper: '0xF7F6F2', ink: '0x292D2A', muted: '0x68716A', sage: '0x7F998A', rule: '0xD8DDD7', white: '0xFFFFFF' };
const liveVerified = edit.generationStatus === 'live-ai-verified';
if (edit.generationStatus && !['authored-demo', 'live-ai-verified'].includes(edit.generationStatus)) throw new Error('Unknown generationStatus.');
if (!Array.isArray(edit.clips) || !edit.clips.length) throw new Error('At least one real captured clip is required.');
const clips = edit.clips.map((clip, index) => {
  const source = resolveAsset(text(clip.source, `clips[${index}].source`, 2048));
  const info = probe(source);
  const stream = info.streams.find(stream => stream.codec_type === 'video');
  if (!stream || stream.width !== 1600 || stream.height !== 900) throw new Error(`Clip ${index + 1}: expected native1600x900 capture, received ${stream?.width}x${stream?.height}.`);
  const start = finite(clip.inSeconds, `clips[${index}].inSeconds`);
  const end = finite(clip.outSeconds, `clips[${index}].outSeconds`);
  if (start < 0 || end <= start || end > Number(info.format.duration) + 1 / FPS) throw new Error(`Invalid trim range for clip ${index + 1}.`);
  const frames = Math.round((end - start) * FPS);
  if (frames < FPS) throw new Error('Use at least one second per software clip.');
  return { kind: 'footage', source, start, end, frames, duration: frames / FPS,
    title: text(clip.title, 'clip title', 60), subtitle: wrap(text(clip.subtitle, 'clip subtitle'), 98, 2),
    label: text(clip.label || 'SOFTWARE CAPTURE  /  1× SPEED', 'clip label', 44), sourceProbe: info, speedMultiplier: 1 };
});
function card(kind, configured, defaults) {
  const item = { ...defaults, ...(configured || {}) };
  const duration = finite(item.durationSeconds, `${kind}.durationSeconds`);
  if (duration < 2 || duration > 20) throw new Error('Editorial cards must last 2-20 seconds.');
  return { kind, frames: Math.round(duration * FPS), duration: Math.round(duration * FPS) / FPS,
    title: wrap(text(item.title, `${kind}.title`, 90), 36, 2),
    subtitle: wrap(text(item.subtitle, `${kind}.subtitle`, 200), 80, 3),
    note: wrap(text(item.note, `${kind}.note`, 260), 104, 3),
    tag: text(item.tag || (kind === 'intro' ? 'PRODUCT WALKTHROUGH' : 'NEXT STEPS'), `${kind}.tag`, 50) };
}
const segments = [card('intro', edit.intro, {
  title: 'Build a room.\nKeep every part editable.',
  subtitle: 'The NEOSPACE configurator — a guided software demonstration.',
  note: 'Recorded software, edited between actions. Every operation plays at normal speed.' + (liveVerified ? '' : '\nThe bedroom is an authored sample. Live AI generation is not demonstrated.'),
  durationSeconds: 7,
}), ...clips];
if (edit.comparison) {
  const comparison = edit.comparison;
  const duration = finite(comparison.durationSeconds ?? 7, 'comparison.durationSeconds');
  if (duration < 3 || duration > 20) throw new Error('Comparison duration must be3-20seconds.');
  const referenceImage = resolveAsset(text(comparison.referenceImage, 'comparison.referenceImage', 2048));
  const viewportImage = resolveAsset(text(comparison.viewportImage, 'comparison.viewportImage', 2048));
  for (const file of [referenceImage, viewportImage]) probe(file);
  segments.push({ kind: 'comparison', frames: Math.round(duration * FPS), duration: Math.round(duration * FPS) / FPS,
    referenceImage, viewportImage, title: text(comparison.title || 'Reference and actual software view', 'comparison.title', 70),
    note: wrap(text(comparison.note, 'comparison.note', 240), 108, 3),
    leftLabel: text(comparison.leftLabel || 'REFERENCE IMAGE', 'comparison.leftLabel', 45),
    rightLabel: text(comparison.rightLabel || 'ACTUAL SOFTWARE VIEW', 'comparison.rightLabel', 45) });
}
segments.push(card('outro', edit.outro, {
  title: 'Ready for the next design.',
  subtitle: 'Editable parts. Flexible colour. Short codes. A growing reference library.',
  note: liveVerified ? 'Recorded from the running configurator. All demonstrated structures remain editable.' : 'The demonstrated sample is authored. Image upload is working; live AI generation and photo resemblance still require validation.',
  durationSeconds: 7,
}));
const summary = { outputPath, dimensions: [1920, 1080], fps: FPS, generationStatus: liveVerified ? 'live-ai-verified' : 'authored-demo',
  plannedDuration: segments.reduce((sum, segment) => sum + segment.duration, 0),
  segments: segments.map(({ sourceProbe, ...segment }) => segment) };
if (argv.includes('--check')) { console.log(JSON.stringify(summary, null, 2)); process.exit(0); }

fs.mkdirSync(outputDirectory, { recursive: true });
const work = fs.mkdtempSync(path.join(outputDirectory, '.render-'));
fs.mkdirSync(path.join(work, 'assets'));
fs.copyFileSync(path.join(workspace, 'Assets/Fonts/Families/DM Sans/Source/DMSans-Regular.ttf'), path.join(work, 'assets/regular.ttf'));
fs.copyFileSync(path.join(workspace, 'Assets/Fonts/Families/Manrope/Source/Manrope-SemiBold.ttf'), path.join(work, 'assets/heading.ttf'));
let textIndex = 0;
function draw(value, { x, y, size, color = palette.ink, bold = false, lineSpacing = 8 }) {
  const filename = `assets/text-${String(textIndex++).padStart(3, '0')}.txt`;
  fs.writeFileSync(path.join(work, filename), value, 'utf8');
  return `drawtext=fontfile=assets/${bold ? 'heading' : 'regular'}.ttf:textfile=${filename}:expansion=none:fontsize=${size}:fontcolor=${color}:x=${x}:y=${y}:line_spacing=${lineSpacing}`;
}
const encode = ['-an', '-c:v', 'libx264', '-preset', 'medium', '-crf', '16', '-pix_fmt', 'yuv420p', '-profile:v', 'high', '-level:v', '4.2', '-r', String(FPS), '-g', '60', '-video_track_timescale', '90000'];
function run(args, logName) {
  const result = spawnSync(ffmpeg, ['-hide_banner', '-loglevel', 'warning', '-n', ...args], { cwd: work, encoding: 'utf8', windowsHide: true, maxBuffer: 16 * 1024 * 1024 });
  fs.writeFileSync(path.join(work, logName), (result.stdout || '') + (result.stderr || ''));
  if (result.status !== 0) throw new Error(`FFmpeg failed (${result.status}). Read ${path.join(work, logName)}\n${result.stderr}`);
}
let elapsed = 0;
const chapters = [];
const renderedSegments = [];
for (let index = 0; index < segments.length; index++) {
  const segment = segments[index];
  const filename = `segment-${String(index).padStart(3, '0')}.mp4`;
  const filters = [];
  const common = [draw('NEOSPACE', { x: 160, y: 105, size: 28, bold: true }),
    `drawbox=x=160:y=180:w=1600:h=2:color=${palette.rule}:t=fill`,
    `drawbox=x=160:y=180:w=112:h=3:color=${palette.sage}:t=fill`];
  let inputs;
  let map;
  if (segment.kind === 'footage') {
    inputs = ['-ss', segment.start.toFixed(6), '-i', segment.source];
    filters.push('setpts=PTS-STARTPTS', `fps=${FPS}`, `pad=1920:1080:160:80:color=${palette.paper}`,
      `drawbox=x=159:y=79:w=1602:h=902:color=${palette.rule}:t=1`,
      draw(`${String(index).padStart(2, '0')}  /  ${segment.title}`, { x: 160, y: 25, size: 26, bold: true }),
      draw(segment.label, { x: '1760-text_w', y: 31, size: 17, color: palette.muted }),
      `drawbox=x=160:y=1000:w=5:h=45:color=${palette.sage}:t=fill`,
      draw(segment.subtitle, { x: 182, y: 998, size: 25, lineSpacing: 6 }));
    map = ['-vf', filters.join(',')];
  } else if (segment.kind === 'comparison') {
    inputs = ['-f', 'lavfi', '-i', `color=c=${palette.paper}:s=1920x1080:r=${FPS}`, '-loop', '1', '-i', segment.referenceImage, '-loop', '1', '-i', segment.viewportImage];
    const background = [...common,
      draw(segment.title, { x: 160, y: 220, size: 42, bold: true }),
      draw(segment.leftLabel, { x: 160, y: 302, size: 20, color: palette.muted }),
      draw(segment.rightLabel, { x: 1000, y: 302, size: 20, color: palette.muted }),
      draw(segment.note, { x: 160, y: 960, size: 23, color: palette.muted })].join(',');
    const comparisonFilter = `[0:v]${background}[bg];[1:v]scale=760:570:force_original_aspect_ratio=decrease,pad=760:570:(ow-iw)/2:(oh-ih)/2:color=${palette.white},setsar=1[left];[2:v]scale=760:570:force_original_aspect_ratio=decrease,pad=760:570:(ow-iw)/2:(oh-ih)/2:color=${palette.white},setsar=1[right];[bg][left]overlay=160:350[tmp];[tmp][right]overlay=1000:350[out]`;
    const filterFile = `comparison-${index}.ffscript`;
    fs.writeFileSync(path.join(work, filterFile), comparisonFilter);
    map = ['-/filter_complex', filterFile, '-map', '[out]'];
  } else {
    inputs = ['-f', 'lavfi', '-i', `color=c=${palette.paper}:s=1920x1080:r=${FPS}`];
    filters.push(...common,
      draw(segment.tag, { x: 160, y: 237, size: 20, color: palette.sage, bold: true }),
      draw(segment.title, { x: 156, y: 310, size: 76, bold: true, lineSpacing: 14 }),
      draw(segment.subtitle, { x: 160, y: 572, size: 30, color: palette.muted, lineSpacing: 12 }),
      `drawbox=x=160:y=820:w=1600:h=1:color=${palette.rule}:t=fill`,
      draw(segment.note, { x: 160, y: 862, size: 25, color: palette.muted, lineSpacing: 11 }),
      draw('RECORDED SOFTWARE  /  NORMAL PLAYBACK SPEED', { x: 160, y: 1016, size: 16, color: palette.muted }));
    map = ['-vf', filters.join(',')];
  }
  console.log(`Rendering ${index + 1}/${segments.length}: ${segment.title.replace(/\n/g, ' ')} (${segment.duration}s)`);
  run([...inputs, ...map, '-frames:v', String(segment.frames), ...encode, filename], `segment-${index}.log`);
  renderedSegments.push(filename);
  chapters.push({ startMs: Math.round(elapsed * 1000), endMs: Math.round((elapsed + segment.duration) * 1000), title: segment.title.replace(/\n/g, ' ') });
  elapsed += segment.duration;
}
fs.writeFileSync(path.join(work, 'concat.txt'), renderedSegments.map(filename => `file '${filename}'`).join('\n'));
const metadataEscape = value => value.replace(/([\\=;#])/g, '\\$1').replace(/\n/g, ' ');
fs.writeFileSync(path.join(work, 'chapters.ffmetadata'), ';FFMETADATA1\ntitle=NEOSPACE software walkthrough\ncomment=Real software footage at normal speed; editorial trims and cards are documented in the render proof.\n' + chapters.map(chapter => `[CHAPTER]\nTIMEBASE=1/1000\nSTART=${chapter.startMs}\nEND=${chapter.endMs}\ntitle=${metadataEscape(chapter.title)}\n`).join(''));
run(['-f', 'concat', '-safe', '0', '-i', 'concat.txt', '-i', 'chapters.ffmetadata', '-map', '0:v:0', '-map_metadata', '1', '-map_chapters', '1', '-c', 'copy', '-movflags', '+faststart', outputPath], 'final-concat.log');
const outputProbe = probe(outputPath);
const finalStream = outputProbe.streams.find(stream => stream.codec_type === 'video');
if (finalStream.width !== 1920 || finalStream.height !== 1080 || Math.abs(Number(outputProbe.format.duration) - elapsed) > 0.15) throw new Error('Final dimensions/duration verification failed.');
const sha256 = file => crypto.createHash('sha256').update(fs.readFileSync(file)).digest('hex');
const sources = [...new Set(clips.map(clip => clip.source))].map(source => ({ path: source, sha256: sha256(source) }));
const proof = { ...summary, renderedUtc: new Date().toISOString(), outputProbe, outputSha256: sha256(outputPath), sources, chapters,
  capturePolicy: 'All software clips use native1600x900 pixels, normal1x playback, trim-only source ranges. Static cards are editorial. No generated footage, frame interpolation, or speed-up is applied.',
  workDirectory: work };
fs.writeFileSync(path.join(outputDirectory, outputName.replace(/\.mp4$/i, '.render-proof.json')), JSON.stringify(proof, null, 2));
fs.copyFileSync(manifestPath, path.join(outputDirectory, outputName.replace(/\.mp4$/i, '.edit.json')));
console.log(JSON.stringify({ outputPath, durationSeconds: outputProbe.format.duration, sha256: proof.outputSha256, proofPath: path.join(outputDirectory, outputName.replace(/\.mp4$/i, '.render-proof.json')) }, null, 2));
