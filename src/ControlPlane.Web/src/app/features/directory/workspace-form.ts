import { Component, computed, DestroyRef, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { firstValueFrom, Observable, timeout } from 'rxjs';
import { httpStatus } from '../../core/http/command-problem';
import { organizationApi, organizationRoute, projectApi, projectRoute } from '../../core/routing/console-paths';
import { ConsoleContext } from '../../core/workspace/console-context';
import { DirectoryEntry, WorkspaceApi } from '../../core/workspace/workspace-api';
import { CreateWorkspace, DirectoryCommands } from './directory-commands';

@Component({ selector: 'wa-workspace-form', templateUrl: './workspace-form.html' })
export class WorkspaceForm {
  readonly org = input<string>();
  readonly project = input<string>();
  readonly entry = input<DirectoryEntry>();
  private readonly commands = inject(DirectoryCommands);
  private readonly api = inject(WorkspaceApi);
  private readonly context = inject(ConsoleContext);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  protected readonly kind = computed(() => this.project() || (!this.entry() && this.org()) ? 'project' : 'organization');
  protected readonly opened = signal(false);
  protected readonly name = signal('');
  protected readonly budget = signal('');
  protected readonly expectedName = signal('');
  protected readonly currentName = signal<string | null>(null);
  protected readonly checkName = signal(false);
  protected readonly pending = signal<CreateWorkspace | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');

  protected open(): void {
    const name = this.entry()?.name ?? '';
    this.name.set(name);
    this.expectedName.set(name);
    this.budget.set('');
    this.currentName.set(null);
    this.checkName.set(false);
    this.pending.set(null);
    this.error.set('');
    this.notice.set('');
    this.opened.set(true);
  }

  protected async submit(): Promise<void> {
    if (this.busy() || this.checkName()) return;
    const name = this.name();
    if (!name.trim() || name.length > 128) {
      this.error.set('Enter a name of 1 to 128 characters.');
      return;
    }

    this.error.set('');
    this.busy.set(true);
    try {
      if (this.entry()) {
        const org = this.org()!;
        const project = this.project();
        await this.run(this.commands.rename(project ? projectApi(org, project) : organizationApi(org), {
          name, expectedName: this.expectedName(),
        }));
        if (this.destroy.destroyed) return;
        this.notice.set('Name saved.');
        this.opened.set(false);
        this.context.refresh();
      } else {
        const budgetUsd = this.budget().trim().replace(/^0+(?=\d)/, '');
        if (!/^(?:0|[1-9][0-9]{0,8}|1000000000)(?:\.[0-9]{1,8})?$/.test(budgetUsd) ||
            /^1000000000\.0*[1-9]/.test(budgetUsd)) {
          this.error.set('Enter a USD budget from 0 to 1,000,000,000 with up to eight decimal places.');
          return;
        }
        await this.create({ id: crypto.randomUUID(), name, budgetUsd });
      }
    } catch (error) {
      if (this.destroy.destroyed) return;
      if (httpStatus(error) === 409 || !httpStatus(error) || httpStatus(error) >= 500) {
        this.checkName.set(true);
        await this.readName();
      } else {
        this.showFailure(error);
      }
    } finally {
      this.busy.set(false);
    }
  }

  protected async checkCreation(): Promise<void> {
    const pending = this.pending();
    if (!pending || this.busy()) return;
    this.busy.set(true);
    if (await this.findCreated(pending.id)) {
      this.pending.set(null);
    } else if (!this.destroy.destroyed) {
      this.error.set('Creation is still unconfirmed. You can retry using the same workspace ID.');
    }
    this.busy.set(false);
  }

  protected async retryCreation(): Promise<void> {
    const pending = this.pending();
    if (!pending || this.busy()) return;
    this.busy.set(true);
    await this.create(pending);
    this.busy.set(false);
  }

  protected async reloadName(): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    await this.readName();
    this.busy.set(false);
  }

  protected useCurrentName(): void {
    const name = this.currentName();
    if (name === null || this.busy()) return;
    this.expectedName.set(name);
    this.currentName.set(null);
    this.checkName.set(false);
    this.error.set('');
  }

  private async readName(): Promise<void> {
    try {
      const org = this.org()!;
      const project = this.project();
      const current = project ? (await this.run(this.api.projectAccess(org, project))).project
        : (await this.run(this.api.organizationAccess(org))).organization;
      if (this.destroy.destroyed) return;
      this.currentName.set(current.name);
      this.error.set('Review the current name before saving your changes.');
    } catch (error) {
      if (!this.destroy.destroyed) this.showFailure(error);
    }
  }

  private async create(request: CreateWorkspace): Promise<void> {
    try {
      const reply = await this.run(this.commands.create(this.org(), request));
      if (this.destroy.destroyed) return;
      if (reply.status === 201 && reply.body?.id === request.id) {
        await this.openCreated(request.id);
        return;
      }
    } catch (error) {
      if (this.destroy.destroyed) return;
      const status = httpStatus(error);
      if (status >= 400 && status < 500 && status !== 408 && status !== 409) {
        this.showFailure(error);
        return;
      }
    }

    this.pending.set(request);
    if (await this.findCreated(request.id)) return;
    if (!this.destroy.destroyed) this.error.set('Creation could not be confirmed. Check or retry the same workspace ID.');
  }

  private async findCreated(id: string): Promise<boolean> {
    const org = this.org();
    try {
      const entry = org ? (await this.run(this.api.projectAccess(org, id))).project
        : (await this.run(this.api.organizationAccess(id))).organization;
      if (this.destroy.destroyed || entry.id !== id) return false;
      await this.openCreated(id);
      return true;
    } catch {
      return false;
    }
  }

  private async openCreated(id: string): Promise<void> {
    const org = this.org();
    await this.router.navigate(org ? projectRoute(org, id) : organizationRoute(id));
  }

  private showFailure(error: unknown): void {
    const status = httpStatus(error);
    this.error.set(status === 403 ? 'The server denied this action under your current permissions.'
      : status === 422 ? 'Check the name and any budget value, then try again.'
      : status === 429 ? 'Too many requests. Wait a moment before trying again.'
      : 'The workspace change could not be confirmed. Check the current workspace.');
    if (status === 403) this.context.refresh();
  }

  private run<T>(request: Observable<T>): Promise<T> {
    return firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
  }
}
