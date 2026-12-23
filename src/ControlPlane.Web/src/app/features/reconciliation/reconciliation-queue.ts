import { DatePipe } from '@angular/common';
import { Component, DestroyRef, inject, input, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { firstValueFrom, timeout } from 'rxjs';
import { commandProblem, httpStatus, problemCode } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { ProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ExactUsd } from '../../shared/usd';
import { QueueKind, ReconciliationApi, ReconciliationIntent, ReconciliationItem } from './reconciliation-api';
import { ReconciliationForm } from './reconciliation-form';

const problems: Record<string, string> = {
  reconciliation_conflict: 'A different settlement is already recorded for this call. Review the run ledger.',
  reconciliation_run_active: 'The run is active. Wait for it to reach a terminal state.',
  reconciliation_sender_active: 'An agent sender is still active. Check again after its lease expires.',
  reconciliation_usage_invalid: 'These counts do not match the usage rules of the pinned price version.',
  tool_reconciliation_run_active_or_missing: 'The run is active or unavailable. Check the run state.',
  tool_reconciliation_conflict_or_sender_active: 'A different outcome or evidence is recorded, or the receipt still has an active sender. Review the tool receipt.',
};

@Component({
  selector: 'wa-reconciliation-queue',
  imports: [DatePipe, ExactUsd, ReconciliationForm, RouterLink, StatusPanel],
  templateUrl: './reconciliation-queue.html',
})
export class ReconciliationQueue implements OnInit {
  readonly project = input.required<ProjectRoute>();
  readonly kind = input.required<QueueKind>();
  private readonly api = inject(ReconciliationApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly state = signal<RequestState<ReconciliationItem[]>>({ status: 'loading' });
  protected readonly editing = signal<ReconciliationItem | null>(null);
  protected readonly pending = signal<ReconciliationIntent | null>(null);
  protected readonly last = signal<ReconciliationItem | null>(null);
  protected readonly sending = signal(false);
  protected readonly message = signal('');
  protected readonly error = signal('');

  ngOnInit(): void { void this.refresh(); }

  protected async refresh(): Promise<void> {
    if (this.sending() || !this.project().access.operate) return;
    this.editing.set(null);
    await this.read();
  }

  protected select(item: ReconciliationItem): void {
    this.message.set('');
    this.error.set('');
    this.last.set(null);
    this.editing.set(item);
  }

  protected stillListed(items: ReconciliationItem[], item: ReconciliationItem): boolean {
    return items.some(row => row.key === item.key);
  }

  protected async send(intent: ReconciliationIntent): Promise<void> {
    if (this.sending() || this.state().status !== 'ready' || !this.project().access.operate) return;
    const retry = this.pending() === intent;
    this.editing.set(null);
    this.sending.set(true);
    this.last.set(intent.item);
    this.pending.set(intent);
    this.message.set('');
    this.error.set('');

    try {
      const response = await firstValueFrom(this.api.submit(this.project().api, intent)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (this.destroy.destroyed) return;
      if (response.status === 204) {
        this.pending.set(null);
        this.message.set(this.kind() === 'models' ? 'Model usage settled.' : 'Tool attestation recorded.');
      } else {
        this.error.set('The response did not confirm this submission.');
      }
    } catch (error) {
      if (this.destroy.destroyed) return;
      const status = httpStatus(error);
      const unknown = status < 400 || status === 408 || status >= 500;
      if (!unknown && !(retry && [401, 403, 429].includes(status))) this.pending.set(null);
      this.error.set(problems[problemCode(error) ?? ''] ??
        commandProblem(error, 'The response did not confirm this submission.'));
    } finally {
      if (!this.destroy.destroyed) {
        await this.read();
        this.sending.set(false);
      }
    }
  }

  private async read(): Promise<void> {
    this.state.set({ status: 'loading' });
    const response = requestState<ReconciliationItem[]>(this.api.pending(this.project().api, this.kind()).pipe(timeout(15_000)));
    const result = await firstValueFrom(response.pipe(takeUntilDestroyed(this.destroy)), { defaultValue: null });
    if (!result) return;
    if (result.status === 'error' && (result.reason === 'denied' || result.reason === 'session')) {
      this.pending.set(null);
      this.last.set(null);
      this.message.set('');
      this.error.set('');
    }
    this.state.set(result);
  }
}
