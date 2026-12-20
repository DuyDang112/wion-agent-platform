import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { ConsoleSession } from './console-session';
import {
  ClientRegistration, ClientSecret, FormToken, IdentityConfiguration, IdentityUser, OAuthClient, Overview, Page, UserAction,
} from './identity-contracts';

@Injectable({ providedIn: 'root' })
export class IdentityApi {
  private readonly http = inject(HttpClient);
  private readonly session = inject(ConsoleSession);

  overview() { return this.request<Overview>('GET', '/overview'); }
  configuration() { return this.request<IdentityConfiguration>('GET', '/configuration'); }
  users(search: string, page: number) { return this.list<IdentityUser>('/users', search, page); }
  clients(search: string, page: number) { return this.list<OAuthClient>('/clients', search, page); }
  createUser(username: string, password: string) {
    return this.request<{ subject: string }>('POST', '/users', { username, password });
  }
  changeUser(subject: string, action: UserAction) {
    return this.request<void>('POST', '/users/' + encodeURIComponent(subject) + '/' + action);
  }
  registerClient(registration: ClientRegistration) {
    return this.request<ClientSecret>('POST', '/clients', registration);
  }
  changeCredential(clientId: string, expectedRevision: string, revoke: boolean) {
    return this.request<ClientSecret | null>('PUT', '/clients/' + encodeURIComponent(clientId) + '/credential',
      { expectedRevision, revoke });
  }
  loginToken(returnUrl: string) {
    return firstValueFrom(this.http.get<FormToken>('/identity/interaction/login', { params: { returnUrl } }));
  }
  logoutToken() { return firstValueFrom(this.http.get<FormToken>('/identity/interaction/logout')); }

  private list<T>(path: string, search: string, page: number) {
    return this.request<Page<T>>('GET', path, undefined, new HttpParams().set('search', search).set('page', page));
  }

  private async request<T>(method: string, path: string, body?: unknown, params?: HttpParams): Promise<T> {
    try {
      const token = await this.session.accessToken();
      return await firstValueFrom(this.http.request<T>(method, '/v1/identity' + path, {
        headers: { Authorization: 'Bearer ' + token }, body, params,
      }));
    } catch (error) {
      if (error instanceof HttpErrorResponse && (error.status === 401 || error.status === 403)) await this.session.clear();
      throw error;
    }
  }
}

export function apiError(error: unknown, conflict = 'This record has changed. Refresh and try again.'): string {
  if (error instanceof HttpErrorResponse) {
    switch (error.status) {
      case 400: return 'Check the supplied values and try again.';
      case 401: return 'Your session has ended. Sign in again.';
      case 403: return 'This account does not have access to the Identity Plane.';
      case 404: return 'This record no longer exists.';
      case 409: return conflict;
      case 429: return 'Identity Plane is busy. Try again in a moment.';
    }
  }
  return 'Could not reach the Identity Plane. Try again.';
}
