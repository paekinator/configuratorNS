import { DatabaseSync } from 'node:sqlite';
import { mkdirSync } from 'node:fs';
import { dirname } from 'node:path';
import { createHash, randomBytes, randomUUID } from 'node:crypto';
import { HttpError } from './validation.mjs';

const alphabet = '23456789ABCDEFGHJKLMNPQRSTUVWXYZ';
export function newShareId() {
  const chars = Array.from(randomBytes(12), value => alphabet[value % alphabet.length]).join('');
  return `NS-${chars.slice(0,4)}-${chars.slice(4,8)}-${chars.slice(8,12)}`;
}

export class Store {
  constructor(path) {
    if (path !== ':memory:') mkdirSync(dirname(path), { recursive: true });
    this.db = new DatabaseSync(path);
    this.db.exec(`PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;
      CREATE TABLE IF NOT EXISTS designs (share_id TEXT PRIMARY KEY, content_hash TEXT NOT NULL UNIQUE, code TEXT NOT NULL,
        name TEXT NOT NULL, description TEXT NOT NULL, is_example INTEGER NOT NULL DEFAULT 0,
        thumbnail TEXT NOT NULL DEFAULT '', design_json TEXT, created_utc TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS conversations (id TEXT PRIMARY KEY, image_base64 TEXT, image_mime TEXT, created_utc TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS messages (id INTEGER PRIMARY KEY AUTOINCREMENT, conversation_id TEXT NOT NULL, role TEXT NOT NULL,
        content TEXT NOT NULL, created_utc TEXT NOT NULL);
      CREATE INDEX IF NOT EXISTS message_conversation ON messages(conversation_id,id);
      CREATE TABLE IF NOT EXISTS usage (id TEXT PRIMARY KEY, model TEXT NOT NULL, reserved_usd REAL NOT NULL, cost_usd REAL,
        state TEXT NOT NULL, input_tokens INTEGER, output_tokens INTEGER, created_utc TEXT NOT NULL);
    `);
    // Additive migration keeps existing short codes and local usage records intact.
    if (!this.db.prepare('PRAGMA table_info(designs)').all().some(column => column.name === 'structure_context'))
      this.db.exec("ALTER TABLE designs ADD COLUMN structure_context TEXT NOT NULL DEFAULT ''");
    // An interrupted request may have been billed. Keep its reservation conservative on restart.
    this.db.prepare("UPDATE usage SET state='uncertain' WHERE state='pending'").run();
  }
  close() { this.db.close(); }
  design(row) {
    if (!row) return null;
    return { shareId: row.share_id, code: row.code, name: row.name, description: row.description,
      isExample: !!row.is_example, thumbnailBase64: row.thumbnail, design: row.design_json ? JSON.parse(row.design_json) : null,
      currentStructure: row.structure_context,
      createdUtc: row.created_utc };
  }
  saveDesign(input) {
    const hash = createHash('sha256').update(input.code).digest('hex');
    const existing = this.db.prepare('SELECT * FROM designs WHERE content_hash=?').get(hash);
    if (existing) {
      // Approval may enrich the reference once; the exact code and its identity never change.
      if (input.isExample && !existing.is_example) this.db.prepare(`UPDATE designs SET is_example=1,
        name=?,description=?,thumbnail=?,design_json=?,structure_context=? WHERE share_id=?`).run(
        input.name || existing.name, input.description || existing.description,
        input.thumbnailBase64 || existing.thumbnail,
        Object.hasOwn(input,'design') ? (input.design ? JSON.stringify(input.design) : null) : existing.design_json,
        input.currentStructure || existing.structure_context, existing.share_id);
      return { ...this.getDesign(existing.share_id), reused: true };
    }
    const created = new Date().toISOString();
    for (let attempt = 0; attempt < 8; attempt++) {
      const shareId = newShareId();
      if (this.db.prepare('SELECT 1 FROM designs WHERE share_id=?').get(shareId)) continue;
      this.db.prepare(`INSERT INTO designs (share_id,content_hash,code,name,description,is_example,thumbnail,design_json,created_utc,structure_context)
        VALUES (?,?,?,?,?,?,?,?,?,?)`).run(shareId, hash, input.code, input.name,
        input.description, input.isExample ? 1 : 0, input.thumbnailBase64 || '', input.design ? JSON.stringify(input.design) : null, created, input.currentStructure || '');
      return { ...this.getDesign(shareId), reused: false };
    }
    throw new HttpError(503, 'share_id_busy', 'Could not allocate a sharing code. Please retry.');
  }
  getDesign(id) { return this.design(this.db.prepare('SELECT * FROM designs WHERE share_id=?').get(id)); }
  examples(query = '', limit = 5) {
    const words = query.toLowerCase().split(/[^a-z0-9]+/).filter(x => x.length > 2).slice(0, 20);
    return this.db.prepare('SELECT * FROM designs WHERE is_example=1 ORDER BY created_utc DESC LIMIT 250').all()
      .map(row => ({ row, score: words.reduce((score, word) => score + (row.name + ' ' + row.description).toLowerCase().includes(word), 0) }))
      .sort((a,b) => b.score - a.score).slice(0, limit).map(({row}) => {
        const full = this.design(row);
        return { shareId: full.shareId, name: full.name, description: full.description, design: full.design,
          thumbnailBase64: full.thumbnailBase64, currentStructure: full.currentStructure, createdUtc: full.createdUtc };
      });
  }
  conversation(id, image, clearImage = false) {
    let row;
    if (id) {
      row = this.db.prepare('SELECT * FROM conversations WHERE id=?').get(id);
      if (!row) throw new HttpError(404, 'conversation_not_found', 'This chat is unavailable. Start a new chat.');
    } else {
      id = randomUUID();
      this.db.prepare('INSERT INTO conversations VALUES (?,?,?,?)').run(id, null, null, new Date().toISOString());
    }
    if (clearImage) this.db.prepare('UPDATE conversations SET image_base64=NULL,image_mime=NULL WHERE id=?').run(id);
    if (image) this.db.prepare('UPDATE conversations SET image_base64=?,image_mime=? WHERE id=?').run(image.base64, image.mime, id);
    row = this.db.prepare('SELECT * FROM conversations WHERE id=?').get(id);
    return { id, image: row.image_base64 ? { base64: row.image_base64, mime: row.image_mime } : null };
  }
  history(id) {
    return this.db.prepare('SELECT role,content FROM messages WHERE conversation_id=? ORDER BY id DESC LIMIT 8').all(id).reverse();
  }
  addMessage(id, role, content) {
    this.db.prepare('INSERT INTO messages(conversation_id,role,content,created_utc) VALUES (?,?,?,?)').run(id, role, content, new Date().toISOString());
  }
  usage() {
    const row = this.db.prepare("SELECT COALESCE(SUM(COALESCE(cost_usd,reserved_usd)),0) total, COALESCE(SUM(CASE WHEN state='uncertain' THEN reserved_usd ELSE 0 END),0) uncertain, COUNT(*) requests FROM usage").get();
    return { totalUsd: row.total, uncertainUsd: row.uncertain, requests: row.requests };
  }
  reserve(model, estimateUsd, maxUsd) {
    this.db.exec('BEGIN IMMEDIATE');
    try {
      if (this.usage().totalUsd + estimateUsd > maxUsd + 1e-9) throw new HttpError(402, 'demo_budget_reached', 'The demo API testing budget is reached. Sharing and local editing still work.');
      const id = randomUUID();
      this.db.prepare("INSERT INTO usage(id,model,reserved_usd,state,created_utc) VALUES (?,?,?,'pending',?)").run(id, model, estimateUsd, new Date().toISOString());
      this.db.exec('COMMIT'); return id;
    } catch (error) { this.db.exec('ROLLBACK'); throw error; }
  }
  reconcile(id, usage, rates) {
    if (!usage || !Number.isInteger(usage.input_tokens) || !Number.isInteger(usage.output_tokens) || usage.input_tokens < 0 || usage.output_tokens < 0) {
      this.uncertain(id); return this.db.prepare('SELECT reserved_usd FROM usage WHERE id=?').get(id).reserved_usd;
    }
    const cost = (usage.input_tokens * rates.inputRate + usage.output_tokens * rates.outputRate) / 1_000_000;
    this.db.prepare("UPDATE usage SET state='complete',cost_usd=?,input_tokens=?,output_tokens=? WHERE id=?").run(cost, usage.input_tokens, usage.output_tokens, id);
    return cost;
  }
  release(id) { this.db.prepare("UPDATE usage SET state='rejected',cost_usd=0 WHERE id=?").run(id); }
  uncertain(id) { this.db.prepare("UPDATE usage SET state='uncertain' WHERE id=?").run(id); }
}
