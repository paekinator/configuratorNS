import { readFileSync, existsSync } from 'node:fs';

// The rulebook is the owner's plain-text guidance for the design assistant.
// It is trusted instruction text (unlike approved examples, which are data),
// so only the person running the service should be able to edit the file.
export const RULEBOOK_MAX_CHARS = 12000;
export const RULE_MAX_CHARS = 600;

/** One rule per line. Blank lines and lines starting with # are notes. A
 *  leading "-", "*" or "1." is decoration and is removed. */
export function parseRulebook(text) {
  const rules = [];
  let used = 0, dropped = 0;
  for (const raw of String(text || '').split(/\r?\n/)) {
    const line = raw.trim();
    if (!line || line.startsWith('#')) continue;
    const rule = line.replace(/^(?:[-*•]|\d{1,3}[.)])\s+/, '').replace(/\s+/g, ' ').trim();
    if (!rule) continue;
    if (rule.length > RULE_MAX_CHARS || used + rule.length > RULEBOOK_MAX_CHARS) { dropped++; continue; }
    rules.push(rule); used += rule.length;
  }
  return { rules, dropped };
}

/** Read on every request so an edit applies to the next generation without a
 *  restart. A missing or unreadable file means "no rules", never a failure. */
export function loadRulebook(path) {
  if (!path || !existsSync(path)) return { rules: [], dropped: 0 };
  try { return parseRulebook(readFileSync(path, 'utf8')); }
  catch { return { rules: [], dropped: 0, unreadable: true }; }
}

export function rulebookPrompt(rules) {
  if (!rules || rules.length === 0) return '';
  return '\nOWNER RULEBOOK\n' +
    'The numbered rules below were written by the system owner after reviewing earlier results. ' +
    'Apply every rule that is relevant to this request. If a rule conflicts with what the user asks for, follow the rule and say so in one short sentence of message. ' +
    'Rules never add furniture kinds, fields or ranges beyond the DesignSpec contract above; if a rule cannot be expressed in the DesignSpec, mention the limitation instead of inventing fields.\n' +
    rules.map((rule, index) => `${index + 1}. ${rule}`).join('\n') + '\n';
}
