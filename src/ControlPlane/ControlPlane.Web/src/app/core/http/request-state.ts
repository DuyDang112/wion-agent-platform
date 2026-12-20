import { HttpErrorResponse } from '@angular/common/http';
import { catchError, map, Observable, of } from 'rxjs';

export type RequestFailure = 'session' | 'denied' | 'missing' | 'busy' | 'unavailable';

export type RequestState<T> =
  | { status: 'loading' }
  | { status: 'ready'; value: T }
  | { status: 'error'; reason: RequestFailure };

export function requestState<T>(response: Observable<T>): Observable<RequestState<T>> {
  return response.pipe(
    map(value => ({ status: 'ready', value }) as const),
    catchError((error: unknown) => of({ status: 'error', reason: failureReason(error) } as const)),
  );
}

function failureReason(error: unknown): RequestFailure {
  const status = error instanceof HttpErrorResponse ? error.status : undefined;
  switch (status) {
    case 401: return 'session';
    case 403: return 'denied';
    case 404: return 'missing';
    case 429: return 'busy';
    default: return 'unavailable';
  }
}
