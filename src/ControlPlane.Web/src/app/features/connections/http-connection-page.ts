import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map, startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { injectTenantRoute, TenantScope } from '../../core/workspace/tenant-route';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ConnectionChange, HttpConnectionControls } from './http-connection-controls';
import { connectionPageSize, HttpConnectionsApi } from './http-connections-api';
import { HttpOperationList } from './http-operation-list';

@Component({
  selector: 'wa-http-connection-detail',
  imports: [HttpConnectionControls, HttpOperationList, PageControls, StatusPanel],
  templateUrl: './http-connection-detail.html',
})
export class HttpConnectionDetail {
  readonly scope = input.required<TenantScope>();
  readonly path = input.required<string>();
  private readonly api = inject(HttpConnectionsApi);
  private readonly attempts = signal(0);
  protected readonly offset = signal(0);
  protected readonly pageSize = connectionPageSize;
  protected readonly selectedId = signal('');
  protected readonly change = signal<ConnectionChange | null>(null);
  private readonly request = computed(() => ({ path: this.path(), offset: this.offset(), attempt: this.attempts() }));
  protected readonly state = toSignal(toObservable(this.request).pipe(switchMap(({ path, offset }) =>
    requestState(this.api.versions(path, offset).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const)),
  )), { initialValue: { status: 'loading' } });
  protected readonly selected = computed(() => {
    const state = this.state();
    return state.status === 'ready' ? state.value.versions.find(version => version.versionId === this.selectedId()) : undefined;
  });

  protected reload(): void { this.attempts.update(value => value + 1); }

  protected page(offset: number): void {
    this.selectedId.set('');
    this.offset.set(offset);
  }

  protected changed(change: ConnectionChange): void {
    this.change.set(change);
    this.reload();
  }
}

@Component({
  imports: [HttpConnectionDetail, RouterLink, StatusPanel],
  template: `
    @if (route.scope(); as scope) {
      <header class="page-hero">
        <div><h1>HTTP Connection</h1><p>{{ scope.name }}</p></div>
        <a class="button" routerLink="..">HTTP Connections</a>
      </header>
      @if (scope.read) {
        @for (path of [scope.api + '/connections/' + id()]; track path) {
          <wa-http-connection-detail [scope]="scope" [path]="path" />
        }
      } @else {
        <wa-status-panel reason="denied" (retry)="route.refresh()" />
      }
    }
  `,
})
export class HttpConnectionPage {
  protected readonly route = injectTenantRoute();
  private readonly activated = inject(ActivatedRoute);
  protected readonly id = toSignal(this.activated.paramMap.pipe(
    map(params => encodeURIComponent(params.get('id') ?? '')),
  ), { initialValue: encodeURIComponent(this.activated.snapshot.paramMap.get('id') ?? '') });
}
