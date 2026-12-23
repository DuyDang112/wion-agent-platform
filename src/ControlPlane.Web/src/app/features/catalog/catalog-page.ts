import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { forkJoin, startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { injectProjectRoute, ProjectRoute } from '../../core/workspace/project-route';
import { prettyJson } from '../../shared/json-object';
import { StatusPanel } from '../../shared/ui/status-panel';
import { CatalogApi } from './catalog-api';

@Component({
  selector: 'wa-business-catalog',
  imports: [RouterLink, StatusPanel],
  templateUrl: './catalog-page.html',
})
export class BusinessCatalog {
  readonly project = input.required<ProjectRoute>();
  private readonly api = inject(CatalogApi);
  private readonly attempt = signal(0);
  private readonly root = computed(() => ({ api: this.project().api, attempt: this.attempt() }));
  protected readonly state = toSignal(toObservable(this.root).pipe(switchMap(({ api }) =>
    requestState(forkJoin({ capabilities: this.api.capabilities(api), workflows: this.api.workflows(api) })
      .pipe(timeout(15_000))).pipe(startWith({ status: 'loading' } as const)),
  )), { initialValue: { status: 'loading' } });
  protected readonly pretty = prettyJson;

  protected reload(): void { this.attempt.update(value => value + 1); }
}

@Component({
  imports: [BusinessCatalog, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.read) {
        @for (key of [project.api]; track key) { <wa-business-catalog [project]="project" /> }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class CatalogPage {
  protected readonly route = injectProjectRoute();
}
