import { HttpErrorResponse } from '@angular/common/http';
import { isObject, parseObject } from '../../shared/json-object';

export function httpStatus(error: unknown): number {
  return error instanceof HttpErrorResponse ? error.status : 0;
}

export function problemCode(error: unknown): string | undefined {
  const code = readProblem(error)?.['code'];
  return typeof code === 'string' ? code : undefined;
}

export function commandProblem(error: unknown, fallback: string): string {
  if (!(error instanceof HttpErrorResponse)) return fallback;
  const problem = readProblem(error);
  const detail = problem?.['detail'];
  if (problem?.['code'] === 'definition_rejected' && typeof detail === 'string') return detail.slice(0, 512);
  switch (error.status) {
    case 401: return 'Your session ended. Sign in again to continue.';
    case 403: return 'The server denied this action under the current project permissions or policy.';
    case 404: return 'This resource is unavailable in the current project.';
    case 409: return 'The saved revision, a pinned dependency, or the resource state changed.';
    case 422: return problem?.['code'] === 'yaml_rejected'
      ? 'The YAML did not match the WionAgent definition format.' : 'Check the definition, input, policy, and budget limits.';
    case 429: return 'Too many requests. Wait a moment and try again.';
    default: return fallback;
  }
}

function readProblem(error: unknown) {
  if (!(error instanceof HttpErrorResponse)) return null;
  const body: unknown = error.error;
  // Text reads preserve the definition source and receive problem JSON as text too.
  return typeof body === 'string' ? parseObject(body) : isObject(body) ? body : null;
}
