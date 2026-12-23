import { Component, input, output, signal } from '@angular/core';
import { ReconciliationIntent, ReconciliationItem } from './reconciliation-api';

const maxTokens = 9_223_372_036_854_775_807n;

function tokens(value: FormDataEntryValue | null): bigint | null {
  if (typeof value !== 'string' || !/^\d{1,19}$/.test(value)) return null;
  const parsed = BigInt(value);
  return parsed <= maxTokens ? parsed : null;
}

@Component({
  selector: 'wa-reconciliation-form',
  templateUrl: './reconciliation-form.html',
})
export class ReconciliationForm {
  readonly item = input.required<ReconciliationItem>();
  readonly submitIntent = output<ReconciliationIntent>();
  readonly dismiss = output<void>();
  protected readonly error = signal('');

  protected submit(event: SubmitEvent): void {
    event.preventDefault();
    if (!(event.currentTarget instanceof HTMLFormElement)) return;
    const fields = new FormData(event.currentTarget);
    const item = this.item();
    const evidence = fields.get('evidenceId');
    if (typeof evidence !== 'string' || !evidence.trim() || evidence.length > 160) {
      this.error.set('Enter an evidence ID of up to 160 characters.');
      return;
    }

    const evidenceId = JSON.stringify(evidence.trim());
    if (item.kind === 'tools') {
      const outcome = fields.get('outcome');
      if (outcome !== 'confirmed_effect' && outcome !== 'no_effect') return;
      this.submitIntent.emit({ item, body: `{"outcome":${JSON.stringify(outcome)},"evidenceId":${evidenceId}}` });
      return;
    }

    const input = tokens(fields.get('inputTokens'));
    const output = tokens(fields.get('outputTokens'));
    const cached = tokens(fields.get('cachedTokens'));
    if (input === null || output === null || cached === null || cached > input) {
      this.error.set('Enter nonnegative whole token counts within the 64-bit range. Cached tokens must fit within input tokens.');
      return;
    }
    this.submitIntent.emit({
      item,
      body: `{"inputTokens":${input},"outputTokens":${output},"cachedTokens":${cached},"evidenceId":${evidenceId}}`,
    });
  }
}
