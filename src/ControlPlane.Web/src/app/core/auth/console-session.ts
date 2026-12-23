import { computed, Injectable, signal } from '@angular/core';
import { InMemoryWebStorage, UserManager, WebStorageStateStore } from 'oidc-client-ts';
import { consoleDestination } from '../routing/console-paths';

export const webClientId = 'wionagent-web';
export const logoutRedirect = `${location.origin}/console/welcome`;

@Injectable({ providedIn: 'root' })
export class ConsoleSession {
  private readonly accessToken = signal<string | null>(null);
  readonly token = this.accessToken.asReadonly();
  readonly signedIn = computed(() => this.accessToken() !== null);
  private localProfile?: Promise<boolean>;

  private readonly manager = new UserManager({
    authority: `${location.origin}/`,
    client_id: webClientId,
    redirect_uri: `${location.origin}/console/callback`,
    response_type: 'code',
    scope: 'openid profile offline_access wionagent_api',
    loadUserInfo: false,
    monitorSession: false,
    automaticSilentRenew: true,
    userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
    stateStore: new WebStorageStateStore({ store: sessionStorage, prefix: 'wion.console.oidc.' }),
  });

  constructor() {
    this.manager.events.addUserLoaded(user => this.accessToken.set(user.expired ? null : user.access_token));
    this.manager.events.addUserUnloaded(() => this.accessToken.set(null));
    this.manager.events.addAccessTokenExpired(() => void this.clear());
  }

  begin(next: unknown): Promise<void> {
    return this.manager.signinRedirect({ state: { next: consoleDestination(next) } });
  }

  usesLocalAuth(): Promise<boolean> {
    return this.localProfile ??= fetch('/console/auth-mode.json', { cache: 'no-store' })
      .then(async response => response.ok && (await response.json()).mode === 'local')
      .catch(() => false);
  }

  async startLocal(token: string): Promise<void> {
    const response = await fetch('/v1/access', {
      headers: { Authorization: `Bearer ${token}` },
      cache: 'no-store',
      credentials: 'omit',
      redirect: 'error',
    });
    if (!response.ok) throw new Error('Local authentication failed.');
    this.accessToken.set(token);
  }

  async complete(callback: string): Promise<string> {
    const user = await this.manager.signinRedirectCallback(callback);
    if (!this.signedIn()) {
      await this.clear();
      throw new Error('The sign-in response has expired.');
    }
    return consoleDestination((user.state as { next?: unknown } | undefined)?.next);
  }

  reject(token: string): void {
    if (token === this.accessToken()) void this.clear();
  }

  async clear(): Promise<void> {
    this.accessToken.set(null);
    await this.manager.removeUser();
  }
}
