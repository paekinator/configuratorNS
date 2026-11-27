export class HttpError extends Error {
  constructor(status, code, message) {
    super(message);
    this.status = status;
    this.code = code;
  }
}

export function requireValue(condition, message, code = 'invalid_request') {
  if (!condition) throw new HttpError(400, code, message);
}

export function boundedText(value, name, max, { optional = false } = {}) {
  if (optional && (value === undefined || value === null)) return '';
  requireValue(typeof value === 'string', `${name} must be text.`);
  requireValue(value.length <= max, `${name} is too long (maximum ${max} characters).`);
  const text = value.trim();
  requireValue(optional || text.length > 0, `${name} is required.`);
  return text;
}
