import { Component, computed } from '@angular/core';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { DeploymentDetails } from './deployment-details';

@Component({
  imports: [DeploymentDetails, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.read) {
        @if (route.id(); as id) {
          @for (key of [deploymentKey()]; track key) {
            <wa-deployment-details [project]="project" [deploymentId]="id" />
          }
        }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class DeploymentPage {
  protected readonly route = injectProjectRoute();
  protected readonly deploymentKey = computed(() => `${this.route.project()?.api}/${this.route.id()}`);
}
