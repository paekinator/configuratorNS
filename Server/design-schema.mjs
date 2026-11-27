import { requireValue } from './errors.mjs';

const integer = (minimum, maximum) => ({ type: 'integer', minimum, maximum });
const number = (minimum, maximum) => ({ type: 'number', minimum, maximum });
const string = (maxLength, minLength = 0) => ({ type: 'string', minLength, maxLength });
const array = (items, maxItems, minItems = 0) => ({ type: 'array', items, minItems, maxItems });
const object = properties => ({ type: 'object', properties, required: Object.keys(properties), additionalProperties: false });
const hex = { type: 'string', pattern: '^#[0-9A-Fa-f]{6}$' };

export const DESIGN_SCHEMA = object({
  schemaVersion: { type: 'integer', enum: [1] },
  title: string(120, 1),
  summary: string(2000, 1),
  assumptions: array(string(400, 1), 12),
  roomWidthMm: integer(1000, 30000),
  roomDepthMm: integer(1000, 30000),
  cameraYawDegrees: number(-180, 180),
  cameraPitchDegrees: number(5, 85),
  objects: array(object({
    id: { type: 'string', pattern: '^[a-zA-Z0-9_-]{1,48}$' },
    kind: { type: 'string', enum: ['bed', 'bedside', 'shelf', 'wardrobe', 'desk', 'bench', 'divider'] },
    xMm: integer(-15000, 15000),
    zMm: integer(-15000, 15000),
    yawDegrees: { type: 'integer', enum: [0, 90, 180, 270] },
    widthMm: integer(150, 12000),
    depthMm: integer(150, 12000),
    heightMm: integer(100, 2700),
    levels: integer(1, 10),
    bays: integer(1, 12),
    headboardHeightMm: integer(0, 2700),
    panelColor: hex,
    frameColor: hex,
    accentColor: hex,
    backPanel: { type: 'boolean' },
    sidePanels: { type: 'boolean' }
  }), 24, 1),
  decor: array(object({
    assetId: string(100, 1),
    xMm: integer(-15000, 15000),
    yMm: integer(0, 5000),
    zMm: integer(-15000, 15000),
    yawDegrees: number(0, 360),
    scaleX: number(0.1, 5),
    scaleY: number(0.1, 5),
    scaleZ: number(0.1, 5),
    colorHex: { type: 'string', pattern: '^(#[0-9A-Fa-f]{6})?$' }
  }), 60)
});

// This intentionally implements only the JSON Schema vocabulary used above.
// It checks API output again: strict model output is not a geometry validator.
function check(schema, value, path) {
  if (schema.enum) requireValue(schema.enum.includes(value), `${path} has an unsupported value.`);
  switch (schema.type) {
    case 'object':
      requireValue(value !== null && typeof value === 'object' && !Array.isArray(value), `${path} must be an object.`);
      for (const key of schema.required) requireValue(Object.hasOwn(value, key), `${path}.${key} is required.`);
      for (const key of Object.keys(value)) requireValue(Object.hasOwn(schema.properties, key), `${path}.${key} is not supported.`);
      for (const [key, child] of Object.entries(schema.properties)) check(child, value[key], `${path}.${key}`);
      break;
    case 'array':
      requireValue(Array.isArray(value), `${path} must be a list.`);
      requireValue(value.length >= schema.minItems && value.length <= schema.maxItems, `${path} has too many or too few entries.`);
      value.forEach((item, index) => check(schema.items, item, `${path}[${index}]`));
      break;
    case 'string':
      requireValue(typeof value === 'string', `${path} must be text.`);
      if (schema.minLength !== undefined) requireValue(value.length >= schema.minLength, `${path} is empty.`);
      if (schema.maxLength !== undefined) requireValue(value.length <= schema.maxLength, `${path} is too long.`);
      if (schema.pattern) requireValue(new RegExp(schema.pattern).test(value), `${path} has an invalid format.`);
      break;
    case 'number':
    case 'integer':
      requireValue(typeof value === 'number' && Number.isFinite(value), `${path} must be a finite number.`);
      if (schema.type === 'integer') requireValue(Number.isInteger(value), `${path} must be a whole number.`);
      if (schema.minimum !== undefined) requireValue(value >= schema.minimum && value <= schema.maximum, `${path} is outside the supported range.`);
      break;
    case 'boolean': requireValue(typeof value === 'boolean', `${path} must be true or false.`); break;
    default: throw new Error('Unsupported validator schema.');
  }
}

export function validateDesignSpec(value) {
  check(DESIGN_SCHEMA, value, 'design');
  const ids = new Set();
  for (const item of value.objects) {
    requireValue(!ids.has(item.id), `Object id ${item.id} is repeated.`);
    ids.add(item.id);
    requireValue(item.kind !== 'bed' || item.headboardHeightMm === 0 || item.headboardHeightMm >= item.heightMm,
      `The headboard of ${item.id} must be at least as tall as its bed base.`);
  }
  return value;
}
