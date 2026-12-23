import { CurrencyPipe } from '@angular/common';
import { Component, computed, DestroyRef, inject, input, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom, Observable, timeout } from 'rxjs';
import { commandProblem, httpStatus } from '../../core/http/command-problem';
import { isScopeId } from '../../core/routing/console-paths';
import { ProjectRoute } from '../../core/workspace/project-route';
import { JsonObject, parseObject, prettyJson } from '../../shared/json-object';
import { formatJsonSource, jsonArraySources, jsonPropertySource } from '../../shared/json-source';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { AuthoringApi, CompilationPreview, DraftDetail, DraftKind, DraftPin, DraftSummary, draftWriteBody, TaskVersionPin, WorkflowBundle } from './authoring-api';
import { AuthoringPinPicker } from './authoring-pin-picker';
import { DefinitionFields } from './definition-fields';
import { WorkflowTaskPins } from './workflow-task-pins';
import { WorkflowTopology } from '../../shared/workflows/workflow-topology';

interface WorkflowSettings {
  provider: string;
  model: string;
  pins: DraftPin[];
  inlineAgents: string[];
  taskVersions: TaskVersionPin[];
}

const emptySettings: WorkflowSettings = { provider: '', model: '', pins: [], inlineAgents: [], taskVersions: [] };
const emptySchema = JSON.stringify({ type: 'object', properties: {}, required: [], additionalProperties: false });

function initialDefinition(kind: DraftKind): JsonObject {
  if (kind === 'agent') return { name: '', version: 1, kind, instruction: '', inputSchema: emptySchema, outputSchema: emptySchema, readOnly: true };
  return { apiVersion: 'wionagent.io/v1', name: '', version: 1, entrypoint: '', inputSchema: emptySchema, maxModelCalls: 0, maxCostUsd: 0, nodes: [] };
}

@Component({
  selector: 'wa-draft-editor',
  imports: [AuthoringPinPicker, CurrencyPipe, DefinitionFields, RouterLink, Icon, StatusPanel, WorkflowTaskPins, WorkflowTopology],
  templateUrl: './draft-editor.html',
})
export class DraftEditor implements OnInit {
  readonly project = input.required<ProjectRoute>();
  readonly kind = input.required<DraftKind>();
  readonly draftId = input<string | null>(null);
  private readonly api = inject(AuthoringApi);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  private readonly newId = crypto.randomUUID();
  protected readonly id = computed(() => this.draftId() ?? this.newId);
  protected readonly listLink = computed(() => [...this.project().link, `${this.kind()}s`]);
  protected readonly draft = signal<DraftSummary | null>(null);
  protected readonly loading = signal(true);
  protected readonly loaded = signal(false);
  protected readonly busy = signal(false);
  protected readonly message = signal('');
  protected readonly error = signal('');
  protected readonly conflict = signal(false);
  protected readonly latest = signal<DraftDetail | null>(null);
  protected readonly preview = signal<CompilationPreview | null>(null);
  protected readonly confirmation = signal<'publish' | 'archive' | null>(null);
  protected readonly text = signal('');
  private readonly savedText = signal('');
  protected readonly definition = computed(() => parseObject(this.text()));
  protected readonly settings = signal<WorkflowSettings>(emptySettings);
  private readonly savedSettings = signal<WorkflowSettings>(emptySettings);
  protected readonly canEdit = computed(() => this.project().access.edit && !this.draft()?.archived);
  protected readonly dirty = computed(() => this.text() !== this.savedText() || this.settings() !== this.savedSettings());
  protected readonly examples = signal<string[]>([]);
  protected readonly selectedExample = signal('');
  protected readonly workflowYaml = signal('');
  protected readonly agentYaml = signal<string[]>([]);
  protected readonly pendingAgents = signal<{ id: string; name: string; definition: string }[]>([]);
  protected readonly showAgentPicker = signal(false);
  protected readonly showModelPicker = signal(false);
  protected readonly pinId = signal('');
  protected readonly pinRevision = signal('');
  protected readonly examplesUnavailable = signal(false);
  protected readonly formatSource = formatJsonSource;

  ngOnInit(): void {
    if (this.draftId()) void this.loadDraft();
    else {
      this.applyDefinition(prettyJson(initialDefinition(this.kind())), emptySettings);
      this.loaded.set(true);
      this.loading.set(false);
    }
    if (this.kind() === 'workflow' && this.project().access.read) void this.loadExamples();
  }

  protected async loadDraft(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try {
      const detail = await this.once(this.api.draft(this.project().api, this.id()));
      this.applyDetail(detail);
      this.loaded.set(true);
    } catch (error) {
      if (!this.destroy.destroyed) this.error.set(commandProblem(error, 'Could not load the draft.'));
    } finally { this.loading.set(false); }
  }

  protected async loadExamples(): Promise<void> {
    this.examplesUnavailable.set(false);
    try {
      this.examples.set(await this.once(this.api.examples(this.project().api)));
    } catch {
      if (!this.destroy.destroyed) this.examplesUnavailable.set(true);
    }
  }

  protected updateText(text: string): void {
    this.text.set(text);
    this.preview.set(null);
    this.confirmation.set(null);
  }

