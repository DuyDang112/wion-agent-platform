import { isObject, JsonObject, parseObject } from '../../shared/json-object';

type ScalarType = 'string' | 'integer' | 'number' | 'boolean';
export interface RunInputField { name: string; type: ScalarType; required: boolean; options: string[] }

export function inputFields(raw: string): RunInputField[] | null {
  const schema = parseObject(raw);
  if (!schema || schema['type'] !== 'object' || schema['additionalProperties'] !== false || !isObject(schema['properties'])) return null;
  const required = Array.isArray(schema['required']) ? schema['required'] : [];
  const fields: RunInputField[] = [];
  for (const [name, spec] of Object.entries(schema['properties'])) {
    if (!isObject(spec)) return null;
    const type = spec['type'];
    if (type !== 'string' && type !== 'number' && type !== 'integer' && type !== 'boolean') return null;
    const options = Array.isArray(spec['enum']) ? spec['enum'].filter((value): value is string => typeof value === 'string') : [];
    fields.push({ name, type, required: required.includes(name), options });
  }
  return fields;
}

export function collectInput(fields: readonly RunInputField[], values: ReadonlyMap<string, string>): JsonObject {
  const entries: [string, unknown][] = [];
  for (const field of fields) {
    const value = values.get(field.name) ?? '';
    if (value === '') {
      if (field.required && field.type === 'string' && !field.options.length) entries.push([field.name, value]);
      else if (field.required) throw new Error(`Fill in ${field.name}.`);
      continue;
    }
    if (field.type === 'boolean') { entries.push([field.name, value === 'true']); continue; }
    if (field.type === 'string') { entries.push([field.name, value]); continue; }
    const number = Number(value);
    if (!Number.isFinite(number) || (field.type === 'integer' && !Number.isSafeInteger(number))) {
      throw new Error(`Enter a valid ${field.type} for ${field.name}.`);
    }
    entries.push([field.name, number]);
  }
  return Object.fromEntries(entries);
}
