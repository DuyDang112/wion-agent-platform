import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { injectProjectRoute, ProjectRoute } from '../../core/workspace/project-route';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { AuthoringApi } from '../authoring/authoring-api';
import { TaskEditor } from './task-editor';
import { TaskVersions } from './task-versions';
import { taskPageSize } from './tasks-api';

@Component({
  selector: 'wa-task-list',
  imports: [DatePipe, PageControls, RouterLink, StatusPanel, TaskVersions],
  templateUrl: './task-list.html',
})
export class TaskList {
  readonly project = input.required<ProjectRoute>();
  private readonly authoring = inject(AuthoringApi);
  private readonly attempts = signal(0);
  protected readonly offset = signal(0);
  protected readonly pageSize = taskPageSize;
  private readonly root = computed(() => this.project().api);
  private readonly query = computed(() => ({ root: this.root(), offset: this.offset(), attempt: this.attempts() }));
  protected readonly drafts = toSignal(toObservable(this.query).pipe(switchMap(({ root, offset }) =>
    requestState(this.authoring.drafts(root, 'task', offset, this.pageSize).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const)),
  )), { initialValue: { status: 'loading' } });

  protected reload(): void { this.attempts.update(value => value + 1); }
}

@Component({
  imports: [TaskList, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (project.access.read) {
        @for (key of [project.api]; track key) { <wa-task-list [project]="project" /> }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class TaskListPage {
  protected readonly route = injectProjectRoute();
}

@Component({
  imports: [TaskEditor, StatusPanel],
  template: `
    @if (route.project(); as project) {
      @if (route.id() ? project.access.read : project.access.edit) {
        @for (key of [editorKey()]; track key) { <wa-task-editor [project]="project" [draftId]="route.id()" /> }
      } @else { <wa-status-panel reason="denied" (retry)="route.refreshAccess()" /> }
    }
  `,
})
export class TaskDraftPage {
  protected readonly route = injectProjectRoute();
  protected readonly editorKey = computed(() => `${this.route.project()?.api}/${this.route.id() ?? 'new'}`);
}
