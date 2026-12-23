import { computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { organizationApi, projectApi } from '../routing/console-paths';
import { ConsoleContext } from './console-context';

export interface TenantScope {
  api: string;
  orgId: string;
  name: string;
  project: boolean;
  read: boolean;
  admin: boolean;
}

export function injectTenantRoute() {
  const context = inject(ConsoleContext);
  const route = inject(ActivatedRoute);
  const params = toSignal(route.paramMap, { initialValue: route.snapshot.paramMap });
  const scope = computed<TenantScope | null>(() => {
    const org = params().get('org')?.toLowerCase();
    const project = params().get('project')?.toLowerCase();
    const access = context.data();
    const organization = access?.organizationAccess;
    if (!org || organization?.organization.id !== org) return null;
    if (project) {
      const grant = access?.projectAccess;
      if (grant?.project.id !== project) return null;
      return { api: projectApi(org, project), orgId: org, name: grant.project.name, project: true, read: grant.read, admin: grant.admin };
    }
    if (access?.projectAccess) return null;
    return {
      api: organizationApi(org), orgId: org, name: organization.organization.name,
      project: false, read: organization.admin, admin: organization.admin,
    };
  });
  return { scope, refresh: () => context.refresh() };
}
