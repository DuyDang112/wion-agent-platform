import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, throwError } from 'rxjs';
import { ConsoleSession } from '../auth/console-session';

export const apiSessionInterceptor: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/v1/') || request.url.includes('\\')) return next(request);

  const session = inject(ConsoleSession);
  const token = session.token();
  if (!token) return throwError(() => new HttpErrorResponse({ status: 401 }));

  return next(request.clone({ setHeaders: { Authorization: `Bearer ${token}` } })).pipe(
    catchError((error: unknown) => {
      if (error instanceof HttpErrorResponse && error.status === 401) session.reject(token);
      return throwError(() => error);
    }),
  );
};
