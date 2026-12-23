import { Component, computed, DestroyRef, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { firstValueFrom, startWith, switchMap, timeout } from 'rxjs';
import { commandProblem, httpStatus } from '../../core/http/command-problem';
import { requestState } from '../../core/http/request-state';
import { ProjectRoute } from '../../core/workspace/project-route';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { taskPageSize, TasksApi, TaskVersion } from './tasks-api';

@Component({
  selector: 'wa-task-versions',
  imports: [PageControls, RouterLink, StatusPanel],
  templateUrl: './task-versions.html',
})
export class TaskVersions {
  readonly project = input.required<ProjectRoute>();
  readonly taskId = input<string>();
  readonly publication = input<string>();
  private readonly api = inject(TasksApi);
  private readonly destroy = inject(DestroyRef);
  private readonly attempts = signal(0);
  protected readonly offset = signal(0);
  protected readonly pageSize = taskPageSize;
  protected readonly target = signal<TaskVersion | null>(null);
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly error = signal('');
  private readonly root = computed(() => this.project().api);
  private readonly query = computed(() => ({
    root: this.root(), id: this.taskId(), offset: this.offset(), attempt: this.attempts(), publication: this.publication(),
  }));
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ root, id, offset }) =>
    requestState(this.api.versions(root, offset, id).pipe(timeout(15_000))).pipe(startWith({ status: 'loading' } as const)),
  )), { initialValue: { status: 'loading' } });

  protected page(offset: number): void {
    this.target.set(null);
    this.offset.set(offset);
  }

  protected reload(): void {
    this.target.set(null);
    this.attempts.update(value => value + 1);
  }

  protected prepare(row: TaskVersion): void {
    this.message.set('');
    this.error.set('');
    this.target.set(row);
  }

  protected async confirm(): Promise<void> {
    const row = this.target();
    if (!row || row.kind === 'mcp' || !this.project().access.admin || this.busy()) return;
    this.target.set(null);
    this.busy.set(true);
    try {
      await firstValueFrom(this.api.permission(this.root(), row, !row.enabled)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) this.message.set(`Permission ${row.enabled ? 'revoked' : 'granted'} for ${row.reference}.`);
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(httpStatus(error) === 409 ? 'The permission revision changed. Review the refreshed version.'
          : commandProblem(error, 'The permission change could not be confirmed. Review the refreshed version.'));
      }
    } finally {
      this.busy.set(false);
      if (!this.destroy.destroyed) this.reload();
    }
  }
}
