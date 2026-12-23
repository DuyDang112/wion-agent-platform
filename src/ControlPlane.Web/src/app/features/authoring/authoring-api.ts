import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { map } from 'rxjs';
import { JsonObject } from '../../shared/json-object';
import { compactJsonSource, jsonPropertySource } from '../../shared/json-source';

export type DraftKind = 'agent' | 'workflow';

export interface DraftSummary {
  id: string;
  kind: DraftKind | 'task';
  name: string;
  revision: number;
  archived: boolean;
  publishedDeployment: string | null;
  publishedRevision: number | null;
  updatedAt: string;
}

export interface DraftPin { id: string; revision: number }
export interface TaskVersionPin { versionId: string; digest: string }

export interface WorkflowBundle {
  workflow: JsonObject;
  agents: JsonObject[];
  agentDrafts: DraftPin[];
  provider: string | null;
  modelVersionId: string | null;
  taskVersions?: TaskVersionPin[] | null;
}

type DraftResponse = { draft: DraftSummary; definition: JsonObject | WorkflowBundle };
export type DraftDetail = DraftResponse & { definitionText: string };

export interface CompilationPreview {
  workflowVersionId: string;
  compilerVersion: string;
  nodes: number;
  modelCallLimit: number;
  budgetLimit: number;
}

export function draftWriteBody(id: string, expectedRevision: number, definition: string): string {
  return `{"id":${JSON.stringify(id)},"expectedRevision":${expectedRevision},"definition":${compactJsonSource(definition)}}`;
}

@Injectable({ providedIn: 'root' })
export class AuthoringApi {
  private readonly http = inject(HttpClient);

  drafts(root: string, kind: DraftSummary['kind'], offset = 0, limit = 50) {
    return this.http.get<DraftSummary[]>(`${root}/drafts`, { params: { kind, offset, limit } });
  }

  draft(root: string, id: string) {
    return this.http.get(`${root}/drafts/${id}`, { responseType: 'text' }).pipe(map((body): DraftDetail => ({
      ...JSON.parse(body) as DraftResponse,
      definitionText: jsonPropertySource(body, ['definition']),
    })));
  }

  save(root: string, kind: DraftKind, body: string) {
    return this.http.put<DraftPin>(`${root}/drafts/${kind}s`, body, {
      headers: { 'Content-Type': 'application/json' },
    });
  }

  archive(root: string, id: string, expectedRevision: number) {
    return this.http.delete<void>(`${root}/drafts/${id}`, { params: { expectedRevision } });
  }

  validate(root: string, id: string, expectedRevision: number) {
    return this.http.post<CompilationPreview>(`${root}/drafts/${id}/validate`, { expectedRevision });
  }

  publish(root: string, id: string, expectedRevision: number) {
    return this.http.post<{ deploymentId: string }>(`${root}/drafts/${id}/publish`, { expectedRevision });
  }

  examples(root: string) { return this.http.get<string[]>(`${root}/catalog/examples`); }

  example(root: string, name: string) {
    return this.http.get(`${root}/catalog/examples/${encodeURIComponent(name)}`, { responseType: 'text' });
  }

  importYaml(root: string, workflowYaml: string, agentYaml: string[], provider: string, taskVersions: TaskVersionPin[]) {
    return this.http.post(`${root}/workflows/import-yaml`, { workflowYaml, agentYaml, provider, taskVersions },
      { responseType: 'text' });
  }
}
