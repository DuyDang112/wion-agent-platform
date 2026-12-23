import { Pipe, PipeTransform } from '@angular/core';

const unit = 100_000_000n;
const max = 1_000_000_000n * unit;

export function usdUnits(amount: string): bigint {
  const [whole, fraction = ''] = amount.replace(/^-/, '').split('.');
  const units = BigInt(whole) * unit + BigInt(fraction.padEnd(8, '0'));
  return amount.startsWith('-') ? -units : units;
}

export function budgetAmount(input: string): string | undefined {
  const amount = input.trim().replace(/^0+(?=\d)/, '');
  return /^(?:0|[1-9]\d{0,9})(?:\.\d{1,8})?$/.test(amount) && usdUnits(amount) <= max ? amount : undefined;
}

@Pipe({ name: 'exactUsd' })
export class ExactUsd implements PipeTransform {
  transform(amount: string): string {
    const [whole, fraction = ''] = amount.split('.');
    const grouped = whole.replace(/\B(?=(\d{3})+(?!\d))/g, ',');
    return `${grouped}.${fraction.replace(/0+$/, '').padEnd(2, '0')} USD`;
  }
}
