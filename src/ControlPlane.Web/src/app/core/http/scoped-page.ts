import { computed, linkedSignal, Signal, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { Observable, of, startWith, switchMap, timeout } from 'rxjs';
import { requestState, RequestState } from './request-state';

export function scopedPage<T>(
  access: Signal<unknown>,
  read: (offset: number, limit: number) => Observable<T>,
) {
  const pageSize = 12;
  const offset = linkedSignal({ source: () => !!access(), computation: () => 0 });
  const attempt = signal(0);
  const query = computed(() => ({ access: access(), offset: offset(), attempt: attempt() }));
  const state = toSignal(toObservable(query).pipe(switchMap(({ access, offset }) => {
    if (!access) return of<RequestState<T>>({ status: 'error', reason: 'denied' });
    return requestState(read(offset, pageSize + 1).pipe(timeout(15_000)))
      .pipe(startWith<RequestState<T>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  return { state, offset, pageSize, reload: () => attempt.update(value => value + 1) };
}
