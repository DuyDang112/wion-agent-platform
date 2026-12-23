import { Component, computed, DestroyRef, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom, Observable, of, startWith, switchMap, timeout } from 'rxjs';
import { httpStatus } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ProjectGovernanceApi, ProjectSettings } from './project-governance-api';

type EditableSettings = Omit<ProjectSettings, 'revision'>;
type SettingsChanges = Partial<EditableSettings>;

@Component({ imports: [Icon, StatusPanel], templateUrl: './project-settings-page.html' })
export class ProjectSettingsPage {
  private readonly api = inject(ProjectGovernanceApi);
  private readonly destroy = inject(DestroyRef);
  private readonly route = injectProjectRoute();
  protected readonly project = this.route.project;
  private readonly root = computed(() => {
    const scope = this.project();
    return scope?.access.admin ? scope.api : null;
  });
  private readonly reads = signal(0);
  private readonly query = computed(() => ({ root: this.root(), read: this.reads() }));
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ root }) => {
    if (!root) return of<RequestState<ProjectSettings>>({ status: 'error', reason: 'denied' });
    return requestState(this.api.settings(root).pipe(timeout(15_000)))
      .pipe(startWith<RequestState<ProjectSettings>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  private readonly saved = signal<ProjectSettings | null>(null);
  protected readonly changes = signal<SettingsChanges>({});
  protected readonly dirty = computed(() => Object.keys(this.changes()).length > 0);
  private readonly baseline = computed(() => {
    const result = this.state();
    return this.saved() ?? (result.status === 'ready' ? result.value : null);
  });
  protected readonly draft = computed(() => {
    const saved = this.baseline();
    return this.root() && saved ? { ...saved, ...this.changes() } : null;
  });

  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly needsReview = signal(false);
  protected readonly latest = signal<ProjectSettings | null>(null);

  constructor() {
    effect(() => {
      if (this.root()) return;
      this.saved.set(null);
      this.changes.set({});
      this.latest.set(null);
      this.needsReview.set(false);
      this.notice.set('');
      this.error.set('');
    });
  }

  protected retry(): void {
    this.route.refreshAccess();
    this.reads.update(value => value + 1);
  }

  protected change<K extends keyof EditableSettings>(field: K, value: EditableSettings[K]): void {
    const baseline = this.baseline();
    this.changes.update(changes => {
      const next = { ...changes, [field]: value };
      if (baseline?.[field] === value) delete next[field];
      return next;
    });
    this.notice.set('');
  }

  protected async save(): Promise<void> {
    const settings = this.draft();
    const root = this.root();
    if (!settings || !root || !this.dirty() || this.busy() || this.needsReview()) return;

    this.busy.set(true);
    this.error.set('');
    try {
      const saved = await this.request(this.api.setSettings(root, settings));
      if (this.destroy.destroyed || this.root() !== root) return;
      this.saved.set(saved);
      this.changes.set({});
      this.notice.set(`Settings saved at revision ${saved.revision}.`);
    } catch (error) {
      if (this.destroy.destroyed || this.root() !== root) return;
      const status = httpStatus(error);
      if (status === 403) {
        this.route.refreshAccess();
        this.error.set('The server denied the settings change under your current permissions.');
      } else if (status === 422) {
        this.error.set('Check the run limits and enable the selected default provider.');
      } else if (status === 429) {
        this.error.set('Too many requests. Wait a moment before trying again.');
      } else {
        this.needsReview.set(true);
        await this.loadLatest(root);
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected async readLatest(): Promise<void> {
    const root = this.root();
    if (!root || this.busy()) return;
    this.busy.set(true);
    await this.loadLatest(root);
    this.busy.set(false);
  }

  protected resolve(keepChanges: boolean): void {
    const latest = this.latest();
    if (!latest || this.busy()) return;
    this.saved.set(latest);
    if (!keepChanges) this.changes.set({});
    this.latest.set(null);
    this.needsReview.set(false);
    this.error.set('');
  }

  private async loadLatest(root: string): Promise<void> {
    try {
      const latest = await this.request(this.api.settings(root));
      if (this.destroy.destroyed || this.root() !== root) return;
      this.latest.set(latest);
      this.error.set('Review the saved settings before applying your edits.');
    } catch (error) {
      if (this.destroy.destroyed || this.root() !== root) return;
      this.error.set('The settings change could not be confirmed. Read the saved settings to continue.');
      if (httpStatus(error) === 403) this.route.refreshAccess();
    }
  }

  private request<T>(request: Observable<T>): Promise<T> {
    return firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
  }
}
