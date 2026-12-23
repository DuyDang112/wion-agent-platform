import { DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, Observable, timeout } from 'rxjs';
import { httpStatus } from '../../core/http/command-problem';
import { isScopeId } from '../../core/routing/console-paths';
import { injectProjectRoute } from '../../core/workspace/project-route';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { CustomRolePicker } from './custom-role-picker';
import { projectAdminList } from './project-admin-list';
import { CreateServiceAccount, IssuedAccount, ProjectGovernanceApi, ServiceAccount } from './project-governance-api';

type AccountEdit = { kind: 'create' } | { kind: 'rotate' | 'revoke'; account: ServiceAccount };

@Component({
  imports: [CustomRolePicker, DatePipe, Icon, PageControls, StatusPanel],
  templateUrl: './service-accounts-page.html',
})
export class ServiceAccountsPage {
  private readonly api = inject(ProjectGovernanceApi);
  private readonly destroy = inject(DestroyRef);
  private readonly route = injectProjectRoute();
  protected readonly project = this.route.project;
  protected readonly list = projectAdminList(this.project, (api, offset, limit) => this.api.accounts(api, offset, limit));
  protected readonly edit = signal<AccountEdit | null>(null);
  protected readonly name = signal('');
  protected readonly roleId = signal('');
  protected readonly days = signal('30');
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly issued = signal<IssuedAccount | null>(null);
  protected readonly pending = signal<CreateServiceAccount | null>(null);

  constructor() {
    effect(() => {
      const state = this.list.state();
      const denied = state.status === 'error' && (state.reason === 'denied' || state.reason === 'session');
      if (this.project()?.access.admin && !denied) return;
      this.close();
      this.notice.set('');
      this.issued.set(null);
    });
  }

  protected open(edit: AccountEdit): void {
    this.close();
    this.notice.set('');
    this.issued.set(null);
    this.edit.set(edit);
    this.days.set('30');
  }

  protected close(): void {
    this.edit.set(null);
    this.name.set('');
    this.roleId.set('');
    this.pending.set(null);
    this.error.set('');
  }

  protected reload(): void {
    this.route.refreshAccess();
    this.list.reload();
  }

  protected async save(): Promise<void> {
    const scope = this.project();
    const edit = this.edit();
    if (!scope?.access.admin || !edit || this.busy()) return;

    const api = scope.api;
    const lifetimeDays = Number(this.days());
    if (edit.kind !== 'revoke' && (!Number.isInteger(lifetimeDays) || lifetimeDays < 1 || lifetimeDays > 90)) {
      this.error.set('Enter a lifetime of 1 to 90 days.');
      return;
    }
    const previousCreate = this.pending();
    if (edit.kind === 'create' && !previousCreate && (!this.name().trim() || !isScopeId(this.roleId()))) {
      this.error.set('Enter an account name and select a custom role.');
      return;
    }

    this.busy.set(true);
    this.error.set('');
    try {
      if (edit.kind === 'create') {
        const request = previousCreate ?? { id: crypto.randomUUID(), name: this.name(), roleId: this.roleId(), lifetimeDays };
        this.pending.set(request);
        const issued = await this.request(this.api.createAccount(api, request));
        if (this.canShowResult(api)) this.showIssued(issued);
      } else if (edit.kind === 'rotate') {
        const issued = await this.request(this.api.rotateAccount(api, edit.account.id, {
          expectedRevision: edit.account.revision, lifetimeDays,
        }));
        if (this.canShowResult(api)) this.showIssued(issued);
      } else {
        await this.request(this.api.revokeAccount(api, edit.account.id, edit.account.revision));
        if (this.canShowResult(api)) {
          this.close();
          this.notice.set('Service account revoked.');
          this.reload();
        }
      }
    } catch (error) {
      if (this.canShowResult(api)) this.showFailure(error, edit);
    } finally {
      this.busy.set(false);
    }
  }

  private showIssued(issued: IssuedAccount): void {
    this.close();
    this.issued.set(issued);
    this.reload();
  }

  private showFailure(error: unknown, edit: AccountEdit): void {
    const status = httpStatus(error);
    if (status === 403) {
      this.close();
      this.reload();
    } else if (status === 422 || status === 404 || status === 429) {
      if (edit.kind === 'create' && status !== 429) this.pending.set(null);
      this.error.set(status === 429 ? 'Too many requests. Wait a moment before trying again.'
        : 'Check the role and account details in this project.');
    } else {
      const expectedAccount = this.pending()?.id;
      if (edit.kind !== 'create' || status === 409) this.close();
      this.error.set(edit.kind === 'create'
        ? `Creation of account ${expectedAccount ?? ''} could not be confirmed. If it exists in the list, rotate it to issue a token.`
        : 'The change could not be confirmed. Review the current account metadata before taking another action.');
      this.reload();
    }
  }

  private canShowResult(api: string): boolean {
    const scope = this.project();
    return !this.destroy.destroyed && scope?.api === api && scope.access.admin;
  }

  private request<T>(request: Observable<T>): Promise<T> {
    return firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
  }
}