  protected updateSettings(change: Partial<WorkflowSettings>): void {
    this.settings.update(current => ({ ...current, ...change }));
    this.preview.set(null);
    this.confirmation.set(null);
  }

  protected setYaml(index: number, value: string): void {
    this.agentYaml.update(items => items.map((item, i) => i === index ? value : item));
  }

  protected addAgentYaml(): void { this.agentYaml.update(items => [...items, '']); }

  protected removeAgentYaml(index: number): void { this.agentYaml.update(items => items.filter((_, i) => i !== index)); }

  protected removeImportedAgent(id: string): void { this.pendingAgents.update(items => items.filter(item => item.id !== id)); }

  protected loadExample(): void {
    if (!this.canEdit() || !this.selectedExample()) return;
    void this.command(this.api.example(this.project().api, this.selectedExample()), bundle => this.importBundle(bundle));
  }

  protected importYaml(): void {
    const workflow = this.workflowYaml().trim();
    const agents = this.agentYaml().map(yaml => yaml.trim()).filter(Boolean);
    const provider = this.settings().provider || 'mock';
    const taskVersions = this.settings().taskVersions;
    if (!this.canEdit() || !workflow) return;
    if (!this.fitsBody({ workflowYaml: workflow, agentYaml: agents, provider, taskVersions })) return;
    void this.command(this.api.importYaml(this.project().api, workflow, agents, provider, taskVersions), bundle => this.importBundle(bundle));
  }

  protected saveImportedAgent(agent: { id: string; definition: string }): void {
    if (!this.canEdit() || this.settings().pins.length + this.settings().inlineAgents.length >= 8) return;
    const body = draftWriteBody(agent.id, 0, agent.definition);
    if (!this.fitsBody(body)) return;
    void this.command(this.api.save(this.project().api, 'agent', body), pin => {
      this.setPin(pin);
      this.pendingAgents.update(items => items.filter(item => item.id !== agent.id));
      this.message.set(`Agent draft saved and pinned at revision ${pin.revision}.`);
    });
  }

  protected selectAgent(pin: DraftPin): void {
    this.setPin(pin);
    this.showAgentPicker.set(false);
  }

  protected selectModel(id: string): void {
    this.updateSettings({ model: id });
    this.showModelPicker.set(false);
  }

  protected addExactPin(): void {
    const id = this.pinId().trim().toLowerCase();
    const revision = Number(this.pinRevision());
    if (!isScopeId(id) || !Number.isSafeInteger(revision) || revision < 1) {
      this.error.set('Enter an agent draft ID and a positive revision.');
      return;
    }
    this.setPin({ id, revision });
    this.pinId.set('');
    this.pinRevision.set('');
  }

  protected removePin(id: string): void {
    this.updateSettings({ pins: this.settings().pins.filter(pin => pin.id !== id) });
  }

  protected save(): void {
    if (!this.canEdit() || this.pendingAgents().length || this.conflict()) return;
    const definition = this.definition();
    if (!definition || typeof definition['name'] !== 'string' || definition['name'].trim().length === 0) {
      this.error.set('Enter a JSON definition with a name.');
      return;
    }
    const settings = this.settings();
    const model = settings.model.trim();
    if (this.kind() === 'workflow' && model && !isScopeId(model)) {
      this.error.set('Enter a valid model version ID.');
      return;
    }
    const draftText = this.text();
    const options = {
      agentDrafts: settings.pins,
      modelVersionId: model || null, provider: settings.provider || null,
      ...(settings.taskVersions.length ? { taskVersions: settings.taskVersions } : {}),
    } satisfies Omit<WorkflowBundle, 'workflow' | 'agents'>;
    const source = this.kind() === 'agent' ? draftText
      : `{"workflow":${draftText},"agents":[${settings.inlineAgents.join(',')}],${JSON.stringify(options).slice(1)}`;
    const body = draftWriteBody(this.id(), this.draft()?.revision ?? 0, source);
    if (!this.fitsBody(body)) return;
    void this.command(this.api.save(this.project().api, this.kind(), body), async updated => {
      this.savedText.set(draftText);
      this.savedSettings.set(settings);
      this.preview.set(null);
      this.message.set(`Saved revision ${updated.revision}.`);
      const current = this.draft();
      if (current) this.draft.set({ ...current, name: String(definition['name']), revision: updated.revision });
      if (!this.draftId()) await this.router.navigate([...this.listLink(), updated.id], { replaceUrl: true });
    }, true);
  }

  protected validate(): void {
    const draft = this.draft();
    if (!draft || !this.canEdit() || this.dirty() || this.conflict()) return;
    this.preview.set(null);
    void this.command(this.api.validate(this.project().api, draft.id, draft.revision), result => {
      this.preview.set(result);
      this.message.set(`Revision ${draft.revision} passed validation.`);
    }, true);
  }

  protected publish(): void {
    const draft = this.draft();
    if (!draft || draft.archived || !this.project().access.publish || this.dirty() || this.conflict()) return;
    this.confirmation.set(null);
    void this.command(this.api.publish(this.project().api, draft.id, draft.revision), result => {
      this.draft.set({ ...draft, publishedRevision: draft.revision, publishedDeployment: result.deploymentId });
      this.message.set(`Published revision ${draft.revision}.`);
    }, true);
  }

