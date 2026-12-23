import { Component, DestroyRef, inject, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, timeout } from 'rxjs';
import { httpStatus } from '../../core/http/command-problem';
import { ModelsApi, ModelVersion, Provider, providers } from '../models/models-api';

@Component({ selector: 'wa-register-model-form', templateUrl: './register-model-form.html' })
export class RegisterModelForm {
  readonly registered = output<ModelVersion>();
  readonly checkCatalog = output<void>();
  private readonly api = inject(ModelsApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly providers = providers;
  protected readonly provider = signal<Provider>('mock');
  protected readonly opened = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');

  protected selectProvider(value: string): void {
    const provider = providers.find(item => item === value);
    if (provider) this.provider.set(provider);
  }

  protected close(): void {
    this.error.set('');
    this.provider.set('mock');
    this.opened.set(false);
  }

  protected async register(name: string, input: string, output: string, cached: string): Promise<void> {
    if (this.busy()) return;
    const provider = this.provider();
    const rate = /^\d+(?:\.\d{1,12})?$/;
    if (![input, output, cached].every(value => rate.test(value) && Number(value) <= 0.001) ||
        Number(cached) > Number(input)) {
      this.error.set('Enter USD rates between 0 and 0.001 with up to 12 decimal places. Cached input cannot exceed input.');
      return;
    }
    if ((provider === 'openai' || provider === 'anthropic') && (!Number(input) || !Number(output)) ||
        provider === 'anthropic' && Number(cached) !== Number(input)) {
      this.error.set('Use positive input and output rates for OpenAI and Anthropic. Anthropic cached input must equal input.');
      return;
    }

    this.busy.set(true);
    this.error.set('');
    try {
      const row = await firstValueFrom(this.api.register({
        provider,
        modelName: provider === 'mock' ? null : name.trim() || null,
        inputUsdPerToken: Number(input),
        outputUsdPerToken: Number(output),
        cachedInputUsdPerToken: Number(cached),
      }).pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (this.destroy.destroyed) return;
      this.close();
      this.registered.emit(row);
    } catch (error) {
      if (this.destroy.destroyed) return;
      const status = httpStatus(error);
      const message = status === 409 ? 'This exact model and rate card already exist. Review the catalog.'
        : status === 422 ? 'The server rejected this adapter model or rate card. Check the exact model name and rates.'
        : status === 403 ? 'The server denied platform administration.'
        : 'Registration could not be confirmed. Check the catalog before trying again.';
      this.error.set(message);
      this.checkCatalog.emit();
    } finally {
      this.busy.set(false);
    }
  }
}
