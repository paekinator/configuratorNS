import { DatabaseSync } from 'node:sqlite';
import { randomBytes, createHash } from 'node:crypto';
import { mkdirSync } from 'node:fs';
import { dirname } from 'node:path';
import { inflateRawSync } from 'node:zlib';
import { boundedText, requireValue, HttpError } from './errors.mjs';
import { validateDesignSpec } from './design-schema.mjs';

export const MAX_CODE_LENGTH = 2 * 1024 * 1024;
const ALPHABET = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';
const SHARE_PATTERN = /^NS-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}-[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{4}$/;

export function normalizeShareCode(value) {
  requireValue(typeof value === 'string', 'Enter a share code.', 'invalid_share_code');
  const raw = value.toUpperCase().replace(/\s/g, '');
  const code = /^NS[23456789ABCDEFGHJKLMNPQRSTUVWXYZ]{12}$/.test(raw)
    ? `NS-${raw.slice(2, 6)}-${raw.slice(6, 10)}-${raw.slice(10, 14)}` : raw;
  requireValue(SHARE_PATTERN.test(code), 'Share codes look like NS-K4M8-7Q2D-A9BC.', 'invalid_share_code');
  return code;
}

function newShareCode() {
  // Rejection sampling avoids modulo bias because this alphabet has 31 symbols.
  let text = '';
  while (text.length < 12) {
    for (const byte of randomBytes(20)) {
      if (byte >= ALPHABET.length * Math.floor(256 / ALPHABET.length)) continue;
      text += ALPHABET[byte % ALPHABET.length];
      if (text.length === 12) break;
    }
  }
  return `NS-${text.slice(0, 4)}-${text.slice(4, 8)}-${text.slice(8)}`;
}

export function crc32(bytes) {
  let crc = 0xffffffff;
  for (const byte of bytes) {
    crc ^= byte;
    for (let i = 0; i < 8; i++) crc = (crc >>> 1) ^ ((crc & 1) ? 0xedb88320 : 0);
  }
  return (crc ^ 0xffffffff) >>> 0;
}

export function validateConfigurationCode(value) {
  const code = boundedText(value, 'code', MAX_CODE_LENGTH);
  const match = /^(NS1|NSS1)-([A-Za-z0-9_-]+)$/.exec(code);
  requireValue(match, 'A full NS1 or NSS1 configuration code is required.', 'invalid_configuration');
  const bytes = Buffer.from(match[2], 'base64url');
  requireValue(bytes.length >= 9 && bytes.toString('base64url') === match[2], 'The configuration encoding is damaged.', 'invalid_configuration');
  const space = match[1] === 'NSS1';
  requireValue(bytes.subarray(0, 3).toString('ascii') === (space ? 'NSS' : 'NSC') && bytes[3] === 1,
    'This configuration version is not supported.', 'invalid_configuration');
  requireValue(crc32(bytes.subarray(0, -4)) === bytes.readUInt32LE(bytes.length - 4),
    'The configuration checksum does not match. Copy it again.', 'invalid_configuration');
  try {
    if (space || bytes[4] === 1) {
      const body = inflateRawSync(bytes.subarray(space ? 4 : 5, -4), { maxOutputLength: 8 * 1024 * 1024 });
      requireValue(!space || body.subarray(0, 3).toString() === 'S1\n', 'The space configuration is damaged.', 'invalid_configuration');
    } else requireValue(bytes[4] === 0, 'Unknown configuration compression.', 'invalid_configuration');
  } catch (error) {
    if (error instanceof HttpError) throw error;
    throw new HttpError(400, 'invalid_configuration', 'The configuration could not be unpacked or exceeds the demo size limit.');
  }
  return code;
}

export class DesignStore {
  constructor(filename, { makeCode = newShareCode } = {}) {
    if (filename !== ':memory:') mkdirSync(dirname(filename), { recursive: true });
    this.db = new DatabaseSync(filename);
    this.makeCode = makeCode;
    this.db.exec(`PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;
      CREATE TABLE IF NOT EXISTS designs (
        share_code TEXT PRIMARY KEY, code TEXT NOT NULL, title TEXT NOT NULL,
        description TEXT NOT NULL, thumbnail TEXT NOT NULL, spec_json TEXT,
        is_reference INTEGER NOT NULL DEFAULT 0, created_utc TEXT NOT NULL,
        content_hash TEXT NOT NULL
      );
      CREATE INDEX IF NOT EXISTS designs_reference ON designs(is_reference, created_utc);
      CREATE TABLE IF NOT EXISTS ai_usage (
        id INTEGER PRIMARY KEY, created_utc TEXT NOT NULL, model TEXT NOT NULL,
        reserved_usd REAL NOT NULL, actual_usd REAL, input_tokens INTEGER,
        output_tokens INTEGER, status TEXT NOT NULL DEFAULT 'reserved'
      );`);
  }

  save(input) {
    const code = validateConfigurationCode(input.code);
    const title = boundedText(input.title, 'title', 120);
    const description = boundedText(input.description, 'description', 4000, { optional: true });
    const thumbnail = boundedText(input.thumbnailBase64, 'thumbnailBase64', 1024 * 1024, { optional: true });
    requireValue(!thumbnail || /^(data:image\/(png|jpeg);base64,)?[A-Za-z0-9+/]+={0,2}$/.test(thumbnail), 'The thumbnail must be PNG or JPEG Base64.');
    requireValue(input.useAsReference === undefined || typeof input.useAsReference === 'boolean', 'useAsReference must be true or false.');
    const specJson = input.spec == null ? null : JSON.stringify(validateDesignSpec(input.spec));
    const createdUtc = new Date().toISOString();
    const hash = createHash('sha256').update(code).digest('hex');
    for (let attempt = 0; attempt < 12; attempt++) {
      const shareCode = normalizeShareCode(this.makeCode());
      const result = this.db.prepare(`INSERT OR IGNORE INTO designs
        (share_code,code,title,description,thumbnail,spec_json,is_reference,created_utc,content_hash)
        VALUES (?,?,?,?,?,?,?,?,?)`).run(shareCode, code, title, description, thumbnail, specJson, input.useAsReference ? 1 : 0, createdUtc, hash);
      if (result.changes === 1) return this.get(shareCode);
    }
    throw new HttpError(503, 'share_code_unavailable', 'Could not allocate a share code. Please retry.');
  }

  get(value) {
    const shareCode = normalizeShareCode(value);
    const row = this.db.prepare('SELECT * FROM designs WHERE share_code=?').get(shareCode);
    if (!row) throw new HttpError(404, 'design_not_found', 'No design was found for that share code.');
    return {
      shareCode: row.share_code, title: row.title, description: row.description,
      code: row.code, thumbnailBase64: row.thumbnail,
      spec: row.spec_json ? JSON.parse(row.spec_json) : null,
      useAsReference: Boolean(row.is_reference), createdUtc: row.created_utc
    };
  }

  references(query, count = 3) {
    const words = [...new Set(query.toLowerCase().match(/[a-z0-9]{3,}/g) ?? [])].slice(0, 30);
    if (!words.length) return [];
    return this.db.prepare(`SELECT share_code,title,description,spec_json FROM designs
      WHERE is_reference=1 AND spec_json IS NOT NULL ORDER BY created_utc DESC LIMIT 500`).all()
      .map(row => ({ row, score: words.reduce((sum, word) => sum +
        (`${row.title} ${row.description} ${row.spec_json}`.toLowerCase().includes(word) ? 1 : 0), 0) }))
      .filter(item => item.score > 0).sort((a, b) => b.score - a.score).slice(0, count)
      .map(({ row }) => ({ title: row.title, description: row.description, spec: JSON.parse(row.spec_json) }));
  }

  reservedCost() {
    return this.db.prepare('SELECT COALESCE(SUM(COALESCE(actual_usd,reserved_usd)),0) AS cost FROM ai_usage').get().cost;
  }

  reserve(model, estimate, budget) {
    // Synchronous operations on one connection prevent concurrent requests from
    // reserving the same remaining allowance. Reservations survive restarts.
    if (this.reservedCost() + estimate > budget)
      throw new HttpError(429, 'ai_budget_exhausted', 'The demo AI testing allowance is reached. Increase AI_BUDGET_USD on the server to continue.');
    return this.db.prepare('INSERT INTO ai_usage(created_utc,model,reserved_usd) VALUES (?,?,?)')
      .run(new Date().toISOString(), model, estimate).lastInsertRowid;
  }

  settle(id, { cost = null, input = null, output = null, status = 'completed' } = {}) {
    this.db.prepare('UPDATE ai_usage SET actual_usd=?,input_tokens=?,output_tokens=?,status=? WHERE id=?')
      .run(cost, input, output, status, id);
  }

  close() { this.db.close(); }
}
