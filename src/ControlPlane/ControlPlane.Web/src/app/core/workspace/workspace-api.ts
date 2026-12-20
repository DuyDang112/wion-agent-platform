import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { catchError, map, of, throwError } from 'rxjs';
import { organizationApi, projectApi } from '../routing/console-paths';

export interface DirectoryEntry {
  id: string;
  name: string;
  createdAt: string;
}

export interface ConsoleViewer {
  subject: string;
  displayName: string;
  platformAdmin: boolean;
}

export interface OrganizationAccess {
  organization: DirectoryEntry;
  admin: boolean;
}

export interface ProjectAccess {
  project: DirectoryEntry;
  read: boolean;
  edit: boolean;
  publish: boolean;
  operate: boolean;
  admin: boolean;
}

@Injectable({ providedIn: 'root' })
export class WorkspaceApi {
  private readonly http = inject(HttpClient);

  viewer() { return this.http.get<ConsoleViewer>('/v1/access'); }

  identityAdmin() {
    return this.http.get<unknown>('/v1/identity/me').pipe(
      map(() => true),
      catchError((error: unknown) => error instanceof HttpErrorResponse && error.status !== 401
        ? of(false) : throwError(() => error)),
    );
  }

  organizations(offset: number, limit: number) {
    return this.http.get<DirectoryEntry[]>('/v1/organizations', { params: { offset, limit } });
  }

  projects(org: string, offset: number, limit: number) {
    return this.http.get<DirectoryEntry[]>(`${organizationApi(org)}/projects`, { params: { offset, limit } });
  }

  organizationAccess(org: string) { return this.http.get<OrganizationAccess>(`${organizationApi(org)}/access`); }

  projectAccess(org: string, project: string) {
    return this.http.get<ProjectAccess>(`${projectApi(org, project)}/access`);
  }
}
