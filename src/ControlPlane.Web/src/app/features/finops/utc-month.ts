export function utcMonth(offset = 0, now = new Date()): string {
  const month = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth() + offset, 1));
  return month.toISOString().slice(0, 10);
}

export function parseMonth(input: string): string | null {
  return /^\d{4}-(?:0[1-9]|1[0-2])$/.test(input) && !input.startsWith('0000') ? `${input}-01` : null;
}
