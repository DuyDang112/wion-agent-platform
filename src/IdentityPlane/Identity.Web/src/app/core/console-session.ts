import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { InMemoryWebStorage, UserManager, WebStorageStateStore } from 'oidc-client-ts';
import { firstValueFrom } from 'rxjs';
import { Operator } from './identity-contracts';

const clientId = 'wionagent-identity-console';
const consolePath = '/identity/';

export function consoleDestination(path: unknown): string {
  return path === '/users' || path === '/clients' || path === '/security' ? path : '/';
}

@Injectable({ providedIn: 'root' })
export class ConsoleSession {
  private readonly http = inject(HttpClient);
  private readonly currentOperator = signal<Operator | null>(null);
  readonly operator = this.currentOperator.asReadonly();
  private readonly manager = new UserManager({
    authority: location.origin + '/',
    client_id: clientId,
    redirect_uri: location.origin + consolePath + 'callback',
    response_type: 'code',
    scope: 'openid profile offline_access wionagent_api',
    loadUserInfo: false,
    monitorSession: false,
    automaticSilentRenew: true,
    userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
    stateStore: new WebStorageStateStore({ store: sessionStorage, prefix: 'wion.identity.oidc.' }),
  });

  constructor() {
    this.manager.events.addAccessTokenExpired(() => void this.clear());
  }

  begin(path: unknown): Promise<void> {
    return this.manager.signinRedirect({ state: { next: consoleDestination(path) } });
  }

  async complete(callback: string): Promise<string> {
    const user = await this.manager.signinRedirectCallback(callback);
    try {
      const operator = await firstValueFrom(this.http.get<Operator>('/v1/identity/me', {
        headers: { Authorization: 'Bearer ' + user.access_token },
      }));
      this.currentOperator.set(operator);
      return consoleDestination((user.state as { next?: unknown } | undefined)?.next);
    } catch (error) {
      await this.clear();
      throw error;
    }
  }

  async accessToken(): Promise<string> {
    const user = await this.manager.getUser();
    if (!user || user.expired || !this.currentOperator()) throw new HttpErrorResponse({ status: 401 });
    return user.access_token;
  }

  async clear(): Promise<void> {
    this.currentOperator.set(null);
    await this.manager.removeUser();
  }
}
