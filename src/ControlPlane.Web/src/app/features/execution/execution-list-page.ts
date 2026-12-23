import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, computed, ElementRef, inject, linkedSignal, signal, viewChild } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map, of, switchMap } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { DeploymentSummary, ExecutionApi, RunFilters, RunSummary } from './execution-api';
import { RunFilterForm } from './run-filter-form';
import { RunStatusBadge } from './run-status-badge';

type ExecutionList = { section: 'deployments'; rows: DeploymentSummary[] } | { section: 'runs'; rows: RunSummary[] };

@Component({
  imports: [CurrencyPipe, DatePipe, Icon, PageControls, RouterLink, RunFilterForm, RunStatusBadge, StatusPanel],
  templateUrl: './execution-list-page.html',
})
export class ExecutionListPage {
  protected readonly route = injectProjectRoute();
  private readonly api = inject(ExecutionApi);
  protected readonly deployments = inject(ActivatedRoute).snapshot.data['section'] === 'deployments';
  protected readonly pageSize = 12;
  protected readonly scope = computed(() => {
    const project = this.route.project();
    return project?.access.read ? project.api : null;
  });
  protected readonly list = linkedSignal({
    source: this.scope,
    computation: (): { offset: number; filters: RunFilters } => ({ offset: 0, filters: {} }),
  });
  private readonly runResults = viewChild<ElementRef<HTMLElement>>('runResults');
  private readonly refresh = signal(0);
  private readonly query = computed(() => ({ project: this.route.project(), ...this.list(), refresh: this.refresh() }));

  private readonly response = toSignal(toObservable(this.query).pipe(switchMap(query => {
    const { project, offset, filters } = query;
    if (!project || !project.access.read) return of(undefined);
    const limit = this.pageSize + 1;
    const request = this.deployments
      ? this.api.deployments(project.api, offset, limit).pipe(map(rows => ({ section: 'deployments', rows }) as const))
      : this.api.runs(project.api, offset, limit, filters).pipe(map(rows => ({ section: 'runs', rows }) as const));
    return requestState<ExecutionList>(request).pipe(map(state => ({ query, state })));
  })));
  protected readonly state = computed<RequestState<ExecutionList>>(() => {
    const query = this.query();
    if (query.project && !query.project.access.read) return { status: 'error', reason: 'denied' };
    const response = this.response();
    return response?.query === query ? response.state : { status: 'loading' };
  });

  protected apply(filters: RunFilters): void { this.list.set({ offset: 0, filters }); }

  protected changePage(offset: number): void {
    this.runResults()?.nativeElement.focus();
    this.list.update(list => ({ ...list, offset }));
  }

  protected hasFilters(): boolean {
    const { status, deploymentId } = this.list().filters;
    return !!(status || deploymentId);
  }

  protected retry(): void { this.refresh.update(value => value + 1); }
}
