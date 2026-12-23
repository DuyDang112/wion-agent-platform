import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export const projectPermissions = ['read', 'edit', 'publish', 'operate'] as const;
export type ProjectPermission = typeof projectPermissions[number];

interface SetRole {
  name: string;
  permissions: readonly ProjectPermission[];
  expectedRevision: number;
}

export interface CustomRole {
  id: string;
  name: string;
  permissions: ProjectPermission[];
  revision: number;
}

export interface RoleBinding {
  subject: string;
  roleId: string | null;
}

export interface CreateServiceAccount {
  id: string;
  name: string;
  roleId: string;
  lifetimeDays: number;
}

interface ChangeServiceAccount {
  expectedRevision: number;
  lifetimeDays: number;
}

export interface ServiceAccount {
  id: string;
  name: string;
  roleId: string;
  revision: number;
  enabled: boolean;
  expiresAt: string;
}

export interface IssuedAccount {
  account: ServiceAccount;
  token: string;
}

export interface ProjectSettings {
  revision: number;
  admissionsEnabled: boolean;
  allowMock: boolean;
  allowOpenAi: boolean;
  allowAnthropic: boolean;
  allowLocal: boolean;
  defaultProvider: string;
  allowMutations: boolean;
  maxRunBudgetUsd: number;
  maxActiveRuns: number;
}

@Injectable({ providedIn: 'root' })
export class ProjectGovernanceApi {
  private readonly http = inject(HttpClient);

  roles(scope: string, offset: number, limit: number) {
    return this.http.get<CustomRole[]>(`${scope}/governance/roles`, { params: { offset, limit } });
  }

  setRole(scope: string, id: string, request: SetRole) {
    return this.http.put<CustomRole>(`${scope}/governance/roles/${encodeURIComponent(id)}`, request);
  }

  bindings(scope: string, offset: number, limit: number) {
    return this.http.get<RoleBinding[]>(`${scope}/governance/role-bindings`, { params: { offset, limit } });
  }

  setBinding(scope: string, request: RoleBinding) {
    return this.http.put<void>(`${scope}/governance/role-bindings`, request);
  }

  accounts(scope: string, offset: number, limit: number) {
    return this.http.get<ServiceAccount[]>(`${scope}/governance/service-accounts`, { params: { offset, limit } });
  }

  createAccount(scope: string, request: CreateServiceAccount) {
    return this.http.post<IssuedAccount>(`${scope}/governance/service-accounts`, request);
  }

  rotateAccount(scope: string, id: string, request: ChangeServiceAccount) {
    return this.http.post<IssuedAccount>(`${scope}/governance/service-accounts/${encodeURIComponent(id)}/rotate`, request);
  }

  revokeAccount(scope: string, id: string, expectedRevision: number) {
    return this.http.post<ServiceAccount>(`${scope}/governance/service-accounts/${encodeURIComponent(id)}/revoke`, {
      expectedRevision, lifetimeDays: 0,
    });
  }

  settings(scope: string) {
    return this.http.get<ProjectSettings>(`${scope}/settings`);
  }

  setSettings(scope: string, request: ProjectSettings) {
    return this.http.put<ProjectSettings>(`${scope}/settings`, request);
  }
}
