import { CurrencyPipe, DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map, of, startWith, switchMap } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { organizationRoute, projectRoute } from '../../core/routing/console-paths';
import { ConsoleContext } from '../../core/workspace/console-context';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ExactUsd } from '../../shared/usd';
import { WorkspaceForm } from '../directory/workspace-form';
import { RunStatusBadge } from '../execution/run-status-badge';
import { ProjectApi, ProjectOperations, ProjectOverview } from './project-api';

type ProjectView = { section: 'overview'; overview: ProjectOverview } | { section: 'operations'; operations: ProjectOperations };

@Component({
  imports: [CurrencyPipe, DatePipe, DecimalPipe, ExactUsd, Icon, RouterLink, RunStatusBadge, StatusPanel, WorkspaceForm],
  templateUrl: './project-page.html',
})
export class ProjectPage {
  private readonly api = inject(ProjectApi);
  private readonly context = inject(ConsoleContext);
  private readonly route = inject(ActivatedRoute);
  protected readonly operating = this.route.snapshot.data['section'] === 'operations';
  protected readonly workspace = this.context.data;
  protected readonly orgRoute = organizationRoute;
  protected readonly projectRoute = projectRoute;
  private readonly attempts = signal(0);
  private readonly query = computed(() => ({ workspace: this.workspace(), attempt: this.attempts() }));

  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ workspace }) => {
    const org = workspace?.organizationAccess?.organization.id;
    const project = workspace?.projectAccess;
    if (!org || !project) return of<RequestState<ProjectView>>({ status: 'loading' });
    if (this.operating ? !project.operate : !project.read) return of<RequestState<ProjectView>>({ status: 'error', reason: 'denied' });

    const request = this.operating
      ? this.api.operations(org, project.project.id).pipe(map(operations => ({ section: 'operations', operations }) as const))
      : this.api.overview(org, project.project.id).pipe(map(overview => ({ section: 'overview', overview }) as const));
    return requestState<ProjectView>(request).pipe(startWith<RequestState<ProjectView>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  protected retry(): void {
    this.context.refresh();
    this.attempts.update(attempt => attempt + 1);
  }
}
