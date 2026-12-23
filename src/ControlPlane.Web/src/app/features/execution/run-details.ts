import { CurrencyPipe, DatePipe, DOCUMENT } from '@angular/common';
import { afterRenderEffect, Component, computed, DestroyRef, effect, ElementRef, inject, input, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { defer, EMPTY, expand, filter, firstValueFrom, fromEvent, of, switchMap, take, timeout, timer } from 'rxjs';
import { commandProblem } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { ProjectRoute } from '../../core/workspace/project-route';
import { parseObject, prettyJson } from '../../shared/json-object';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ExactUsd } from '../../shared/usd';
import { activeRun, ExecutionApi, LedgerEntry, RunDetail } from './execution-api';
import { RunApprovals } from './run-approvals';
import { RunStatusBadge } from './run-status-badge';
import { RunStepTimeline } from './run-step-timeline';

@Component({
  selector: 'wa-run-details',
  imports: [CurrencyPipe, DatePipe, ExactUsd, Icon, PageControls, RouterLink, RunApprovals, RunStatusBadge,
    RunStepTimeline, StatusPanel],
  templateUrl: './run-details.html',
})
export class RunDetails {
  readonly project = input.required<ProjectRoute>();
  readonly runId = input.required<string>();
  private readonly api = inject(ExecutionApi);
  private readonly document = inject(DOCUMENT);
  private readonly destroy = inject(DestroyRef);
  private readonly fragment = toSignal(inject(ActivatedRoute).fragment);
  private readonly toolSection = viewChild<ElementRef<HTMLElement>>('toolSection');
  private readonly ledgerSection = viewChild<ElementRef<HTMLElement>>('ledgerSection');
  private readonly refreshes = signal(0);
  private readonly cancelId = crypto.randomUUID();
  protected readonly active = activeRun;
  protected readonly ledgerSize = 12;
  protected readonly ledgerOffset = signal(0);
  protected readonly busy = signal(false);
  protected readonly confirmation = signal(false);
  protected readonly notice = signal('');
  protected readonly error = signal('');
  protected readonly output = signal<string | null>(null);
  protected readonly polling = signal(true);

  protected readonly state = toSignal(toObservable(this.refreshes).pipe(switchMap(() => {
    const root = this.project().api;
    const id = this.runId();
    const read = () => requestState(this.api.detail(root, id).pipe(timeout(15_000)));
    this.polling.set(true);
    return read().pipe(expand((result, count) => {
      if (result.status !== 'ready' || !activeRun(result.value.run.status) || count >= 59) {
        this.polling.set(false);
        return EMPTY;
      }
      return timer(4_000).pipe(switchMap(() => this.whenVisible()), switchMap(read));
    }));
  })), { initialValue: { status: 'loading' } as RequestState<RunDetail> });

  private readonly ledgerQuery = computed(() => ({ state: this.state(), offset: this.ledgerOffset() }));
  protected readonly ledger = toSignal(toObservable(this.ledgerQuery).pipe(switchMap(({ state, offset }) => {
    if (state.status !== 'ready') return of<RequestState<LedgerEntry[]>>({ status: 'loading' });
    return requestState(this.api.ledger(this.project().api, state.value.run.runId, offset, this.ledgerSize + 1).pipe(timeout(15_000)));
  })), { initialValue: { status: 'loading' } });

  constructor() {
    effect(() => {
      const state = this.state();
      if (!this.project().access.operate || state.status !== 'ready' || state.value.run.status !== 'completed') this.output.set(null);
    });
    afterRenderEffect(() => {
      const fragment = this.fragment();
      const target = fragment === 'tool-receipts' ? this.toolSection() :
        fragment === 'usage-ledger' ? this.ledgerSection() : undefined;
      target?.nativeElement.focus({ preventScroll: true });
      target?.nativeElement.scrollIntoView();
    });
  }

  protected refresh(): void { this.refreshes.update(count => count + 1); }

  protected async loadOutput(): Promise<void> {
    const state = this.state();
    if (this.busy() || !this.project().access.operate || state.status !== 'ready' || state.value.run.status !== 'completed' || !state.value.run.result?.output) return;
    this.busy.set(true);
    this.error.set('');
    try {
      const output = await firstValueFrom(this.api.output(this.project().api, this.runId()).pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed && this.project().access.operate) this.output.set(prettyJson(parseObject(output) ?? output));
    } catch (error) {
      if (!this.destroy.destroyed) this.error.set(commandProblem(error, 'Could not load the accepted output.'));
    } finally { this.busy.set(false); }
  }

  protected async cancel(): Promise<void> {
    const state = this.state();
    if (this.busy() || !this.project().access.operate || state.status !== 'ready' ||
        (state.value.run.status !== 'accepted' && state.value.run.status !== 'running')) return;
    this.confirmation.set(false);
    this.busy.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      await firstValueFrom(this.api.cancel(this.project().api, this.runId(), this.cancelId).pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) this.notice.set('Cancellation request committed. The run status shows when it takes effect.');
    } catch (error) {
      if (!this.destroy.destroyed) this.error.set(commandProblem(error, 'Cancellation could not be confirmed. Refresh the run before retrying.'));
    } finally {
      this.busy.set(false);
      if (!this.destroy.destroyed) this.refresh();
    }
  }

  private whenVisible() {
    return defer(() => this.document.hidden
      ? fromEvent(this.document, 'visibilitychange').pipe(filter(() => !this.document.hidden), take(1)) : of(null));
  }
}
