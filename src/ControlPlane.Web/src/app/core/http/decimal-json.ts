// Keep numeric wire text for exact comparisons, round-trips and display.
export function readDecimalJson<T>(body: string, exactFields: ReadonlySet<string>): T {
  return JSON.parse(body, (key: string, value: unknown, context?: { source: string }) => {
    if (!exactFields.has(key) || value === null) return value;
    if (typeof value !== 'number' || context?.source === undefined) throw new Error('Decimal JSON value unavailable');
    return context.source;
  }) as T;
}
