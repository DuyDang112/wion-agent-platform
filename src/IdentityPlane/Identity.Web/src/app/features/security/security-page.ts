import { Component, inject, signal } from '@angular/core';
import { apiError, IdentityApi } from '../../core/identity-api';
import { IdentityConfiguration } from '../../core/identity-contracts';
import { Icon } from '../../shared/icon';

@Component({ selector: 'wa-security-page', imports: [Icon], templateUrl: './security-page.html' })
export class SecurityPage {
  private readonly api = inject(IdentityApi);
  protected readonly config = signal<IdentityConfiguration | null>(null);
  protected readonly error = signal('');
  protected readonly endpoints = [
    { label: 'OpenID discovery', path: '/.well-known/openid-configuration' },
    { label: 'Authorization', path: '/connect/authorize' },
    { label: 'Token', path: '/connect/token' },
    { label: 'Revocation', path: '/connect/revoke' },
    { label: 'Introspection', path: '/connect/introspect' },
    { label: 'End session', path: '/connect/logout' },
  ];

  constructor() { void this.load(); }

  protected async load(): Promise<void> {
    this.error.set('');
    try { this.config.set(await this.api.configuration()); }
    catch (error) { this.error.set(apiError(error)); }
  }
}
