import { Component, computed, DestroyRef, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom, map, of, startWith, switchMap, timeout } from 'rxjs';
import { httpStatus } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { injectTenantRoute, TenantScope } from '../../core/workspace/tenant-route';
import { ModelsApi, ProviderMetadata, providers } from './models-api';

@Component({
  selector: 'wa-organization-provider-list',
  imports: [StatusPanel],
  templateUrl: './organization-provider-list.html',
})
export class OrganizationProviderList {
  readonly scope = input.required<TenantScope>();
  private readonly api = inject(ModelsApi);
  private readonly destroy = inject(DestroyRef);
  private readonly attempts = signal(0);
  private readonly query = computed(() => ({ scope: this.scope(), attempt: this.attempts() }));
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ scope }) => {
    if (!scope.admin) return of<RequestState<ProviderMetadata[]>>({ status: 'error', reason: 'denied' });
    return requestState(this.api.providers(scope.api).pipe(timeout(15_000), map(rows => providers.map(provider =>
      rows.find(row => row.provider === provider) ?? { provider, enabled: false, hasCredential: false, revision: 0 },
    )))).pipe(startWith<RequestState<ProviderMetadata[]>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  protected readonly edit = signal<{ row: ProviderMetadata; enabled: boolean } | null>(null);
  protected readonly busy = signal(false);
  protected readonly notice = signal('');
  protected readonly error = signal('');

  protected open(row: ProviderMetadata, enabled: boolean): void {
    this.edit.set({ row, enabled });
    this.notice.set('');
    this.error.set('');
  }

  protected reload(): void { this.attempts.update(value => value + 1); }

  protected async apply(secret: HTMLInputElement | undefined): Promise<void> {
    const edit = this.edit();
    if (!edit || !this.scope().admin || this.busy()) return;
    const apiKey = secret ? secret.value : null;
    if (secret) secret.value = '';
    if (secret && !apiKey?.trim()) {
      this.error.set('Enter the provider API key.');
      return;
    }

    this.edit.set(null);
    this.error.set('');
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.changeProvider(this.scope().api, edit.row, edit.enabled, apiKey)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) this.notice.set('Provider updated.');
    } catch (error) {
      if (this.destroy.destroyed) return;
      const status = httpStatus(error);
      this.error.set(status === 409 ? 'The provider revision changed. Review the refreshed metadata before trying again.'
        : status === 403 ? 'The server denied organization provider administration.'
        : status === 422 ? 'The server rejected the provider or credential.'
        : 'The change could not be confirmed. Check provider metadata before trying again.');
    } finally {
      this.busy.set(false);
      if (!this.destroy.destroyed) this.reload();
    }
  }
}

@Component({
  imports: [Icon, OrganizationProviderList, StatusPanel],
  template: `
    @if (route.scope(); as scope) {
      <header class="page-hero">
        <div><h1>Organization providers</h1><p>{{ scope.name }}</p></div>
        <span class="hero-icon"><wa-icon name="shield" [size]="38" /></span>
      </header>
      @if (scope.admin) {
        @for (current of [scope]; track current.api) { <wa-organization-provider-list [scope]="current" /> }
      } @else {
        <wa-status-panel reason="denied" (retry)="route.refresh()" />
      }
    }
  `,
})
export class OrganizationProvidersPage {
  protected readonly route = injectTenantRoute();
}
