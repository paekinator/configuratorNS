import { inflateRawSync } from 'node:zlib';

export class HttpError extends Error {
  constructor(status, code, message) { super(message); this.status = status; this.code = code; }
}
export function fail(message, code = 'invalid_request', status = 400) { throw new HttpError(status, code, message); }
export function text(value, name, max, { optional = false } = {}) {
  if (optional && (value === undefined || value === null)) return '';
  if (typeof value !== 'string') fail(`${name} must be text.`);
  const clean = value.trim();
  if ((!optional && !clean) || clean.length > max) fail(`${name} must contain ${optional ? '0' : '1'}–${max} characters.`);
  return clean;
}
export function plainObject(value, name = 'Request') {
  if (!value || typeof value !== 'object' || Array.isArray(value)) fail(`${name} must be a JSON object.`);
}

const crcTable = Uint32Array.from({ length: 256 }, (_, i) => {
  let value = i;
  for (let bit = 0; bit < 8; bit++) value = (value >>> 1) ^ ((value & 1) ? 0xedb88320 : 0);
  return value >>> 0;
});
export function crc32(bytes) {
  let crc = 0xffffffff;
  for (const byte of bytes) crc = (crc >>> 8) ^ crcTable[(crc ^ byte) & 255];
  return (crc ^ 0xffffffff) >>> 0;
}
export function validateConfiguration(value) {
  const code = text(value, 'Configuration code', 2_000_000);
  const match = /^(NS1|NSS1)-([A-Za-z0-9_-]+)$/.exec(code);
  if (!match) fail('Supply a complete NS1 or NSS1 configuration code.', 'invalid_configuration');
  const bytes = Buffer.from(match[2], 'base64url');
  if (bytes.toString('base64url') !== match[2] || bytes.length < (match[1] === 'NS1' ? 9 : 8)) fail('The configuration code is malformed.', 'invalid_configuration');
  const magic = match[1] === 'NS1' ? 'NSC' : 'NSS';
  if (bytes.subarray(0, 3).toString('ascii') !== magic || bytes[3] !== 1) fail('The configuration version is not supported.', 'invalid_configuration');
  if (bytes.readUInt32LE(bytes.length - 4) !== crc32(bytes.subarray(0, -4))) fail('The configuration checksum does not match.', 'invalid_configuration');
  try {
    let body;
    if (match[1] === 'NS1') {
      if (bytes[4] > 1) throw new Error('compression');
      body = bytes[4] === 0 ? bytes.subarray(5, -4) : inflateRawSync(bytes.subarray(5, -4), { maxOutputLength: 8_000_000 });
    } else body = inflateRawSync(bytes.subarray(4, -4), { maxOutputLength: 8_000_000 });
    if (!body.length || body.length > 8_000_000) throw new Error('size');
  } catch { fail('The configuration payload is damaged or exceeds the demo size limit.', 'invalid_configuration'); }
  return code;
}

export function normalizeShareId(value) {
  const id = typeof value === 'string' ? value.trim().toUpperCase() : '';
  if (!/^NS-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$/.test(id)) fail('Enter the short code in NS-XXXX-XXXX-XXXX format.', 'invalid_share_id');
  return id;
}

export function imageInput(base64, mime, { maxBytes = 4 * 1024 * 1024, maxDimension = 2048 } = {}) {
  if (!base64) return null;
  if (typeof base64 !== 'string' || base64.length > Math.ceil(maxBytes * 4 / 3) + 4 || !/^[A-Za-z0-9+/]*={0,2}$/.test(base64)) fail('Image must be a PNG or JPEG under 4 MB.', 'invalid_image');
  if (!['image/png', 'image/jpeg'].includes(mime)) fail('Use a PNG or JPEG image.', 'invalid_image');
  const bytes = Buffer.from(base64, 'base64');
  if (bytes.length > maxBytes || bytes.length < 24) fail('Image data is empty, damaged or too large.', 'invalid_image');
  let width = 0, height = 0;
  if (mime === 'image/png' && bytes.subarray(0, 8).equals(Buffer.from([137,80,78,71,13,10,26,10]))) {
    width = bytes.readUInt32BE(16); height = bytes.readUInt32BE(20);
  } else if (mime === 'image/jpeg' && bytes[0] === 255 && bytes[1] === 216) {
    let at = 2;
    while (at + 4 <= bytes.length) {
      if (bytes[at] !== 255) break;
      while (bytes[at] === 255) at++;
      const marker = bytes[at++];
      if (marker === 217 || marker === 218) break;
      if (marker === 1 || (marker >= 208 && marker <= 215)) continue;
      const length = bytes.readUInt16BE(at);
      if (length < 2 || at + length > bytes.length) break;
      if ([192,193,194,195,197,198,199,201,202,203,205,206,207].includes(marker) && length >= 7) {
        height = bytes.readUInt16BE(at + 3); width = bytes.readUInt16BE(at + 5); break;
      }
      at += length;
    }
  }
  if (!width || !height || width > maxDimension || height > maxDimension) fail(`Resize the image to at most ${maxDimension} pixels on either side.`, 'invalid_image');
  return { base64: bytes.toString('base64'), mime, width, height };
}
