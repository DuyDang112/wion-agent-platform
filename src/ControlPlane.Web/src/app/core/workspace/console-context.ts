import { DOCUMENT } from '@angular/common';
import { computed, inject, Injectable } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, PRIMARY_OUTLET, Router } from '@angular/router';
import { distinctUntilChanged, filter, forkJoin, fromEvent, map, merge, Observable, startWith, Subject, switchMap, timer } from 'rxjs';
import { requestState, RequestState } from '../http/request-state';
import { ConsoleViewer, OrganizationAccess, ProjectAccess, WorkspaceApi } from './workspace-api';

interface RouteScope {
  org: string | null;
  project: string | null;
}

interface ContextData {
  viewer: ConsoleViewer;
  identityAdmin: boolean;
  organizationAccess?: OrganizationAccess;
  projectAccess?: ProjectAccess;
}

@Injectable()
export class ConsoleContext {
  private readonly api = inject(WorkspaceApi);
  private readonly router = inject(Router);
  private readonly document = inject(DOCUMENT);
  private readonly reload = new Subject<void>();

  private readonly routeScope = this.router.events.pipe(
    filter((event): event is NavigationEnd => event instanceof NavigationEnd),
    map(event => event.urlAfterRedirects),
    startWith(this.router.url),
    map(url => this.scopeFromUrl(url)),
    distinctUntilChanged((previous, current) => previous.org === current.org && previous.project === current.project),
  );

  private readonly refreshes = merge(
    this.reload,
    timer(30_000, 30_000).pipe(filter(() => !this.document.hidden)),
    fromEvent(this.document, 'visibilitychange').pipe(filter(() => !this.document.hidden)),
  );

  readonly state = toSignal(this.routeScope.pipe(switchMap(scope => this.refreshes.pipe(
    startWith(undefined),
    switchMap(() => requestState(this.load(scope))),
    startWith<RequestState<ContextData>>({ status: 'loading' }),
  ))), { initialValue: { status: 'loading' } });

  readonly data = computed(() => {
    const state = this.state();
    return state.status === 'ready' ? state.value : null;
  });

  refresh(): void { this.reload.next(); }

  private scopeFromUrl(url: string): RouteScope {
    const segments = this.router.parseUrl(url).root.children[PRIMARY_OUTLET]?.segments ?? [];
    return {
      org: segments[0]?.path === 'organizations' ? segments[1]?.path ?? null : null,
      project: segments[2]?.path === 'projects' ? segments[3]?.path ?? null : null,
    };
  }

  private load({ org, project }: RouteScope): Observable<ContextData> {
    const base = { viewer: this.api.viewer(), identityAdmin: this.api.identityAdmin() };
    if (!org) return forkJoin(base);

    const organization = {
      ...base, organizationAccess: this.api.organizationAccess(org),
    };
    if (!project) return forkJoin(organization);

    return forkJoin({
      ...organization,
      projectAccess: this.api.projectAccess(org, project),
    });
  }
}
