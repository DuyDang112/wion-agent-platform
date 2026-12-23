import { Component, computed, inject, input, signal } from '@angular/core';
import { forkJoin, of } from 'rxjs';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ProjectGovernanceApi, ProjectSettings } from '../governance/project-governance-api';
import { ModelIdentifiers } from './model-identifiers';
import { scopedPage } from '../../core/http/scoped-page';
import { injectTenantRoute, TenantScope } from '../../core/workspace/tenant-route';
import { ModelChangeResult, ModelToggle, modelToggleCommand } from './model-toggle';
import { ModelEntitlement, ModelsApi, Provider } from './models-api';

const providerFlags = {
  mock: 'allowMock', openai: 'allowOpenAi', anthropic: 'allowAnthropic', local: 'allowLocal',
} as const;

@Component({
  selector: 'wa-entitlement-list',
  imports: [ModelIdentifiers, ModelToggle, PageControls, StatusPanel],
  templateUrl: './model-entitlements-list.html',
})
export class ModelEntitlementsList {
  readonly scope = input.required<TenantScope>();
  private readonly api = inject(ModelsApi);
  private readonly governance = inject(ProjectGovernanceApi);
  private readonly access = computed(() => this.scope().read ? this.scope() : null);
  protected readonly result = signal<ModelChangeResult | null>(null);
  protected readonly list = scopedPage(this.access, (offset, limit) => {
    const scope = this.scope();
    return forkJoin({
      rows: this.api.entitlements(scope.api, offset, limit),
      settings: scope.project ? this.governance.settings(scope.api) : of(null),
    });
  });
  protected readonly toggle = modelToggleCommand(result => {
    this.result.set(result);
    this.list.reload();
  });

  protected providerAllowed(settings: ProjectSettings, provider: Provider): boolean {
    return settings[providerFlags[provider]] === true;
  }

  protected change(row: ModelEntitlement): void {
    const scope = this.scope();
    if (scope.admin) void this.toggle.apply(row, scope.api);
  }
}

@Component({
  imports: [Icon, ModelEntitlementsList, StatusPanel],
  template: `
    @if (route.scope(); as scope) {
      <header class="page-hero">
        <div><h1>{{ scope.project ? 'Project' : 'Organization' }} model entitlements</h1><p>{{ scope.name }}</p></div>
        <span class="hero-icon"><wa-icon name="layers" [size]="38" /></span>
      </header>
      @if (scope.read) {
        @for (current of [scope]; track current.api) { <wa-entitlement-list [scope]="current" /> }
      } @else {
        <wa-status-panel reason="denied" (retry)="route.refresh()" />
      }
    }
  `,
})
export class ModelEntitlementsPage {
  protected readonly route = injectTenantRoute();
}
