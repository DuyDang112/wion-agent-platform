import { computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { projectApi, projectRoute } from '../routing/console-paths';
import { ConsoleContext } from './console-context';
import { ProjectAccess } from './workspace-api';

export interface ProjectRoute {
  api: string;
  link: readonly string[];
  access: ProjectAccess;
}

export function injectProjectRoute() {
  const route = inject(ActivatedRoute);
  const params = toSignal(route.paramMap, { initialValue: route.snapshot.paramMap });
  const context = inject(ConsoleContext);
  const project = computed<ProjectRoute | null>(() => {
    const org = params().get('org')?.toLowerCase();
    const id = params().get('project')?.toLowerCase();
    const data = context.data();
    if (!org || !id || data?.organizationAccess?.organization.id !== org || data.projectAccess?.project.id !== id) return null;
    return { api: projectApi(org, id), link: projectRoute(org, id), access: data.projectAccess };
  }, { equal: (a, b) => a === b || (!!a && !!b && a.api === b.api && a.access.read === b.access.read &&
    a.access.edit === b.access.edit && a.access.publish === b.access.publish && a.access.operate === b.access.operate &&
    a.access.admin === b.access.admin && a.access.project.name === b.access.project.name) });

  return { project, id: computed(() => params().get('id')), refreshAccess: () => context.refresh() };
}
