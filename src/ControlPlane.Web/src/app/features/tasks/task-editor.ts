import { Component, computed, DestroyRef, inject, input, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom, Observable, timeout } from 'rxjs';
import { commandProblem, httpStatus } from '../../core/http/command-problem';
import { ProjectRoute } from '../../core/workspace/project-route';
import { isObject, parseObject, prettyJson } from '../../shared/json-object';
import { StatusPanel } from '../../shared/ui/status-panel';
import { AuthoringApi, DraftDetail, DraftSummary } from '../authoring/authoring-api';
import { HttpTaskPicker, HttpTaskReferences } from './http-task-picker';
import { TaskVersions } from './task-versions';
import { TaskDefinition, taskKinds, TaskPublication, TasksApi } from './tasks-api';

const emptySchema = JSON.stringify({ type: 'object', properties: {}, additionalProperties: false });
const starter: TaskDefinition = {
  apiVersion: 'wionagent.io/task/v1', name: '', version: 1, kind: 'transform',
  inputSchema: emptySchema, outputSchema: emptySchema, spec: {},
};

@Component({
  selector: 'wa-task-editor',
  imports: [HttpTaskPicker, RouterLink, StatusPanel, TaskVersions],
  templateUrl: './task-editor.html',
})
export class TaskEditor implements OnInit {
  readonly project = input.required<ProjectRoute>();
  readonly draftId = input<string | null>(null);
  private readonly api = inject(TasksApi);
  private readonly authoring = inject(AuthoringApi);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly draftKey = crypto.randomUUID();
  private readonly root = computed(() => this.project().api);
  protected readonly listLink = computed(() => [...this.project().link, 'tasks']);
  protected readonly kinds = taskKinds;
  protected readonly draft = signal<DraftSummary | null>(null);
  protected readonly loading = signal(false);
  protected readonly busy = signal(false);
  protected readonly conflict = signal(false);
  protected readonly latest = signal<DraftDetail | null>(null);
  protected readonly confirmPublish = signal(false);
  protected readonly preview = signal<TaskPublication | null>(null);
  protected readonly publication = signal<TaskPublication | null>(null);
  protected readonly message = signal('');
  protected readonly error = signal('');
  protected readonly text = signal(prettyJson(starter));
  private readonly savedText = signal(this.text());
  protected readonly dirty = computed(() => this.text() !== this.savedText());
  protected readonly kind = computed(() => parseObject(this.text())?.['kind']);
  protected readonly canEdit = computed(() => this.project().access.edit && !this.draft()?.archived);
  protected readonly canPublish = computed(() => {
    const draft = this.draft();
    return !!draft && !draft.archived && this.project().access.publish && !this.dirty() && !this.conflict();
  });
  protected readonly pretty = prettyJson;

  ngOnInit(): void {
    if (this.draftId()) void this.load();
  }

  protected async load(): Promise<void> {
    const id = this.draftId();
    if (!id) return;
    this.loading.set(true);
    await this.command(this.authoring.draft(this.root(), id), detail => {
      if (this.isTask(detail)) this.apply(detail, false);
    }, 'Could not load the task draft.');
    this.loading.set(false);
  }

  protected updateText(text: string): void {
    this.text.set(text);
    this.preview.set(null);
    this.confirmPublish.set(false);
  }

  protected selectKind(kind: string): void {
    const definition = parseObject(this.text());
    if (!definition) {
      this.error.set('Correct the JSON definition before changing the task kind.');
      return;
    }
    this.updateText(prettyJson({ ...definition, kind }));
  }

  protected applyReferences(references: HttpTaskReferences): void {
    const definition = parseObject(this.text());
    if (!definition || !isObject(definition['spec'])) {
      this.error.set('Enter a JSON definition with a spec object before setting HTTP versions.');
      return;
    }
    this.updateText(prettyJson({ ...definition, spec: { ...definition['spec'], ...references } }));
  }

  protected importYaml(yaml: HTMLTextAreaElement): void {
    if (!this.canEdit() || !yaml.value.trim()) return;
    void this.command(this.api.importYaml(this.root(), yaml.value), definition => {
      this.updateText(prettyJson(definition));
      yaml.value = '';
      this.message.set('Task YAML loaded into the definition editor.');
    }, 'Could not import the task YAML.');
  }

