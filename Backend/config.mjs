import { readFileSync, existsSync } from 'node:fs';
import { resolve, dirname } from 'node:path';
import { fileURLToPath } from 'node:url';

export const backendRoot = dirname(fileURLToPath(import.meta.url));
export const workspaceRoot = resolve(backendRoot, '..');

// Read only the explicitly selected local secret file. Never print its contents.
export function loadLocalEnv(path = resolve(workspaceRoot, '.env.local'), env = process.env) {
  if (!existsSync(path)) return;
  for (const line of readFileSync(path, 'utf8').split(/\r?\n/)) {
    const match = /^\s*([A-Z][A-Z0-9_]*)\s*=\s*(.*?)\s*$/.exec(line);
    if (!match || env[match[1]] !== undefined) continue;
    let value = match[2];
    if ((value.startsWith('"') && value.endsWith('"')) || (value.startsWith("'") && value.endsWith("'"))) value = value.slice(1, -1);
    env[match[1]] = value;
  }
}

function number(env, key, fallback, min, max) {
  const value = env[key] === undefined ? fallback : Number(env[key]);
  if (!Number.isFinite(value) || value < min || value > max) throw new Error(`${key} must be between ${min} and ${max}.`);
  return value;
}

export function readConfig(env = process.env) {
  const model = env.OPENAI_MODEL || 'gpt-5.4';
  const knownRate = /^gpt-5\.4(?:-2026-03-05)?$/.test(model);
  if (!knownRate && (!env.OPENAI_INPUT_USD_PER_MILLION || !env.OPENAI_OUTPUT_USD_PER_MILLION)) {
    throw new Error('A different OPENAI_MODEL requires explicit input and output token prices for the budget ledger.');
  }
  const host = env.HOST || '127.0.0.1';
  const token = env.DEMO_ACCESS_TOKEN || '';
  if (!['127.0.0.1', 'localhost', '::1'].includes(host) && token.length < 24) {
    throw new Error('Non-loopback hosting requires DEMO_ACCESS_TOKEN with at least 24 characters.');
  }
  // How long the model thinks before answering, and how many approved examples
  // travel with each request. Both trade speed and cost against quality.
  // Measured 2026-11-27 on a four-piece bedroom: medium about 22 s, low about 7 s,
  // none about 6 s, all correct. Low is the default; raise it for harder requests.
  const reasoningEffort = env.OPENAI_REASONING_EFFORT || 'low';
  if (!['none', 'minimal', 'low', 'medium', 'high'].includes(reasoningEffort)) throw new Error('OPENAI_REASONING_EFFORT must be none, minimal, low, medium or high.');
  return {
    reasoningEffort, exampleCount: Math.floor(number(env, 'AI_EXAMPLE_COUNT', 2, 0, 2)),
    host, port: number(env, 'PORT', 8787, 1, 65535), token,
    dbPath: env.DATABASE_PATH ? resolve(env.DATABASE_PATH) : resolve(backendRoot, 'data', 'demo.sqlite'),
    rulebookPath: env.RULEBOOK_PATH ? resolve(env.RULEBOOK_PATH) : resolve(backendRoot, 'rulebook.md'),
    hardwareLimitsPath: env.HARDWARE_LIMITS_PATH ? resolve(env.HARDWARE_LIMITS_PATH) : resolve(workspaceRoot, 'Assets', 'Resources', 'Hardware', 'hardware-limits.json'),
    apiKey: env.OPENAI_API_KEY || '', model,
    apiUrl: 'https://api.openai.com/v1/responses',
    maxUsd: number(env, 'DEMO_BUDGET_USD', 25, 0, 25),
    inputRate: number(env, 'OPENAI_INPUT_USD_PER_MILLION', 2.5, 0.01, 1000),
    outputRate: number(env, 'OPENAI_OUTPUT_USD_PER_MILLION', 15, 0.01, 1000),
    maxOutputTokens: Math.floor(number(env, 'OPENAI_MAX_OUTPUT_TOKENS', 8000, 1000, 16000)),
    timeoutMs: number(env, 'OPENAI_TIMEOUT_MS', 180000, 1000, 300000),
    maxBodyBytes: 8 * 1024 * 1024,
    allowedOrigins: (env.ALLOWED_ORIGINS || '').split(',').map(x => x.trim()).filter(Boolean)
  };
}
