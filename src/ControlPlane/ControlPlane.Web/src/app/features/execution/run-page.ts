import { Component, computed } from '@angular/core';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { RunDetails } from './run-details';

@Component({
  imports: [RunDetails, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.read) {
        @if (route.id(); as id) {
          @for (key of [runKey()]; track key) { <wa-run-details [project]="project" [runId]="id" /> }
        }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class RunPage {
  protected readonly route = injectProjectRoute();
  protected readonly runKey = computed(() => `${this.route.project()?.api}/${this.route.id()}`);
}
