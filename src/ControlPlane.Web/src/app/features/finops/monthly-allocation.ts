import { Component, inject, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { scopedPage } from '../../core/http/scoped-page';
import { projectRoute } from '../../core/routing/console-paths';
import { TenantScope } from '../../core/workspace/tenant-route';
import { ExactUsd } from '../../shared/usd';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { FinOpsApi } from './finops-api';

@Component({
  selector: 'wa-monthly-allocation',
  imports: [ExactUsd, PageControls, RouterLink, StatusPanel],
  template: `
    <section aria-labelledby="allocation-title">
      <h2 id="allocation-title" class="section-title">Monthly costs by project</h2>
      @let result = costs.state();
      @switch (result.status) {
        @case ('loading') { <wa-status-panel loadingLabel="Loading project costs…" /> }
        @case ('error') { <wa-status-panel [reason]="result.reason" (retry)="costs.reload()" /> }
        @case ('ready') {
          <div class="panel">
            @if (!result.value.length) {
              <div class="directory-empty"><p>No projects on this page.</p></div>
            } @else {
              <div class="table-scroll finops-table" tabindex="0" role="region" aria-label="Monthly costs by project table">
                <table>
                  <thead><tr><th scope="col">Project</th><th scope="col">Monthly cap</th><th scope="col">Spent</th>
                    <th scope="col">Reserved</th><th scope="col">Revision</th></tr></thead>
                  <tbody>
                    @for (row of result.value.slice(0, costs.pageSize); track row.projectId) {
                      <tr>
                        <th scope="row"><a [routerLink]="[...projectRoute(scope().orgId, row.projectId), 'finops']">{{ row.name }}</a></th>
                        <td>{{ row.limitUsd === null ? 'No monthly cap' : (row.limitUsd | exactUsd) }}</td>
                        <td>{{ row.spentUsd | exactUsd }}</td><td>{{ row.reservedUsd | exactUsd }}</td><td>{{ row.revision }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            }
            @if (costs.offset() || result.value.length > costs.pageSize) {
              <wa-page-controls [offset]="costs.offset()" [pageSize]="costs.pageSize"
                [hasMore]="result.value.length > costs.pageSize" (change)="costs.offset.set($event)" />
            }
          </div>
        }
      }
    </section>
  `,
})
export class MonthlyAllocation {
  readonly scope = input.required<TenantScope>();
  readonly month = input.required<string>();
  private readonly api = inject(FinOpsApi);
  protected readonly projectRoute = projectRoute;
  protected readonly costs = scopedPage(this.scope, (offset, limit) =>
    this.api.allocation(this.scope().api, this.month(), offset, limit));
}
