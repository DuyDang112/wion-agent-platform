import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { map, of, startWith, switchMap } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { DeploymentSummary, ExecutionApi, RunSummary } from './execution-api';

type ExecutionList = { section: 'deployments'; rows: DeploymentSummary[] } | { section: 'runs'; rows: RunSummary[] };

@Component({ imports: [CurrencyPipe, DatePipe, Icon, PageControls, RouterLink, StatusPanel], templateUrl: './execution-list-page.html' })
export class ExecutionListPage {
  protected readonly route = injectProjectRoute();
  private readonly api = inject(ExecutionApi);
  protected readonly deployments = inject(ActivatedRoute).snapshot.data['section'] === 'deployments';
  protected readonly pageSize = 12;
  protected readonly offset = linkedSignal({ source: () => this.route.project()?.api, computation: () => 0 });
  private readonly refresh = signal(0);
  private readonly query = computed(() => ({ project: this.route.project(), offset: this.offset(), refresh: this.refresh() }));

  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ project, offset }) => {
    if (!project) return of<RequestState<ExecutionList>>({ status: 'loading' });
    if (!project.access.read) return of<RequestState<ExecutionList>>({ status: 'error', reason: 'denied' });
    const limit = this.pageSize + 1;
    const request = this.deployments
      ? this.api.deployments(project.api, offset, limit).pipe(map(rows => ({ section: 'deployments', rows }) as const))
      : this.api.runs(project.api, offset, limit).pipe(map(rows => ({ section: 'runs', rows }) as const));
    return requestState<ExecutionList>(request).pipe(startWith<RequestState<ExecutionList>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  protected retry(): void { this.refresh.update(value => value + 1); }
}