  protected archive(): void {
    const draft = this.draft();
    if (!draft || !this.canEdit() || this.dirty() || this.conflict()) return;
    this.confirmation.set(null);
    void this.command(this.api.archive(this.project().api, draft.id, draft.revision), async () => {
      await this.router.navigate(this.listLink());
    }, true);
  }

  protected async compareLatest(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.latest.set(null);
    try {
      const detail = await this.once(this.api.draft(this.project().api, this.id()));
      if (!this.destroy.destroyed) this.latest.set(detail);
    } catch (error) {
      if (this.destroy.destroyed) return;
      if (!this.draft() && httpStatus(error) === 404) {
        this.conflict.set(false);
        this.message.set('No draft is visible for this ID yet. Saving will reuse the same draft ID.');
      } else this.error.set(commandProblem(error, 'Could not read the saved revision.'));
    } finally { this.busy.set(false); }
  }

  protected resolveConflict(keepLocal: boolean): void {
    const latest = this.latest();
    if (!latest || latest.draft.kind !== this.kind() || (keepLocal && (latest.draft.archived || !this.canEdit()))) return;
    if (keepLocal) {
      const { definition, settings } = this.unpack(latest);
      this.savedText.set(formatJsonSource(definition));
      this.savedSettings.set(settings);
      this.draft.set(latest.draft);
    } else {
      this.applyDetail(latest);
      if (!this.draftId()) void this.router.navigate([...this.listLink(), latest.draft.id], { replaceUrl: true });
    }
    this.latest.set(null);
    this.conflict.set(false);
    this.error.set('');
    this.message.set(keepLocal ? `Local edits are ready to save against revision ${latest.draft.revision}.`
      : `Loaded server revision ${latest.draft.revision}.`);
  }

  private applyDetail(detail: DraftDetail): void {
    if (detail.draft.kind !== this.kind()) throw new Error('Unexpected draft type.');
    const { definition, settings } = this.unpack(detail);
    this.draft.set(detail.draft);
    this.applyDefinition(definition, settings);
  }

  private unpack(detail: DraftDetail) {
    if (detail.draft.kind === 'agent') return { definition: detail.definitionText, settings: emptySettings };
    const bundle = detail.definition as WorkflowBundle;
    return {
      definition: jsonPropertySource(detail.definitionText, ['workflow']),
      settings: this.bundleSettings(bundle, jsonArraySources(detail.definitionText, ['agents'])),
    };
  }

  private bundleSettings(bundle: WorkflowBundle, inlineAgents: string[]): WorkflowSettings {
    return {
      provider: bundle.provider ?? '', model: bundle.modelVersionId ?? '', pins: bundle.agentDrafts ?? [],
      inlineAgents, taskVersions: bundle.taskVersions ?? [],
    };
  }

  private applyDefinition(definition: string, settings: WorkflowSettings): void {
    const text = formatJsonSource(definition);
    this.text.set(text);
    this.savedText.set(text);
    this.settings.set(settings);
    this.savedSettings.set(settings);
    this.pendingAgents.set([]);
    this.preview.set(null);
  }

  private importBundle(source: string): void {
    const bundle = JSON.parse(source) as WorkflowBundle;
    this.updateText(formatJsonSource(jsonPropertySource(source, ['workflow'])));
    this.settings.set(this.bundleSettings(bundle, []));
    const agents = jsonArraySources(source, ['agents']);
    this.pendingAgents.set(agents.map((definition, i) => ({
      id: crypto.randomUUID(), name: String(bundle.agents[i]['name']), definition,
    })));
    this.message.set('Definition loaded. Save it to create a draft revision.');
  }

  private setPin(pin: DraftPin): void {
    const otherPins = this.settings().pins.filter(item => item.id !== pin.id);
    if (otherPins.length + this.settings().inlineAgents.length >= 8) {
      this.error.set('A workflow can include up to eight authored agents.');
      return;
    }
    this.updateSettings({ pins: [...otherPins, pin] });
  }

  private fitsBody(payload: object | string): boolean {
    const body = typeof payload === 'string' ? payload : JSON.stringify(payload);
    if (new TextEncoder().encode(body).length <= 65_536) return true;
    this.error.set('The authoring request exceeds the 64 KiB API limit.');
    return false;
  }

  private once<T>(request: Observable<T>): Promise<T> {
    return firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
  }

  private async command<T>(request: Observable<T>, success: (result: T) => void | Promise<void>, revisionAware = false): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.message.set('');
    this.error.set('');
    try {
      const result = await this.once(request);
      if (!this.destroy.destroyed) await success(result);
    } catch (error) {
      if (this.destroy.destroyed) return;
      const status = httpStatus(error);
      if (revisionAware && (status === 409 || status === 0 || status >= 500)) this.conflict.set(true);
      this.error.set(commandProblem(error, 'The request could not be confirmed. Check the saved revision before continuing.'));
    } finally { this.busy.set(false); }
  }
}
