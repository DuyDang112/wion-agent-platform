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
import { CustomRole, ProjectGovernanceApi, ProjectPermission, projectPermissions, RoleBinding } from './project-governance-api';

@Component({
  imports: [CustomRolePicker, Icon, PageControls, StatusPanel],
  templateUrl: './roles-page.html',
})
export class RolesPage {
  private readonly api = inject(ProjectGovernanceApi);
  private readonly destroy = inject(DestroyRef);
  private readonly route = injectProjectRoute();
  protected readonly project = this.route.project;
  protected readonly permissions = projectPermissions;
  protected readonly roles = projectAdminList(this.project, (api, offset, limit) => this.api.roles(api, offset, limit));
  protected readonly bindings = projectAdminList(this.project, (api, offset, limit) => this.api.bindings(api, offset, limit));
  protected readonly role = signal<CustomRole | null>(null);
  protected readonly currentRole = signal<CustomRole | null>(null);
  protected readonly binding = signal<{ subject: string; roleId: string; existing: boolean; remove: boolean } | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');

  constructor() {
    effect(() => {
      if (this.project()?.access.admin) return;
      this.close();
      this.notice.set('');
    });
  }

  protected reload(): void {
    this.route.refreshAccess();
    this.roles.reload();
    this.bindings.reload();
  }

  protected editRole(role?: CustomRole): void {
    this.close();
    this.notice.set('');
    this.role.set(role ?? { id: crypto.randomUUID(), revision: 0, name: '', permissions: [] });
  }

  protected setName(name: string): void {
    this.role.update(role => role && { ...role, name });
  }

  protected toggle(permission: ProjectPermission, checked: boolean): void {
    this.role.update(role => role && {
      ...role, permissions: checked ? [...role.permissions, permission] : role.permissions.filter(value => value !== permission),
    });
  }

  protected useCurrentRevision(): void {
    const current = this.currentRole();
    if (!current) return;
    this.role.update(role => role && { ...role, revision: current.revision });
    this.currentRole.set(null);
    this.error.set('');
  }

  protected async saveRole(): Promise<void> {
    const role = this.role();
    const scope = this.project();
    if (!role || !scope?.access.admin || this.busy() || this.currentRole()) return;
    if (!role.name.trim() || !role.permissions.length) {
      this.error.set('Enter a role name and select at least one permission.');
      return;
    }
    const offset = this.roles.offset();
    await this.write(this.api.setRole(scope.api, role.id, {
      name: role.name, permissions: role.permissions, expectedRevision: role.revision,
    }), 'Role saved.', async () => {
      const current = (await this.request(this.api.roles(scope.api, offset, this.roles.pageSize + 1)))
        .find(entry => entry.id === role.id);
      if (current && !this.destroy.destroyed && this.project()?.api === scope.api) this.currentRole.set(current);
    });
  }

  protected editBinding(binding?: RoleBinding, remove = false): void {
    this.close();
    this.notice.set('');
    this.binding.set({ subject: binding?.subject ?? '', roleId: binding?.roleId ?? '', existing: !!binding, remove });
  }

  protected setSubject(subject: string): void {
    this.binding.update(binding => binding && { ...binding, subject });
  }

  protected selectRole(roleId: string): void {
    this.binding.update(binding => binding && { ...binding, roleId });
  }

  protected async saveBinding(): Promise<void> {
    const binding = this.binding();
    const scope = this.project();
    if (!binding || !scope?.access.admin || this.busy()) return;
    const { subject, roleId, remove } = binding;
    if (!subject.trim() || subject.startsWith('service:') || (!remove && !isScopeId(roleId))) {
      this.error.set('Enter a human subject and select a custom role.');
      return;
    }
    await this.write(this.api.setBinding(scope.api, { subject, roleId: remove ? null : roleId }),
      remove ? 'Role binding removed.' : 'Role binding saved.');
  }

  protected close(): void {
    this.role.set(null);
    this.currentRole.set(null);
    this.binding.set(null);
    this.error.set('');
  }

  private async write<T>(request: Observable<T>, success: string, reconcile?: () => Promise<void>): Promise<void> {
    const api = this.project()?.api;
    this.busy.set(true);
    this.error.set('');
    try {
      await this.request(request);
      if (this.destroy.destroyed || this.project()?.api !== api) return;
      this.close();
      this.notice.set(success);
      this.reload();
    } catch (error) {
      if (this.destroy.destroyed || this.project()?.api !== api) return;
      const status = httpStatus(error);
      if (status === 403) {
        this.close();
        this.route.refreshAccess();
      } else if (status === 422) {
        this.error.set('Check the requested role, permissions, or subject.');
      } else if (status === 404) {
        this.error.set('The selected role is unavailable in this project.');
        this.roles.reload();
      } else if (status === 429) {
        this.error.set('Too many requests. Wait a moment before trying again.');
      } else {
        if (!reconcile) this.close();
        this.error.set('The change could not be confirmed. Review the saved roles or bindings before trying again.');
        this.roles.reload();
        this.bindings.reload();
        if (reconcile && (status === 409 || status === 0 || status >= 500)) {
          try { await reconcile(); } catch { /* The unchanged draft remains available for review. */ }
        }
      }
    } finally {
      this.busy.set(false);
    }
  }

  private request<T>(request: Observable<T>): Promise<T> {
    return firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
  }
}
