import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { forkJoin } from 'rxjs';
import { projectApi } from '../../core/routing/console-paths';

interface ProjectPolicy {
  admissionsEnabled: boolean;
  defaultProvider: string;
}

interface ProjectBudget {
  limitUsd: number;
  reservedUsd: number;
  spentUsd: number;
  blocked: boolean;
}

interface RecentRun {
  runId: string;
  status: string;
  spent: number;
  createdAt: string;
}

export interface ProjectOverview {
  policy: ProjectPolicy;
  budget: ProjectBudget;
  recentRuns: RecentRun[];
}

export interface ProjectOperations {
  activeRuns: number;
  pendingCommands: number;
  deadCommands: number;
  pendingModelCalls: number;
  oldestPendingCommand: string | null;
  oldestPendingModelCall: string | null;
  countsCapped: boolean;
}

@Injectable({ providedIn: 'root' })
export class ProjectApi {
  private readonly http = inject(HttpClient);

  overview(org: string, project: string) {
    const root = projectApi(org, project);
    return forkJoin({
      policy: this.http.get<ProjectPolicy>(`${root}/settings`),
      budget: this.http.get<ProjectBudget>(`${root}/finops/budget`),
      recentRuns: this.http.get<RecentRun[]>(`${root}/runs`, { params: { limit: 5 } }),
    });
  }

  operations(org: string, project: string) {
    return this.http.get<ProjectOperations>(`${projectApi(org, project)}/operations`);
  }
}
