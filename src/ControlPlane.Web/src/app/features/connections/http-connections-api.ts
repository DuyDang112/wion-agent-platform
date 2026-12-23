import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { httpStatus, problemCode } from '../../core/http/command-problem';

export const connectionPageSize = 50;

export interface HttpConnectionDefinition {
  apiVersion: string;
  name: string;
  version: number;
  kind: string;
  origin: string;
  authentication: {
    type: string;
    credentialRef?: string | null;
    audience?: string | null;
    scopes?: string[] | null;
  };
  operations: HttpOperationDefinition[];
}

export interface HttpOperationDefinition {
  name: string;
  version: number;
  method: string;
  pathTemplate: string;
  requiredPathParameters: string[];
  queryParameters: string[];
  bodySchema?: string | null;
  inputSchema: string;
  outputSchema: string;
  readOnly: boolean | null;
  timeoutSeconds: number;
  idempotencyProfile?: string | null;
}

export interface HttpConnectionSummary {
  id: string;
  name: string;
  enabled: boolean;
  revision: number;
  hasCredential: boolean;
}

export interface HttpConnectionVersion {
  versionId: string;
  version: number;
  digest: string;
  origin: string;
  authenticationType: string;
}

interface HttpConnectionVersionsPage {
  connection: HttpConnectionSummary;
  credentialVersionId: string | null;
  versions: HttpConnectionVersion[];
  hasMore: boolean;
}

export interface HttpOperationVersion {
  versionId: string;
  name: string;
  version: number;
  digest: string;
}

interface HttpOperationVersionsPage {
  operations: HttpOperationVersion[];
  hasMore: boolean;
}

interface HttpConnectionPublication {
  connectionId: string;
  connectionVersionId: string;
  digest: string;
  revision: number;
}

interface HttpOperationPublication {
  versionId: string;
  digest: string;
}

interface CredentialChange {
  connectionVersionId: string;
  expectedRevision: number;
  secret: string | null;
  clientId?: string;
}

export function connectionProblem(error: unknown, conflict: string, fallback: string): string {
  if (problemCode(error) === 'http_origin_denied') return 'Use an HTTP origin approved by your operator.';
  if (problemCode(error) === 'yaml_rejected') return 'The YAML did not match the WionAgent connection format.';
  switch (httpStatus(error)) {
    case 401: return 'Your session ended. Sign in again to continue.';
    case 403: return 'The server denied this action under the current project permissions or policy.';
    case 404: return 'The selected connection or version is unavailable in this project.';
    case 409: return conflict;
    case 413: return 'The declaration exceeds the API request size limit.';
    case 400:
    case 422: return 'The server rejected the input. Check the declared fields and values.';
    default: return fallback;
  }
}

@Injectable({ providedIn: 'root' })
export class HttpConnectionsApi {
  private readonly http = inject(HttpClient);

  list(scope: string, offset: number) {
    return this.http.get<HttpConnectionSummary[]>(scope + '/connections', {
      params: { offset, limit: connectionPageSize },
    });
  }

  versions(path: string, offset: number) {
    return this.http.get<HttpConnectionVersionsPage>(path + '/versions', {
      params: { offset, limit: connectionPageSize },
    });
  }

  operations(path: string, versionId: string, offset: number) {
    return this.http.get<HttpOperationVersionsPage>(`${path}/versions/${encodeURIComponent(versionId)}/operations`, {
      params: { offset, limit: connectionPageSize },
    });
  }

  importYaml(scope: string, connectionYaml: string) {
    return this.http.post<HttpConnectionDefinition>(scope + '/connections/import-yaml', { connectionYaml });
  }

  publishConnection(scope: string, definition: HttpConnectionDefinition) {
    return this.http.post<HttpConnectionPublication>(scope + '/connections', definition);
  }

  publishOperation(path: string, connectionVersionId: string, operation: HttpOperationDefinition) {
    return this.http.post<HttpOperationPublication>(path + '/operations/publish', { connectionVersionId, operation });
  }

  setState(path: string, expectedRevision: number, enabled: boolean) {
    return this.http.put<{ revision: number }>(path + '/state', { expectedRevision, enabled });
  }

  changeCredential(path: string, request: CredentialChange) {
    return this.http.put<{ revision: number }>(path + '/credential', request);
  }
}
