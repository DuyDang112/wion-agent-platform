import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import type { DraftPin, TaskVersionPin } from '../authoring/authoring-api';

export const taskPageSize = 50;
export const taskKinds = ['http', 'rule', 'decision', 'transform', 'validation'] as const;

export interface TaskDefinition {
  apiVersion: string;
  name: string;
  version: number;
  kind: string;
  inputSchema: string;
  outputSchema: string;
  spec: TaskDefinitionSpec;
  agentExposure?: { enabled: boolean } | null;
}

interface TaskDefinitionSpec {
  connectionRef?: string | null;
  operationRef?: string | null;
  pathParameters?: Record<string, string> | null;
  queryParameters?: Record<string, string> | null;
  bodyFields?: Record<string, string> | null;
  toolRef?: string | null;
  expression?: TaskExpression | null;
  copyFields?: Record<string, string> | null;
  onTrue?: Record<string, unknown> | null;
  onFalse?: Record<string, unknown> | null;
  hitPolicy?: string | null;
  rows?: { expression: TaskExpression; values: Record<string, unknown> }[] | null;
  default?: Record<string, unknown> | null;
  failOnNoMatch?: boolean | null;
  literals?: Record<string, unknown> | null;
}

interface TaskExpression {
  all?: TaskExpression[];
  any?: TaskExpression[];
  not?: TaskExpression;
  field?: string;
  operator?: string;
  value?: unknown;
}

export interface TaskPublication extends TaskVersionPin {
  reference: string;
}

export interface TaskVersion extends TaskPublication {
  taskId: string;
  kind: string;
  enabled: boolean;
  permissionRevision: number;
}

@Injectable({ providedIn: 'root' })
export class TasksApi {
  private readonly http = inject(HttpClient);

  versions(root: string, offset: number, taskId?: string) {
    const path = taskId ? `/tasks/${encodeURIComponent(taskId)}/versions` : '/tasks';
    return this.http.get<TaskVersion[]>(root + path, { params: { offset, limit: taskPageSize } });
  }

  importYaml(root: string, taskYaml: string) {
    return this.http.post<TaskDefinition>(root + '/tasks/import-yaml', { taskYaml });
  }

  validate(root: string, definition: TaskDefinition) {
    return this.http.post<TaskPublication>(root + '/tasks/validate', definition);
  }

  save(root: string, id: string, expectedRevision: number, definition: TaskDefinition) {
    return this.http.post<DraftPin>(root + '/tasks/drafts', { id, expectedRevision, definition });
  }

  publish(root: string, id: string, expectedRevision: number) {
    return this.http.post<TaskPublication>(`${root}/tasks/${encodeURIComponent(id)}/publish`, { expectedRevision });
  }

  permission(root: string, row: TaskVersion, enabled: boolean) {
    return this.http.put<{ revision: number }>(`${root}/tasks/versions/${encodeURIComponent(row.versionId)}/permission`, {
      expectedRevision: row.permissionRevision,
      enabled,
    });
  }
}
