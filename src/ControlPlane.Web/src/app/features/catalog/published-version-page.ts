import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { of, startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { isScopeId } from '../../core/routing/console-paths';
import { injectProjectRoute, ProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { CatalogApi, PublishedDefinition } from './catalog-api';

@Component({
  selector: 'wa-canonical-definition',
  imports: [DatePipe],
  template: `
    @let item = version();
    <section class="panel feature-card" [attr.aria-label]="label()">
      <h2>{{ label() }}</h2>
      <dl class="key-values">
        <div><dt>Kind</dt><dd>{{ item.kind }}</dd></div>
        @if (item.name) { <div><dt>Definition</dt><dd>{{ item.name }}@if (item.version) { @{{ item.version }} }</dd></div> }
        <div><dt>Version ID</dt><dd class="mono">{{ item.versionId }}</dd></div>
        <div><dt>Digest</dt><dd class="mono">{{ item.digest }}</dd></div>
        <div><dt>Published</dt><dd>{{ item.publishedAt | date:'medium' }}</dd></div>
      </dl>
      @if (item.canonicalJson; as json) {
        <pre class="data-preview" tabindex="0">{{ json }}</pre>
      }
    </section>
  `,
})
export class CanonicalDefinition {
  readonly version = input.required<PublishedDefinition>();
  readonly label = input.required<string>();
}

@Component({
  selector: 'wa-published-version',
  imports: [CanonicalDefinition, RouterLink, StatusPanel],
  templateUrl: './published-version-page.html',
})
export class PublishedVersion {
  readonly project = input.required<ProjectRoute>();
  readonly versionId = input.required<string>();
  private readonly api = inject(CatalogApi);
  private readonly reload = signal(0);
  private readonly query = computed(() => ({ root: this.project().api, id: this.versionId(), reload: this.reload() }));
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ root, id }) =>
    this.read(root, id),
  )), { initialValue: { status: 'loading' } });

  protected readonly compareInput = signal('');
  private readonly comparison = signal<{ id: string } | null>(null);
  protected readonly comparisonState = toSignal(toObservable(this.comparison).pipe(switchMap(target =>
    target ? this.read(this.project().api, target.id) : of(null),
  )), { initialValue: null });
  protected readonly validComparison = computed(() => isScopeId(this.compareInput().trim()));

  protected refresh(): void { this.reload.update(value => value + 1); }

  protected compare(): void {
    if (this.validComparison()) this.comparison.set({ id: this.compareInput().trim().toLowerCase() });
  }

  protected retryCompare(): void {
    this.comparison.update(target => target && { ...target });
  }

  protected clearComparison(): void {
    this.comparison.set(null);
    this.compareInput.set('');
  }

  private read(root: string, id: string) {
    return requestState(this.api.version(root, id).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const));
  }
}

@Component({
  imports: [PublishedVersion, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.read) {
        @for (current of [selection()]; track current.key) {
          <wa-published-version [project]="project" [versionId]="current.id" />
        }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class PublishedVersionPage {
  protected readonly route = injectProjectRoute();
  protected readonly selection = computed(() => {
    const id = this.route.id() ?? '';
    return { key: this.route.project()?.api + '/' + id, id };
  });
}
