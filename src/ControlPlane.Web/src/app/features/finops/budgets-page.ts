import { Component, input, signal } from '@angular/core';
import { injectTenantRoute, TenantScope } from '../../core/workspace/tenant-route';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { BudgetCard } from './budget-card';
import { MonthlyAllocation } from './monthly-allocation';
import { parseMonth, utcMonth } from './utc-month';

@Component({
  selector: 'wa-scoped-budgets',
  imports: [BudgetCard, MonthlyAllocation],
  template: `
    <wa-budget-card [scope]="scope()" />
    <form class="panel feature-card month-selector" aria-label="Budget month"
      (submit)="$event.preventDefault(); selectMonth(monthInput.value)">
      <div class="field-actions">
        <label>Budget month (UTC)
          <input #monthInput type="month" required min="0001-01" max="9999-12" pattern="[0-9]{4}-(0[1-9]|1[0-2])"
            placeholder="YYYY-MM" [value]="month().slice(0, 7)" />
        </label>
        <button class="button" type="submit">View month</button>
      </div>
      @if (error()) { <p class="notice danger" role="alert">{{ error() }}</p> }
      <p>Showing {{ month().slice(0, 7) }} UTC</p>
    </form>
    @for (cycle of [month()]; track cycle) {
      <wa-budget-card [scope]="scope()" [month]="cycle" />
      @if (!scope().project) { <wa-monthly-allocation [scope]="scope()" [month]="cycle" /> }
    }
  `,
})
export class ScopedBudgets {
  readonly scope = input.required<TenantScope>();
  protected readonly month = signal(utcMonth());
  protected readonly error = signal('');

  protected selectMonth(value: string): void {
    const month = parseMonth(value);
    if (!month) {
      this.error.set('Enter a month in YYYY-MM format.');
      return;
    }
    this.error.set('');
    this.month.set(month);
  }
}

@Component({
  imports: [Icon, ScopedBudgets, StatusPanel],
  template: `
    @if (route.scope(); as scope) {
      <header class="page-hero">
        <div><h1>{{ scope.project ? 'Project FinOps' : 'Organization budget' }}</h1><p>{{ scope.name }}</p></div>
        <span class="hero-icon"><wa-icon name="wallet" [size]="38" /></span>
      </header>
      @if (scope.read) {
        @for (current of [scope]; track current.api) { <wa-scoped-budgets [scope]="current" /> }
      } @else {
        <wa-status-panel reason="denied" (retry)="route.refresh()" />
      }
    }
  `,
})
export class BudgetsPage {
  protected readonly route = injectTenantRoute();
}
