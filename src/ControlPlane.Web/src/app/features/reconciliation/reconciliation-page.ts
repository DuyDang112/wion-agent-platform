import { Component, computed } from '@angular/core';
import { RouterLink } from '@angular/router';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ReconciliationQueue } from './reconciliation-queue';

@Component({
  imports: [Icon, ReconciliationQueue, RouterLink, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.operate) {
        @for (key of [scope()]; track key) {
          <a class="back-link" [routerLink]="[...project.link, 'operations']">
            <wa-icon name="arrowLeft" [size]="16" /> Operations
          </a>
          <header class="page-hero"><div><h1>Reconciliation</h1><p>{{ project.access.project.name }}</p></div></header>
          <wa-reconciliation-queue [project]="project" kind="models" />
          <wa-reconciliation-queue [project]="project" kind="tools" />
        }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class ReconciliationPage {
  protected readonly route = injectProjectRoute();
  protected readonly scope = computed(() => this.route.project()?.api);
}
