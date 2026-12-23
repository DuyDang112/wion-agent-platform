import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export const organizationRoles = ['admin', 'member'] as const;
export const projectRoles = ['admin', 'reader', 'editor', 'publisher', 'operator'] as const;
export type MembershipRole = typeof organizationRoles[number] | typeof projectRoles[number];

export interface MembershipEntry {
  subject: string;
  role: MembershipRole;
}

@Injectable({ providedIn: 'root' })
export class MembershipApi {
  private readonly http = inject(HttpClient);

  list(scope: string, offset: number, limit: number) {
    return this.http.get<MembershipEntry[]>(`${scope}/members`, { params: { offset, limit } });
  }

  set(scope: string, subject: string, role: MembershipRole | null) {
    return this.http.put<void>(`${scope}/members`, { subject, role });
  }
}
