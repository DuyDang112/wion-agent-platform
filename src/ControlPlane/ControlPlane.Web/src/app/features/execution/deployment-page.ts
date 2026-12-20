import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { of, startWith, switchMap } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { prettyJson } from '../../shared/json-object';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { DeploymentDetail, ExecutionApi } from './execution-api';
import { RunAdmission } from './run-admission';

@Component({ imports: [CurrencyPipe, DatePipe, Icon, RouterLink, RunAdmission, StatusPanel], templateUrl: './deployment-page.html' })
export class DeploymentPage {
  protected readonly route = injectProjectRoute();
  private readonly api = inject(ExecutionApi);
  private readonly attempts = signal(0);
  protected readonly pretty = prettyJson;
  private readonly query = computed(() => ({ project: this.route.project(), id: this.route.id(), attempt: this.attempts() }));

  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ project, id }) => {
    if (!project || !id) return of<RequestState<DeploymentDetail>>({ status: 'loading' });
    if (!project.access.read) return of<RequestState<DeploymentDetail>>({ status: 'error', reason: 'denied' });
    return requestState(this.api.deployment(project.api, id)).pipe(startWith<RequestState<DeploymentDetail>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  protected retry(): void { this.attempts.update(attempt => attempt + 1); }
}
