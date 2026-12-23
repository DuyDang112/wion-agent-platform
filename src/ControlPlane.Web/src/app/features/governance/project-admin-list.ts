import { computed, linkedSignal, signal, Signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Observable, of, startWith, switchMap, timeout } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { ProjectRoute } from '../../core/workspace/project-route';

export function projectAdminList<T>(
  project: Signal<ProjectRoute | null>,
  read: (api: string, offset: number, limit: number) => Observable<T[]>,
) {
  const pageSize = 20;
  const api = computed(() => {
    const scope = project();
    return scope?.access.admin ? scope.api : null;
  });
  const offset = linkedSignal({ source: api, computation: () => 0 });
  const attempt = signal(0);
  const query = computed(() => ({ api: api(), offset: offset(), attempt: attempt() }));
  const state = toSignal(toObservable(query).pipe(switchMap(({ api, offset }) => {
    if (!api) return of<RequestState<T[]>>({ status: 'error', reason: 'denied' });
    return requestState(read(api, offset, pageSize + 1).pipe(timeout(15_000)))
      .pipe(startWith<RequestState<T[]>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  return { pageSize, offset, state, reload: () => attempt.update(value => value + 1) };
}
