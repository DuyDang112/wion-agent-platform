import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { scopedPage } from '../../core/http/scoped-page';
import { injectProjectRoute, ProjectRoute } from '../../core/workspace/project-route';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { CatalogApi } from './catalog-api';

@Component({
  selector: 'wa-published-versions',
  imports: [DatePipe, RouterLink, PageControls, StatusPanel],
  templateUrl: './published-versions-page.html',
})
export class PublishedVersions {
  readonly project = input.required<ProjectRoute>();
  private readonly api = inject(CatalogApi);
  protected readonly kind = signal('');
  private readonly access = computed(() => this.project().api);
  protected readonly list = scopedPage(this.access, (offset, limit) =>
    this.api.versions(this.project().api, this.kind(), offset, limit));

  protected setKind(value: string): void {
    this.kind.set(value);
    this.list.offset.set(0);
    this.list.reload();
  }
}

@Component({
  imports: [PublishedVersions, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.read) {
        @for (key of [project.api]; track key) { <wa-published-versions [project]="project" /> }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class PublishedVersionsPage {
  protected readonly route = injectProjectRoute();
}
