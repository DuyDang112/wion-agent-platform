import { Component, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { IdentityApi, apiError } from '../../core/identity-api';
import { Overview } from '../../core/identity-contracts';
import { Icon } from '../../shared/icon';

@Component({ selector: 'wa-overview-page', imports: [Icon, RouterLink], templateUrl: './overview-page.html' })
export class OverviewPage {
  private readonly api = inject(IdentityApi);
  protected readonly data = signal<Overview | null>(null);
  protected readonly error = signal('');
  protected readonly loading = signal(false);

  constructor() { void this.load(); }

  protected async load(): Promise<void> {
    this.loading.set(true);
    this.error.set('');
    try { this.data.set(await this.api.overview()); }
    catch (error) { this.error.set(apiError(error)); }
    finally { this.loading.set(false); }
  }
}
