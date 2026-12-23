import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map } from 'rxjs';
import { readDecimalJson } from '../../core/http/decimal-json';
import { TenantScope } from '../../core/workspace/tenant-route';

interface Usage {
  reservedUsd: string;
  spentUsd: string;
}

export interface LifetimeBudget extends Usage {
  limitUsd: string;
  blocked: boolean;
}

export interface MonthlyBudget extends Usage {
  month: string;
  limitUsd: string | null;
  revision: string;
}

interface MonthlyProjectCost extends Omit<MonthlyBudget, 'month'> {
  projectId: string;
  name: string;
}

interface AuditEntry {
  id: string;
  actor: string;
  action: string;
  targetId: string;
  revision: string | null;
  createdAt: string;
}

const exactFields = new Set(['limitUsd', 'reservedUsd', 'spentUsd', 'revision']);
const json = { headers: { 'Content-Type': 'application/json' } };

@Injectable({ providedIn: 'root' })
export class FinOpsApi {
  private readonly http = inject(HttpClient);

  lifetime(scope: Pick<TenantScope, 'api' | 'project'>) {
    return this.read<LifetimeBudget>(this.budgetPath(scope), {});
  }

  monthly(scope: TenantScope, month: string) {
    return this.read<MonthlyBudget>(this.monthlyPath(scope), { month });
  }

  allocation(org: string, month: string, offset: number, limit: number) {
    return this.read<MonthlyProjectCost[]>(`${org}/budget/monthly/projects`, { month, offset, limit });
  }

  audit(scope: TenantScope, offset: number, limit: number) {
    return this.read<AuditEntry[]>(`${scope.api}/audit`, { offset, limit });
  }

  setLifetime(scope: TenantScope, limit: string, expected: LifetimeBudget) {
    const body = `{"limitUsd":${limit},"expectedLimitUsd":${expected.limitUsd}}`;
    return this.http.put<void>(this.budgetPath(scope), body, json);
  }

  setMonthly(scope: TenantScope, limit: string | null, expected: MonthlyBudget) {
    const body = `{"month":${JSON.stringify(expected.month)},"limitUsd":${limit},"expectedRevision":${expected.revision}}`;
    return this.http.put<void>(this.monthlyPath(scope), body, json);
  }

  private budgetPath(scope: Pick<TenantScope, 'api' | 'project'>): string {
    return scope.api + (scope.project ? '/finops/budget' : '/budget');
  }

  private monthlyPath(scope: TenantScope): string {
    return scope.api + (scope.project ? '/finops/monthly' : '/budget/monthly');
  }

  private read<T>(path: string, params: Record<string, string | number>) {
    return this.http.get(path, { params, responseType: 'text' }).pipe(map(body => readDecimalJson<T>(body, exactFields)));
  }
}
