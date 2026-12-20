import { Component, afterNextRender, computed, inject, signal, viewChild } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { apiError, IdentityApi } from '../../core/identity-api';
import { ClientSecret, OAuthClient } from '../../core/identity-contracts';
import { ConsoleDialog } from '../../shared/console-dialog';
import { DirectoryTools, PageControls } from '../../shared/directory-tools';
import { Icon } from '../../shared/icon';
import { PagedDirectory } from '../../shared/paged-directory';

type ClientAction = 'details' | 'rotate' | 'revoke';
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

@Component({
  selector: 'wa-clients-page',
  imports: [ConsoleDialog, DirectoryTools, Icon, PageControls, ReactiveFormsModule],
  templateUrl: './clients-page.html',
})
export class ClientsPage {
  private readonly api = inject(IdentityApi);
  private readonly dialog = viewChild.required(ConsoleDialog);
  protected readonly directory = new PagedDirectory((search, page) => this.api.clients(search, page));
  protected readonly selection = signal<{ client: OAuthClient; action: ClientAction } | null>(null);
  protected readonly secret = signal<ClientSecret | null>(null);
  protected readonly scopes = signal<string[]>([]);
  protected readonly saving = signal(false);
  protected readonly error = signal('');
  protected readonly notice = signal('');
  protected readonly copyStatus = signal('');
  protected readonly kinds = { browser: 'Browser', managed: 'Machine', configured: 'Deployment', system: 'System' };
  protected readonly title = computed(() => {
    if (this.secret()) return 'Client secret';
    switch (this.selection()?.action) {
      case 'details': return 'Client details';
      case 'rotate': return 'Rotate credential';
      case 'revoke': return 'Revoke credential';
      default: return 'Register OAuth client';
    }
  });
  protected readonly form = inject(FormBuilder).nonNullable.group({
    clientId: ['', [Validators.required, Validators.maxLength(128), Validators.pattern(/^[a-zA-Z0-9._-]+$/)]],
    organizationId: ['', [Validators.required, Validators.pattern(guid)]],
    projectId: ['', [Validators.required, Validators.pattern(guid)]],
    scope: ['', Validators.required],
    audience: ['', [Validators.required, Validators.maxLength(512)]],
  });

  constructor() {
    void this.directory.load();
    if (inject(ActivatedRoute).snapshot.queryParamMap.get('action') === 'create') afterNextRender(() => this.open());
  }

  protected open(client?: OAuthClient, action?: ClientAction): void {
    this.selection.set(client && action ? { client, action } : null);
    this.form.reset();
    this.error.set('');
    this.copyStatus.set('');
    this.dialog().open();
    if (!client) void this.loadScopes();
  }

  protected close(): void { this.dialog().close(); }
  protected clear(): void { this.secret.set(null); }

  protected async save(): Promise<void> {
    const selection = this.selection();
    if (this.saving() || selection?.action === 'details' || (!selection && this.form.invalid)) return;
    this.saving.set(true);
    this.error.set('');
    this.notice.set('');
    try {
      if (selection) {
        const revision = selection.client.revision;
        if (!revision) return;
        const revoke = selection.action === 'revoke';
        const result = await this.api.changeCredential(selection.client.clientId, revision, revoke);
        if (result) this.secret.set(result);
        else {
          this.notice.set('Credential revoked.');
          this.close();
        }
      } else {
        this.secret.set(await this.api.registerClient(this.form.getRawValue()));
      }
      await this.directory.load();
    } catch (error) {
      this.error.set(apiError(error, selection ? undefined : 'This client ID is already registered.'));
    } finally {
      this.saving.set(false);
    }
  }

  protected async copy(): Promise<void> {
    const secret = this.secret();
    if (!secret) return;
    try {
      await navigator.clipboard.writeText(secret.secret);
      this.copyStatus.set('Copied to clipboard.');
    } catch {
      this.copyStatus.set('Clipboard access is unavailable. Select and copy the secret manually.');
    }
  }

  private async loadScopes(): Promise<void> {
    this.scopes.set([]);
    try { this.scopes.set((await this.api.configuration()).machineScopes); }
    catch (error) {
      if (!this.selection()) this.error.set(apiError(error));
    }
  }
}
