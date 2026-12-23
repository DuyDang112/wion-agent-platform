import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { organizationApi } from '../../core/routing/console-paths';

export interface CreateWorkspace {
  id: string;
  name: string;
  budgetUsd: string;
}

interface RenameWorkspace {
  name: string;
  expectedName: string;
}

@Injectable({ providedIn: 'root' })
export class DirectoryCommands {
  private readonly http = inject(HttpClient);

  create(org: string | undefined, { id, name, budgetUsd }: CreateWorkspace) {
    const path = org ? `${organizationApi(org)}/projects` : '/v1/organizations';
    // The validated decimal must reach the server without JavaScript number rounding.
    const body = `{"id":${JSON.stringify(id)},"name":${JSON.stringify(name)},"budgetUsd":${budgetUsd}}`;
    return this.http.post<{ id: string }>(path, body, {
      headers: { 'Content-Type': 'application/json' },
      observe: 'response',
    });
  }

  rename(path: string, request: RenameWorkspace) {
    return this.http.put<void>(path, request);
  }
}
