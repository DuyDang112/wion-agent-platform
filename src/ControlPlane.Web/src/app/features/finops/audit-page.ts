import { DatePipe } from '@angular/common';
import { Component, inject, input } from '@angular/core';
import { scopedPage } from '../../core/http/scoped-page';
import { injectTenantRoute, TenantScope } from '../../core/workspace/tenant-route';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { FinOpsApi } from './finops-api';

@Component({
  selector: 'wa-tenant-audit',
  imports: [DatePipe, PageControls, StatusPanel],
  templateUrl: './audit-list.html',
})
export class TenantAudit {
  readonly scope = input.required<TenantScope>();
  private readonly api = inject(FinOpsApi);
  protected readonly audit = scopedPage(this.scope, (offset, limit) => this.api.audit(this.scope(), offset, limit));
}

@Component({
  imports: [Icon, StatusPanel, TenantAudit],
  template: `
    @if (route.scope(); as scope) {
      <header class="page-hero">
        <div><h1>{{ scope.project ? 'Project audit' : 'Organization audit' }}</h1><p>{{ scope.name }}</p></div>
        <span class="hero-icon"><wa-icon name="shield" [size]="38" /></span>
      </header>
      @if (scope.read) {
        @for (current of [scope]; track current.api) { <wa-tenant-audit [scope]="current" /> }
      } @else {
        <wa-status-panel reason="denied" (retry)="route.refresh()" />
      }
    }
  `,
})
export class AuditPage {
  protected readonly route = injectTenantRoute();
}
