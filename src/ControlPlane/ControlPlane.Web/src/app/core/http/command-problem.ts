import { HttpErrorResponse } from '@angular/common/http';

export function httpStatus(error: unknown): number {
  return error instanceof HttpErrorResponse ? error.status : 0;
}

export function commandProblem(error: unknown, fallback: string): string {
  if (!(error instanceof HttpErrorResponse)) return fallback;
  const problem = error.error as { code?: string; detail?: string } | null;
  if (problem?.code === 'definition_rejected' && typeof problem.detail === 'string') return problem.detail.slice(0, 512);
  switch (error.status) {
    case 401: return 'Your session ended. Sign in again to continue.';
    case 403: return 'The server denied this action under the current project permissions or policy.';
    case 404: return 'This resource is unavailable in the current project.';
    case 409: return 'The saved revision, a pinned dependency, or the resource state changed.';
    case 422: return problem?.code === 'yaml_rejected'
      ? 'The YAML did not match the WionAgent definition format.' : 'Check the definition, input, policy, and budget limits.';
    case 429: return 'Too many requests. Wait a moment and try again.';
    default: return fallback;
  }
}
