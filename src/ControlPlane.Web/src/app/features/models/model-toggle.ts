import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, timeout } from 'rxjs';
import { httpStatus } from '../../core/http/command-problem';
import { ModelVersion, ModelsApi } from './models-api';

export interface ModelChangeResult {
  message: string;
  success: boolean;
  denied: boolean;
}

export function modelToggleCommand(onResult: (result: ModelChangeResult) => void) {
  const api = inject(ModelsApi);
  const destroy = inject(DestroyRef);
  const busy = signal(false);

  async function apply(row: ModelVersion, scope?: string): Promise<void> {
    if (busy()) return;
    busy.set(true);
    try {
      await firstValueFrom(api.toggle(row, scope).pipe(timeout(15_000), takeUntilDestroyed(destroy)));
      if (!destroy.destroyed) onResult({ message: 'Model access updated.', success: true, denied: false });
    } catch (error) {
      if (destroy.destroyed) return;
      const status = httpStatus(error);
      const message = status === 409 ? 'The revision changed. Review the refreshed row before trying again.'
        : status === 403 ? 'The server denied this change. Check your permissions and the parent grants.'
        : status === 422 ? 'The server rejected this change. Review the refreshed row.'
        : 'The change could not be confirmed. Check the refreshed row before trying again.';
      onResult({ message, success: false, denied: status === 403 });
    } finally {
      busy.set(false);
    }
  }

  return { busy, apply };
}

@Component({
  selector: 'wa-model-toggle',
  template: `
    @let action = enabled() ? disableLabel() : enableLabel();
    @if (!confirming()) {
      <button class="button" type="button" [disabled]="blocked()" (click)="confirming.set(true)">{{ action }}</button>
    } @else {
      <div class="actions">
        <button class="button primary" type="button" [disabled]="blocked()"
          (click)="confirming.set(false); confirmed.emit()">Confirm {{ action.toLowerCase() }}</button>
        <button class="button subtle" type="button" (click)="confirming.set(false)">Cancel</button>
      </div>
    }
  `,
})
export class ModelToggle {
  readonly enabled = input.required<boolean>();
  readonly blocked = input(false);
  readonly enableLabel = input.required<string>();
  readonly disableLabel = input.required<string>();
  readonly confirmed = output<void>();
  protected readonly confirming = signal(false);
}
