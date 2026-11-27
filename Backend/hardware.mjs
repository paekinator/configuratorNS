import { readFileSync, existsSync } from 'node:fs';

// Hardware limits live in one JSON file shared with the Unity app
// (Assets/Resources/Hardware/hardware-limits.json). The assistant is told the
// limits here; enforcing them is the job of the Unity checker.
const STATUSES = new Set(['measured', 'assumed', 'confirmed', 'unknown']);

/** A missing, unreadable or malformed file means "no limits", never a failure. */
export function loadHardwareLimits(path) {
  if (!path || !existsSync(path)) return [];
  try {
    const data = JSON.parse(readFileSync(path, 'utf8'));
    if (!Array.isArray(data?.limits)) return [];
    return data.limits.filter(x => x && typeof x.id === 'string' && Number.isFinite(x.value) && STATUSES.has(x.status))
      .map(x => ({ id: x.id, value: x.value, unit: typeof x.unit === 'string' ? x.unit : '', status: x.status,
        rule: typeof x.rule === 'string' ? x.rule.replaceAll('{value}', String(x.value)).trim().slice(0, 600) : '' }));
  } catch { return []; }
}

export function hardwarePrompt(limits) {
  const rules = (limits || []).filter(x => x.rule);
  if (rules.length === 0) return '';
  return '\nHARDWARE LIMITS\n' +
    'These limits describe what the physical parts can do. Design inside them. Each is marked measured, confirmed, assumed or unknown; treat them all as binding, and never describe an assumed limit to the user as tested or certified.\n' +
    rules.map(x => `- (${x.status}) ${x.rule}`).join('\n') + '\n';
}
