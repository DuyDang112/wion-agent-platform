import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { startWith, switchMap } from 'rxjs';
import { requestState, RequestState } from '../../core/http/request-state';
import { organizationRoute, projectRoute } from '../../core/routing/console-paths';
import { DirectoryEntry, WorkspaceApi } from '../../core/workspace/workspace-api';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';

@Component({ selector: 'wa-directory-list', imports: [DatePipe, Icon, RouterLink, StatusPanel], templateUrl: './directory-list.html' })
export class DirectoryList {
  readonly orgId = input<string>();
  readonly emptyMessage = input.required<string>();
  readonly refreshKey = input<unknown>();
  private readonly api = inject(WorkspaceApi);
  protected readonly pageSize = 12;
  protected readonly offset = linkedSignal({ source: this.orgId, computation: () => 0 });
  private readonly attempts = signal(0);
  private readonly query = computed(() => ({ org: this.orgId(), offset: this.offset(), refresh: this.refreshKey(), attempt: this.attempts() }));

  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ org, offset }) => {
    const limit = this.pageSize + 1;
    const request = org ? this.api.projects(org, offset, limit) : this.api.organizations(offset, limit);
    return requestState(request).pipe(startWith<RequestState<DirectoryEntry[]>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  protected route(entry: DirectoryEntry): readonly string[] {
    const org = this.orgId();
    return org ? projectRoute(org, entry.id) : organizationRoute(entry.id);
  }

  protected retry(): void { this.attempts.update(attempt => attempt + 1); }
}
