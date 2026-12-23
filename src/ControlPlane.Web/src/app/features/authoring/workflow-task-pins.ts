import { Component, computed, inject, input, output, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of, startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { taskPageSize, TasksApi, TaskVersion } from '../tasks/tasks-api';
import { TaskVersionPin } from './authoring-api';

@Component({
  selector: 'wa-workflow-task-pins',
  imports: [PageControls, StatusPanel],
  template: `
    <h3>Task version pins</h3>
    @if (pins().length) {
      <ul class="compact-list">
        @for (pin of pins(); track pin.versionId) {
          <li>
            <div><code>{{ pin.versionId }}</code><small>{{ pin.digest }}</small></div>
            @if (editable()) {
              <button type="button" class="button subtle" (click)="remove(pin.versionId)">Remove task pin</button>
            }
          </li>
        }
      </ul>
    } @else { <p>No task versions pinned.</p> }
    @if (editable()) {
      @if (!open()) {
        <button type="button" class="button" [disabled]="pins().length >= 32" (click)="open.set(true)">Choose task version</button>
      } @else {
        <div class="confirm-box">
          @let view = state();
          @if (view && view.status === 'loading') { <wa-status-panel loadingLabel="Loading task versions…" /> }
          @if (view && view.status === 'error') { <wa-status-panel [reason]="view.reason" (retry)="reload()" /> }
          @if (view && view.status === 'ready') {
            <label>Available task version
              <select #picker (change)="choice.set(picker.value)">
                <option value="">Choose a published task version</option>
                @for (row of view.value; track row.kind + row.taskId + row.versionId) {
                  @if (row.kind !== 'mcp' && row.enabled && !pinned().has(row.versionId)) {
                    <option [value]="row.versionId">{{ row.reference }} · {{ row.kind }}</option>
                  }
                }
              </select>
            </label>
            <button type="button" class="button primary" [disabled]="!choice()" (click)="add(view.value)">
              Pin selected task version
            </button>
            @if (offset() || view.value.length === pageSize) {
              <wa-page-controls [offset]="offset()" [pageSize]="pageSize" [hasMore]="view.value.length === pageSize"
                (change)="choice.set(''); offset.set($event)" />
            }
          }
          <button type="button" class="button subtle" (click)="close()">Close task picker</button>
        </div>
      }
    }
  `,
})
export class WorkflowTaskPins {
  readonly root = input.required<string>();
  readonly pins = input.required<TaskVersionPin[]>();
  readonly editable = input.required<boolean>();
  readonly changed = output<TaskVersionPin[]>();
  private readonly api = inject(TasksApi);
  private readonly attempts = signal(0);
  protected readonly open = signal(false);
  protected readonly choice = signal('');
  protected readonly offset = signal(0);
  protected readonly pageSize = taskPageSize;
  protected readonly pinned = computed(() => new Set(this.pins().map(pin => pin.versionId)));
  private readonly query = computed(() => this.open() && this.editable()
    ? { root: this.root(), offset: this.offset(), attempt: this.attempts() } : null);
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(query =>
    query ? requestState(this.api.versions(query.root, query.offset).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const)) : of(null),
  )));

  protected reload(): void {
    this.choice.set('');
    this.attempts.update(value => value + 1);
  }

  protected close(): void {
    this.choice.set('');
    this.open.set(false);
  }

  protected add(rows: TaskVersion[]): void {
    const row = rows.find(item => item.versionId === this.choice() && item.kind !== 'mcp' && item.enabled);
    if (!row || this.pinned().has(row.versionId) || this.pins().length >= 32) return;
    this.changed.emit([...this.pins(), { versionId: row.versionId, digest: row.digest }]);
    this.close();
  }

  protected remove(id: string): void {
    this.changed.emit(this.pins().filter(pin => pin.versionId !== id));
  }
}
