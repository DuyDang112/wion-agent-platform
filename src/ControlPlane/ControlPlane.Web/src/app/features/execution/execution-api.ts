import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { forkJoin, of, switchMap } from 'rxjs';
import { JsonObject } from '../../shared/json-object';

export interface DeploymentSummary {
  deploymentId: string;
  digest: string;
  enabled: boolean;
  publishedAt: string;
}

// PublishedCatalog serializes the immutable manifest with PascalCase keys.
export interface DeploymentManifest {
  ModelVersionId: string;
  PriceVersionId: string;
  AgentModels?: { StepKey: string; ModelVersionId: string; PriceVersionId: string }[];
  SideEffectsDisabled: boolean;
  Plan?: {
    Name: string;
    Version: number;
    WorkflowVersionId: string;
    CompilerVersion: string;
    InputSchema: string;
    MaxCostUsd: number;
    MaxModelCalls: number;
    Nodes: { Id: string; Type: string; CapabilityVersionId: string | null }[];
  };
}

export interface DeploymentDetail { deployment: DeploymentSummary; manifest: DeploymentManifest }

export interface RunSummary {
  runId: string;
  deploymentId: string;
  status: string;
  limit: number;
  reserved: number;
  spent: number;
  revision: number;
  createdAt: string;
}

export interface RunSnapshot {
  runId: string;
  status: string;
  limit: number;
  reserved: number;
  spent: number;
  blocked: boolean;
  modelCalls: number;
  revision: number;
  result: { output: unknown | null; errorCode: string | null } | null;
}

export interface StepReceipt {
  nodeId: string;
  invocationId: string;
  attempt: number;
  state: string;
  capabilityVersionId: string | null;
  createdAt: string;
  finishedAt: string | null;
}

export interface ToolReceipt {
  nodeId: string;
  actionKey: string;
  capabilityVersion: string;
  handler: string;
  mutation: boolean;
  state: string;
  createdAt: string;
  reconciledOutcome: string | null;
}

export interface LedgerEntry {
  callId: string;
  eventType: string;
  reservedDelta: number;
  spentDelta: number;
  priceVersion: string;
  createdAt: string;
}

export interface RunDetail { run: RunSnapshot; steps: StepReceipt[]; tools: ToolReceipt[] }
export interface RunRequest { runId: string; deploymentId: string; budgetUsd: number; input: JsonObject }
interface RunAccepted { runId: string; deploymentId: string; statusUrl: string }

export function activeRun(status: string): boolean {
  return status === 'accepted' || status === 'running' || status === 'cancel_requested';
}

@Injectable({ providedIn: 'root' })
export class ExecutionApi {
  private readonly http = inject(HttpClient);

  deployments(root: string, offset: number, limit: number) {
    return this.http.get<DeploymentSummary[]>(`${root}/deployments`, { params: { offset, limit } });
  }

  deployment(root: string, id: string) { return this.http.get<DeploymentDetail>(`${root}/deployments/${id}`); }

  runs(root: string, offset: number, limit: number) {
    return this.http.get<RunSummary[]>(`${root}/runs`, { params: { offset, limit } });
  }

  admit(root: string, request: RunRequest) {
    return this.http.post<RunAccepted>(`${root}/runs`, request, { observe: 'response' });
  }

  run(root: string, id: string) { return this.http.get<RunSnapshot>(`${root}/runs/${id}`); }

  detail(root: string, id: string) {
    const path = `${root}/runs/${id}`;
    return this.run(root, id).pipe(switchMap(run => forkJoin({
      run: of(run), steps: this.http.get<StepReceipt[]>(`${path}/steps`), tools: this.http.get<ToolReceipt[]>(`${path}/tools`),
    })));
  }

  ledger(root: string, id: string, offset: number, limit: number) {
    return this.http.get<LedgerEntry[]>(`${root}/finops/runs/${id}/ledger`, { params: { offset, limit } });
  }

  output(root: string, id: string) { return this.http.get(`${root}/runs/${id}/output`, { responseType: 'text' }); }

  cancel(root: string, id: string, commandId: string) {
    return this.http.post<void>(`${root}/runs/${id}/cancel`, { commandId });
  }
}
