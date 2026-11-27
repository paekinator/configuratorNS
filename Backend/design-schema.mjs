import { fail, plainObject } from './validation.mjs';

const integer = (minimum, maximum) => ({ type: 'integer', minimum, maximum });
const number = (minimum, maximum) => ({ type: 'number', minimum, maximum });
const string = (maxLength, pattern) => ({ type: 'string', maxLength, ...(pattern ? { pattern } : {}) });
const array = (items, maxItems, minItems = 0) => ({ type: 'array', items, maxItems, minItems });
const object = properties => ({ type: 'object', properties, required: Object.keys(properties), additionalProperties: false });
const hex = string(7, '^#[0-9A-Fa-f]{6}$');

export const designSchema = object({
  schemaVersion: { type: 'integer', enum: [1] }, title: string(100), summary: string(1600),
  assumptions: array(string(300), 12), roomWidthMm: integer(1000, 30000), roomDepthMm: integer(1000, 30000),
  cameraYawDegrees: number(-180,180), cameraPitchDegrees: number(15,60),
  objects: array(object({
    id: string(64, '^[a-zA-Z0-9_-]+$'),
    kind: { type: 'string', enum: ['bed','bedside','shelf','wardrobe','desk','bench','divider'] },
    xMm: integer(-30000,30000), zMm: integer(-30000,30000), yawDegrees: { type: 'number', enum: [0,90,180,270], description: 'Counter-clockwise seen from above. The back faces +z at 0, -x (left) at 90, -z at 180, +x (right) at 270; the open front faces the opposite way.' },
    widthMm: integer(200,6000), depthMm: integer(150,4500), heightMm: integer(200,2500),
    levels: { ...integer(1,6), description: 'Horizontal surface count, not compartment count. Multiple surfaces include bottom and top and are evenly spaced. Beds, desks and benches use one top surface.' },
    bays: integer(1,5), headboardHeightMm: integer(0,2500),
    panelColor: { ...hex, description: 'Colour of horizontal platforms/shelves and side infill. Does not colour a bed headboard or bedding.' },
    frameColor: { ...hex, description: 'Colour of the structural frames and beams.' },
    accentColor: { ...hex, description: 'Colour of the bed HEADBOARD and rear/back infill panels. Does not tint bedding or accessories.' },
    backPanel: {type:'boolean', description:'Rear infill request. Wardrobes and dividers always have rear infill regardless of this value.'},
    sidePanels: {type:'boolean', description:'Two outer side walls only; no internal vertical partitions. Wardrobes always have both side walls regardless of this value.'}
  }),24,1),
  decor: array(object({
    assetId: string(100, '^neospace\\.decor\\.[a-z0-9-]+$'), variantId: string(100),
    surfaceObjectId: { ...string(64), description: 'Supporting furniture ID for logical attachment; does not automatically position or raise the accessory onto its surface.' },
    xMm: number(-30000,30000),
    yMm: { ...number(0,5000), description: 'World height of the accessory bottom above the floor in mm, not an offset above its supporting furniture.' },
    zMm: number(-30000,30000), yawDegrees: number(-360,360),
    scaleX: number(0.25,3), scaleY: number(0.25,3), scaleZ: number(0.25,3), colorHex: hex
  }),80)
});

export const responseSchema = object({ message: string(2000), design: { anyOf: [designSchema, {type:'null'}] } });

// Validate the same supported JSON-Schema subset locally, including current-design input.
export function validateSchema(value, schema, path = 'design') {
  if (schema.anyOf) {
    if (value === null && schema.anyOf.some(x => x.type === 'null')) return;
    return validateSchema(value, schema.anyOf.find(x => x.type !== 'null'), path);
  }
  if (schema.enum && !schema.enum.includes(value)) fail(`${path} is not an available choice.`, 'invalid_design');
  switch (schema.type) {
    case 'null': if (value !== null) fail(`${path} must be null.`, 'invalid_design'); break;
    case 'object':
      plainObject(value, path);
      for (const key of schema.required) if (!(key in value)) fail(`${path}.${key} is required.`, 'invalid_design');
      for (const key of Object.keys(value)) {
        if (!schema.properties[key]) fail(`${path}.${key} is not supported.`, 'invalid_design');
        validateSchema(value[key], schema.properties[key], `${path}.${key}`);
      } break;
    case 'array':
      if (!Array.isArray(value) || value.length < schema.minItems || value.length > schema.maxItems) fail(`${path} has an unsupported item count.`, 'invalid_design');
      value.forEach((x,i) => validateSchema(x,schema.items,`${path}[${i}]`)); break;
    case 'string':
      if (typeof value !== 'string' || value.length > schema.maxLength || (schema.pattern && !new RegExp(schema.pattern).test(value))) fail(`${path} is invalid.`, 'invalid_design'); break;
    case 'boolean': if (typeof value !== 'boolean') fail(`${path} must be true or false.`, 'invalid_design'); break;
    case 'number': case 'integer':
      if (typeof value !== 'number' || !Number.isFinite(value) || (schema.type === 'integer' && !Number.isInteger(value)) || value < schema.minimum || value > schema.maximum) fail(`${path} is outside the supported range.`, 'invalid_design'); break;
  }
}

export function validateDesign(value, catalogueIds = null) {
  validateSchema(value, designSchema);
  const ids = new Set();
  for (const part of value.objects) {
    if (ids.has(part.id)) fail('Every structure needs a unique id.', 'invalid_design');
    ids.add(part.id);
  }
  for (const prop of value.decor) {
    if (prop.surfaceObjectId && !ids.has(prop.surfaceObjectId)) fail('An accessory references a missing structure.', 'invalid_design');
    if (catalogueIds && !catalogueIds.has(prop.assetId)) fail('An accessory is unavailable in this catalogue.', 'invalid_design');
  }
  return value;
}
