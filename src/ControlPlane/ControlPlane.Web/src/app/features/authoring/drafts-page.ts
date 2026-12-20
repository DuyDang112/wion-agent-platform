import { DatePipe } from '@angular/common';
import { Component, computed, inject, linkedSignal, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { of, startWith, switchMap } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { AuthoringApi, DraftKind, DraftSummary } from './authoring-api';

@Component({ imports: [DatePipe, RouterLink, Icon, PageControls, StatusPanel], templateUrl: './drafts-page.html' })
export class DraftsPage {
  private readonly api = inject(AuthoringApi);
  protected readonly route = injectProjectRoute();
  protected readonly kind = inject(ActivatedRoute).snapshot.data['kind'] as DraftKind;
  protected readonly title = this.kind === 'workflow' ? 'Workflows' : 'Agents';
  protected readonly group = `${this.kind}s`;
  protected readonly pageSize = 12;
  protected readonly offset = linkedSignal({ source: () => this.route.project()?.api, computation: () => 0 });
  protected readonly refresh = signal(0);
  private readonly query = computed(() => ({ project: this.route.project(), offset: this.offset(), refresh: this.refresh() }));
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ project, offset }) => {
    if (!project) return of<RequestState<DraftSummary[]>>({ status: 'loading' });
    if (!project.access.read) return of<RequestState<DraftSummary[]>>({ status: 'error', reason: 'denied' });
    return requestState(this.api.drafts(project.api, this.kind, offset, this.pageSize + 1))
      .pipe(startWith<RequestState<DraftSummary[]>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  protected retry(): void { this.refresh.update(value => value + 1); }
}
