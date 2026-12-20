import { Component, computed, inject } from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { DraftKind } from './authoring-api';
import { DraftEditor } from './draft-editor';

@Component({
  imports: [DraftEditor, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (route.id() ? project.access.read : project.access.edit) {
        @for (key of [editorKey()]; track key) {
          <wa-draft-editor [project]="project" [kind]="kind" [draftId]="route.id()" />
        }
      } @else {
        <wa-status-panel reason="denied" (retry)="route.refreshAccess()" />
      }
    }
  `,
})
export class DraftPage {
  protected readonly route = injectProjectRoute();
  protected readonly kind = inject(ActivatedRoute).snapshot.data['kind'] as DraftKind;
  protected readonly editorKey = computed(() => `${this.route.project()?.api}/${this.route.id() ?? 'new'}`);
}
