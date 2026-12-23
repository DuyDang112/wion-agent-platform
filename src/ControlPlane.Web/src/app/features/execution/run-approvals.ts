import { DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { filter, firstValueFrom, map, merge, startWith, Subject, switchMap, tap, timeout } from 'rxjs';
import { commandProblem, httpStatus } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { ProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ApprovalDecision, ApprovalGate, ExecutionApi, RunDetail } from './execution-api';

interface DecisionIntent {
  nodeId: string;
  request: ApprovalDecision;
}

@Component({
  selector: 'wa-run-approvals', imports: [DatePipe, StatusPanel], templateUrl: './run-approvals.html',
})
export class RunApprovals {
  readonly project = input.required<ProjectRoute>();
  readonly runId = input.required<string>();
  readonly runState = input.required<RequestState<RunDetail>>();
  private readonly api = inject(ExecutionApi);
  private readonly destroy = inject(DestroyRef);
  private readonly refreshes = new Subject<void>();
  protected readonly pending = signal<DecisionIntent | null>(null);
  protected readonly busy = signal(false);
  protected readonly retryable = signal(false);
  protected readonly error = signal('');

  protected readonly state = toSignal(merge(
    toObservable(this.runState).pipe(filter(state => state.status === 'ready'), map(() => false)),
    this.refreshes.pipe(map(() => true)),
  ).pipe(switchMap(showLoading => {
    const read = requestState(this.api.approvals(this.project().api, this.runId()).pipe(timeout(15_000))).pipe(
      tap(result => this.checkDecision(result)),
    );
    return showLoading ? read.pipe(startWith<RequestState<ApprovalGate[]>>({ status: 'loading' })) : read;
  })), { initialValue: { status: 'loading' } });

  constructor() {
    effect(() => {
      if (!this.project().access.operate) {
        this.pending.set(null);
        this.retryable.set(false);
        this.error.set('');
      }
    });
  }

  protected refresh(): void { this.refreshes.next(); }

  protected decide(nodeId: string, decision: ApprovalDecision['decision']): void {
    if (this.pending() || !this.canSend(nodeId)) return;
    void this.send({ nodeId, request: { commandId: crypto.randomUUID(), decision } });
  }

  protected retryDecision(): void {
    const intent = this.pending();
    if (intent && this.retryable() && this.canSend(intent.nodeId)) void this.send(intent);
  }

  private canSend(nodeId: string): boolean {
    const result = this.state();
    return !this.busy() && this.project().access.operate && result.status === 'ready' &&
      result.value.some(gate => gate.nodeId === nodeId && gate.state === 'pending');
  }

  private async send(intent: DecisionIntent): Promise<void> {
    const retry = this.pending() === intent;
    this.pending.set(intent);
    this.busy.set(true);
    this.retryable.set(false);
    this.error.set('');
    try {
      await firstValueFrom(this.api.decideApproval(this.project().api, this.runId(), intent.nodeId, intent.request)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
    } catch (error) {
      if (this.destroy.destroyed || this.pending() !== intent) return;
      const status = httpStatus(error);
      const unknown = status < 400 || status === 408 || status >= 500;
      const keepIntent = unknown || (retry && [401, 403, 429].includes(status));
      if (!keepIntent) this.pending.set(null);
      this.retryable.set(keepIntent);
      this.error.set(status === 409
        ? 'The server declined this decision because the gate changed or is no longer open.'
        : commandProblem(error, 'The decision could not be confirmed.'));
    } finally {
      this.busy.set(false);
      if (!this.destroy.destroyed) this.refresh();
    }
  }

  private checkDecision(result: RequestState<ApprovalGate[]>): void {
    const intent = this.pending();
    if (!intent || this.busy() || result.status !== 'ready') return;
    const gate = result.value.find(gate => gate.nodeId === intent.nodeId);
    if (gate?.commandId === intent.request.commandId && gate.decision === intent.request.decision) {
      this.error.set('');
    } else if (gate?.state === 'pending') {
      return;
    } else {
      this.error.set('The gate closed before this decision could be confirmed.');
    }
    this.pending.set(null);
    this.retryable.set(false);
  }
}
