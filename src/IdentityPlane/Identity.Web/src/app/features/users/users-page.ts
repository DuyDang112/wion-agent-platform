import { Component, afterNextRender, inject, signal, viewChild } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { ConsoleSession } from '../../core/console-session';
import { apiError, IdentityApi } from '../../core/identity-api';
import { IdentityUser, UserAction } from '../../core/identity-contracts';
import { ConsoleDialog } from '../../shared/console-dialog';
import { DirectoryTools, PageControls } from '../../shared/directory-tools';
import { Icon } from '../../shared/icon';
import { PagedDirectory } from '../../shared/paged-directory';

const actions: Record<UserAction, { title: string; description: string; success: string }> = {
  disable: { title: 'Disable user', description: 'This blocks sign-in and revokes active sessions.', success: 'User disabled.' },
  enable: { title: 'Enable user', description: 'This allows the user to sign in again.', success: 'User enabled.' },
  'revoke-sessions': {
    title: 'Revoke sessions', description: 'This signs the user out of active WionAgent sessions.', success: 'User sessions revoked.',
  },
};

@Component({
  selector: 'wa-users-page',
  imports: [ConsoleDialog, DirectoryTools, Icon, PageControls, ReactiveFormsModule],
  templateUrl: './users-page.html',
})
export class UsersPage {
  private readonly api = inject(IdentityApi);
  private readonly dialog = viewChild.required(ConsoleDialog);
  protected readonly actor = inject(ConsoleSession).operator;
  protected readonly directory = new PagedDirectory((search, page) => this.api.users(search, page));
  protected readonly selected = signal<{ user: IdentityUser; action: UserAction } | null>(null);
  protected readonly actions = actions;
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly form = inject(FormBuilder).nonNullable.group({
    username: ['', [Validators.required, Validators.maxLength(128), Validators.pattern(/^[a-zA-Z0-9@._+\-]+$/)]],
    password: ['', [Validators.required, Validators.minLength(12), Validators.maxLength(512)]],
  });

  constructor() {
    void this.directory.load();
    if (inject(ActivatedRoute).snapshot.queryParamMap.get('action') === 'create') afterNextRender(() => this.open());
  }

  protected open(user?: IdentityUser, action?: UserAction): void {
    this.selected.set(user && action ? { user, action } : null);
    this.form.reset();
    this.error.set('');
    this.dialog().open();
  }

  protected close(): void { this.dialog().close(); }
  protected clear(): void { this.form.reset(); }

  protected async save(): Promise<void> {
    const selected = this.selected();
    if (this.saving() || (!selected && this.form.invalid)) return;
    this.saving.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      if (selected) {
        await this.api.changeUser(selected.user.subject, selected.action);
        this.notice.set(actions[selected.action].success);
      } else {
        const { username, password } = this.form.getRawValue();
        await this.api.createUser(username, password);
        this.notice.set('User created.');
      }
      this.close();
      await this.directory.load();
    } catch (error) {
      this.error.set(apiError(error, selected ? undefined : 'Username is already in use or the password does not meet Identity policy.'));
    } finally {
      this.saving.set(false);
    }
  }
}
