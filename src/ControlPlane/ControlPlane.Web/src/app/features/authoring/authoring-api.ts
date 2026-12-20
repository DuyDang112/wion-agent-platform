import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { JsonObject } from '../../shared/json-object';

export type DraftKind = 'agent' | 'workflow';

export interface DraftSummary {
  id: string;
  kind: DraftKind;
  name: string;
  revision: number;
  archived: boolean;
  publishedDeployment: string | null;
  publishedRevision: number | null;
  updatedAt: string;
}

export interface DraftPin { id: string; revision: number }

export interface WorkflowBundle {
  workflow: JsonObject;
  agents: JsonObject[];
  agentDrafts: DraftPin[];
  provider: string | null;
  modelVersionId: string | null;
}

export interface DraftDetail { draft: DraftSummary; definition: JsonObject | WorkflowBundle }

export interface CompilationPreview {
  workflowVersionId: string;
  compilerVersion: string;
  nodes: number;
  modelCallLimit: number;
  budgetLimit: number;
}

export interface ModelVersionOption {
  id: string;
  model: { provider: string; model: string; priceVersionId: string };
  effectiveEnabled: boolean;
}

@Injectable({ providedIn: 'root' })
export class AuthoringApi {
  private readonly http = inject(HttpClient);

  drafts(root: string, kind: DraftKind, offset = 0, limit = 50) {
    return this.http.get<DraftSummary[]>(`${root}/drafts`, { params: { kind, offset, limit } });
  }

  draft(root: string, id: string) { return this.http.get<DraftDetail>(`${root}/drafts/${id}`); }

  save(root: string, kind: DraftKind, id: string, expectedRevision: number, definition: JsonObject | WorkflowBundle) {
    return this.http.put<DraftPin>(`${root}/drafts/${kind}s`, { id, expectedRevision, definition });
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
    return this.http.get<WorkflowBundle>(`${root}/catalog/examples/${encodeURIComponent(name)}`);
  }

  importYaml(root: string, workflowYaml: string, agentYaml: string[], provider: string) {
    return this.http.post<WorkflowBundle>(`${root}/workflows/import-yaml`, { workflowYaml, agentYaml, provider });
  }

  models(root: string, offset = 0, limit = 50) {
    return this.http.get<ModelVersionOption[]>(`${root}/model-versions`, { params: { offset, limit } });
  }
}
