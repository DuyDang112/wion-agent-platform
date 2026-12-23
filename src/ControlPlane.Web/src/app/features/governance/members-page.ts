import { Component, computed, DestroyRef, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { firstValueFrom, of, startWith, switchMap, timeout } from 'rxjs';
import { httpStatus, problemCode } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { organizationApi, organizationRoute, projectApi, projectRoute } from '../../core/routing/console-paths';
import { ConsoleContext } from '../../core/workspace/console-context';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { MembershipApi, MembershipEntry, MembershipRole, organizationRoles, projectRoles } from './membership-api';

@Component({
  imports: [RouterLink, Icon, PageControls, StatusPanel],
  templateUrl: './members-page.html',
})
export class MembersPage {
  private readonly api = inject(MembershipApi);
  private readonly context = inject(ConsoleContext);
  private readonly destroy = inject(DestroyRef);
  protected readonly pageSize = 20;
  protected readonly offset = signal(0);
  private readonly refresh = signal(0);
  protected readonly workspace = computed(() => {
    const data = this.context.data();
    const org = data?.organizationAccess;
    if (!org) return null;
    const project = data.projectAccess;
    return project
      ? { api: projectApi(org.organization.id, project.project.id), link: projectRoute(org.organization.id, project.project.id),
        name: project.project.name, admin: project.admin, kind: 'Project', roles: projectRoles }
      : { api: organizationApi(org.organization.id), link: organizationRoute(org.organization.id),
        name: org.organization.name, admin: org.admin, kind: 'Organization', roles: organizationRoles };
  });
  private readonly query = computed(() => ({ workspace: this.workspace(), offset: this.offset(), attempt: this.refresh() }));
  protected readonly state = toSignal(toObservable(this.query).pipe(switchMap(({ workspace, offset }) => {
    if (!workspace) return of<RequestState<MembershipEntry[]>>({ status: 'loading' });
    if (!workspace.admin) return of<RequestState<MembershipEntry[]>>({ status: 'error', reason: 'denied' });
    return requestState(this.api.list(workspace.api, offset, this.pageSize + 1))
      .pipe(startWith<RequestState<MembershipEntry[]>>({ status: 'loading' }));
  })), { initialValue: { status: 'loading' } });

  protected readonly edit = signal<{ action: 'set' | 'remove'; subject: string } | null>(null);
  protected readonly subject = signal('');
  protected readonly role = signal<MembershipRole | ''>('');
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');

  constructor() {
    effect(() => {
      if (this.workspace()?.admin) return;
      this.close();
      this.notice.set('');
      this.offset.set(0);
    });
  }

  protected reload(): void {
    this.refresh.update(value => value + 1);
  }

  protected retry(): void {
    this.context.refresh();
    this.reload();
  }

  protected open(action: 'set' | 'remove', member?: MembershipEntry): void {
    this.edit.set({ action, subject: member?.subject ?? '' });
    this.subject.set(member?.subject ?? '');
    this.role.set(member?.role ?? '');
    this.notice.set('');
    this.error.set('');
  }

  protected close(): void {
    this.edit.set(null);
    this.subject.set('');
    this.role.set('');
    this.error.set('');
  }

  protected changeRole(value: string): void {
    const roles: readonly MembershipRole[] = this.workspace()?.roles ?? [];
    this.role.set(roles.find(role => role === value) ?? '');
  }

  protected async save(): Promise<void> {
    const edit = this.edit();
    const workspace = this.workspace();
    if (!edit || !workspace?.admin || this.busy()) return;
    const subject = this.subject();
    const role = edit.action === 'set' ? this.role() : null;
    if (!subject.trim() || subject.length > 256 || subject.startsWith('service:') || role === '') {
      this.error.set('Enter a human subject and select a role.');
      return;
    }

    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.set(workspace.api, subject, role).pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (this.destroy.destroyed || this.workspace()?.api !== workspace.api) return;
      this.close();
      this.notice.set(role === null ? 'Membership removed.' : 'Membership saved.');
      this.reload();
      this.context.refresh();
    } catch (error) {
      if (this.destroy.destroyed || this.workspace()?.api !== workspace.api) return;
      const status = httpStatus(error);
      if (status === 403) {
        this.close();
        this.context.refresh();
        this.reload();
      } else if (problemCode(error) === 'last_organization_admin') {
        this.error.set('An organization must keep at least one administrator.');
      } else if (status === 422) {
        this.error.set('Check the subject and role.');
      } else if (status === 429) {
        this.error.set('Too many requests. Wait a moment before trying again.');
      } else {
        this.close();
        this.error.set('The change could not be confirmed. Review the refreshed member list before making another change.');
        this.reload();
        this.context.refresh();
      }
    } finally {
      this.busy.set(false);
    }
  }
}
