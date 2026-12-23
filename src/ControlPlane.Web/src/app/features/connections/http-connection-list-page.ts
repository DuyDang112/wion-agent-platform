import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { startWith, switchMap, timeout } from 'rxjs';
import { RequestState, requestState } from '../../core/http/request-state';
import { injectTenantRoute, TenantScope } from '../../core/workspace/tenant-route';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { HttpConnectionEditor } from './http-connection-editor';
import { connectionPageSize, HttpConnectionsApi, HttpConnectionSummary } from './http-connections-api';

@Component({
  selector: 'wa-http-connection-list',
  imports: [HttpConnectionEditor, PageControls, RouterLink, StatusPanel],
  templateUrl: './http-connection-list.html',
})
export class HttpConnectionList {
  readonly scope = input.required<TenantScope>();
  private readonly router = inject(Router);
  private readonly api = inject(HttpConnectionsApi);
  private readonly attempts = signal(0);
  protected readonly offset = signal(0);
  protected readonly pageSize = connectionPageSize;
  protected readonly editing = signal(false);
  private readonly request = computed(() => ({ api: this.scope().api, offset: this.offset(), attempt: this.attempts() }));
  protected readonly state = toSignal(toObservable(this.request).pipe(switchMap(({ api, offset }) =>
    requestState(this.api.list(api, offset).pipe(timeout(15_000)))
      .pipe(startWith<RequestState<HttpConnectionSummary[]>>({ status: 'loading' })),
  )), { initialValue: { status: 'loading' } });

  protected reload(): void { this.attempts.update(value => value + 1); }

  protected openPublished(id: string): void {
    this.editing.set(false);
    void this.router.navigateByUrl(this.scope().api.slice('/v1'.length) + '/connections/' + encodeURIComponent(id));
  }
}

@Component({
  imports: [HttpConnectionList, Icon, StatusPanel],
  template: `
    @if (route.scope(); as scope) {
      <header class="page-hero">
        <div><h1>HTTP Connections</h1><p>{{ scope.name }}</p></div>
        <span class="hero-icon"><wa-icon name="layers" [size]="38" /></span>
      </header>
      @if (scope.read) {
        @for (current of [scope]; track current.api) { <wa-http-connection-list [scope]="current" /> }
      } @else {
        <wa-status-panel reason="denied" (retry)="route.refresh()" />
      }
    }
  `,
})
export class HttpConnectionListPage {
  protected readonly route = injectTenantRoute();
}
