import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of, startWith, switchMap } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { ConsoleContext } from '../../core/workspace/console-context';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';

interface ModelVersion {
  id: string;
  model: { provider: string; model: string };
  enabled: boolean;
  revision: number;
}

@Component({ imports: [Icon, StatusPanel], templateUrl: './platform-page.html' })
export class PlatformPage {
  private readonly api = inject(HttpClient);
  protected readonly context = inject(ConsoleContext);
  protected readonly offset = signal(0);
  protected readonly pageSize = 20;
  private readonly query = computed(() => ({ viewer: this.context.data()?.viewer, offset: this.offset() }));

  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ viewer, offset }) => {
    if (!viewer) return of<RequestState<ModelVersion[]>>({ status: 'loading' });
    if (!viewer.platformAdmin) return of<RequestState<ModelVersion[]>>({ status: 'error', reason: 'denied' });
    return requestState(this.api.get<ModelVersion[]>('/v1/platform/model-versions', {
      params: { limit: this.pageSize + 1, offset },
    })).pipe(startWith<RequestState<ModelVersion[]>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });
}
