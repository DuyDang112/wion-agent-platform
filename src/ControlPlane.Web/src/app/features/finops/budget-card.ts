import { Component, computed, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom, Observable, startWith, switchMap, timeout } from 'rxjs';
import { httpStatus } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { TenantScope } from '../../core/workspace/tenant-route';
import { ExactUsd, budgetAmount, usdUnits } from '../../shared/usd';
import { StatusPanel } from '../../shared/ui/status-panel';
import { FinOpsApi, LifetimeBudget, MonthlyBudget } from './finops-api';
import { utcMonth } from './utc-month';

type Budget = LifetimeBudget | MonthlyBudget;

@Component({
  selector: 'wa-budget-card',
  imports: [ExactUsd, StatusPanel],
  templateUrl: './budget-card.html',
})
export class BudgetCard {
  readonly scope = input.required<TenantScope>();
  readonly month = input<string>();
  private readonly api = inject(FinOpsApi);
  private readonly destroy = inject(DestroyRef);
  private readonly attempts = signal(0);
  private readonly query = computed(() => ({ scope: this.scope(), month: this.month(), attempt: this.attempts() }));
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ scope, month }) =>
    requestState(this.read(scope, month).pipe(timeout(15_000)))
      .pipe(startWith<RequestState<Budget>>({ status: 'loading' })),
  )), { initialValue: { status: 'loading' } });

  protected readonly canEdit = computed(() => {
    const month = this.month();
    return this.scope().admin && (!month || (month >= utcMonth() && month <= utcMonth(24)));
  });
  protected readonly baseline = signal<Budget | null>(null);
  protected readonly latest = signal<Budget | null>(null);
  protected readonly reviewing = signal(false);
  protected readonly proposed = signal('');
  protected readonly unlimited = signal(false);
  protected readonly busy = signal(false);
  protected readonly notice = signal('');
  protected readonly error = signal('');

  constructor() {
    effect(() => {
      if (!this.canEdit()) {
        this.close();
        this.notice.set('');
      }
    });
  }

  protected reload(): void { this.attempts.update(value => value + 1); }

  protected edit(budget: Budget): void {
    if (!this.canEdit() || this.busy()) return;
    this.baseline.set(budget);
    this.unlimited.set(budget.limitUsd === null);
    this.proposed.set(budget.limitUsd ?? '');
    this.notice.set('');
    this.error.set('');
  }

  protected close(): void {
    this.baseline.set(null);
    this.latest.set(null);
    this.reviewing.set(false);
    this.proposed.set('');
    this.unlimited.set(false);
    this.error.set('');
  }

  protected async save(): Promise<void> {
    const budget = this.baseline();
    if (!budget || this.busy() || this.reviewing() || !this.canEdit()) return;
    const amount = this.unlimited() ? null : budgetAmount(this.proposed());
    if (amount === undefined || (amount === null && !('month' in budget))) {
      this.error.set('Enter a USD limit from 0 to 1,000,000,000 with up to eight decimal places.');
      return;
    }

    this.busy.set(true);
    this.error.set('');
    try {
      const request = 'month' in budget
        ? this.api.setMonthly(this.scope(), amount, budget)
        : this.api.setLifetime(this.scope(), amount!, budget);
      await this.request(request);
      if (!this.canShowResult()) return;
      this.close();
      this.notice.set('Budget limit saved.');
      this.reload();
    } catch (error) {
      if (!this.canShowResult()) return;
      const status = httpStatus(error);
      if (status === 403 || status === 422 || status === 429) {
        this.error.set(status === 403 ? 'The server denied this budget change.'
          : status === 422 ? 'Check the amount and the UTC month allowed for budget changes.'
          : 'Too many requests. Wait a moment and try again.');
      } else {
        this.reviewing.set(true);
        await this.review(amount, status === 409);
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected async readSaved(): Promise<void> {
    if (!this.canEdit() || this.busy()) return;
    this.busy.set(true);
    try {
      await this.review(undefined, false);
    } finally {
      this.busy.set(false);
    }
  }

  protected useSaved(): void {
    const latest = this.latest();
    if (!latest || this.busy()) return;
    this.baseline.set(latest);
    this.latest.set(null);
    this.reviewing.set(false);
    this.error.set('');
    this.reload();
  }

  private async review(proposed: string | null | undefined, conflict: boolean): Promise<void> {
    try {
      const latest = await this.request(this.read(this.scope(), this.month()));
      if (!this.canShowResult()) return;
      this.latest.set(latest);
      const belowUsage = proposed != null && usdUnits(proposed) < usdUnits(latest.spentUsd) + usdUnits(latest.reservedUsd);
      this.error.set(conflict && belowUsage ? 'The limit is below spent plus reserved usage.'
        : conflict ? 'The budget changed. Review the saved limit and usage before applying your edit.'
        : 'The update could not be confirmed. Review the saved limit and usage before trying again.');
    } catch {
      if (this.canShowResult()) this.error.set('The saved budget could not be loaded. Read it again before applying your edit.');
    }
  }

  private read(scope: TenantScope, month: string | undefined): Observable<Budget> {
    return month ? this.api.monthly(scope, month) : this.api.lifetime(scope);
  }

  private request<T>(request: Observable<T>): Promise<T> {
    return firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
  }

  private canShowResult(): boolean {
    return !this.destroy.destroyed && this.canEdit();
  }
}