  protected validate(): void {
    const definition = this.definition();
    if (!definition || !this.canEdit()) return;
    this.preview.set(null);
    void this.command(this.api.validate(this.root(), definition), result => {
      this.preview.set(result);
      this.message.set('The task definition passed validation.');
    }, 'Validation could not be confirmed.');
  }

  protected save(): void {
    const definition = this.definition();
    if (!definition || !this.canEdit() || this.conflict()) return;
    const current = this.draft();
    const text = this.text();
    const id = current?.id ?? this.draftKey;
    void this.command(this.api.save(this.root(), id, current?.revision ?? 0, definition), async saved => {
      this.savedText.set(text);
      this.message.set(`Saved task revision ${saved.revision}.`);
      if (current) this.draft.set({ ...current, name: definition.name, revision: saved.revision });
      if (!this.draftId()) await this.router.navigate([...this.listLink(), saved.id], { replaceUrl: true });
    }, 'The save could not be confirmed. Check the saved revision before continuing.', true);
  }

  protected publish(): void {
    const draft = this.draft();
    if (!draft || !this.canPublish() || !this.confirmPublish()) return;
    this.confirmPublish.set(false);
    void this.command(this.api.publish(this.root(), draft.id, draft.revision), result => {
      this.draft.set({ ...draft, publishedRevision: draft.revision });
      this.publication.set(result);
      this.message.set(`Published task revision ${draft.revision}.`);
    }, 'Publication could not be confirmed. Check the saved revision and published versions.', true);
  }

  protected async compare(): Promise<void> {
    this.latest.set(null);
    const id = this.draft()?.id ?? this.draftKey;
    try {
      await this.command(this.authoring.draft(this.root(), id), detail => {
        if (this.isTask(detail)) this.latest.set(detail);
      }, 'Could not read the saved task revision.', false, !this.draft());
    } catch (error) {
      if (!this.destroy.destroyed && httpStatus(error) === 404) {
        this.conflict.set(false);
        this.message.set('No draft was found for this ID. Saving again uses the same draft ID.');
      }
    }
  }

  protected applyLatest(keepLocal: boolean): void {
    const latest = this.latest();
    if (!latest || (keepLocal && (!this.canEdit() || latest.draft.archived))) return;
    this.apply(latest, keepLocal);
    this.message.set(keepLocal ? `Local edits will save against revision ${latest.draft.revision}.`
      : `Loaded saved revision ${latest.draft.revision}.`);
    if (!this.draftId() && !keepLocal) void this.router.navigate([...this.listLink(), latest.draft.id], { replaceUrl: true });
  }

  private definition(): TaskDefinition | null {
    const definition = parseObject(this.text());
    if (!definition || typeof definition['name'] !== 'string' || !definition['name'].trim() || !isObject(definition['spec'])) {
      this.error.set('Enter a task definition with a name and a spec object.');
      return null;
    }
    return definition as unknown as TaskDefinition;
  }

  private isTask(detail: DraftDetail): boolean {
    if (detail.draft.kind === 'task') return true;
    this.error.set('This ID belongs to a different draft type.');
    return false;
  }

  private apply(detail: DraftDetail, keepLocal: boolean): void {
    this.draft.set(detail.draft);
    const text = prettyJson(detail.definition);
    this.savedText.set(text);
    if (!keepLocal) this.text.set(text);
    this.preview.set(null);
    this.publication.set(null);
    this.latest.set(null);
    this.conflict.set(false);
  }

  private async command<T>(
    request: Observable<T>, accept: (value: T) => void | Promise<void>, fallback: string,
    revisioned = false, allowMissing = false,
  ): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.message.set('');
    try {
      const result = await firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) await accept(result);
    } catch (error) {
      if (this.destroy.destroyed) return;
      const status = httpStatus(error);
      if (allowMissing && status === 404) throw error;
      if (revisioned && (status === 409 || status === 0 || status >= 500)) this.conflict.set(true);
      this.error.set(commandProblem(error, fallback));
    } finally {
      this.busy.set(false);
    }
  }
}
