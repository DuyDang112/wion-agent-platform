import { signal } from '@angular/core';
import { apiError } from '../core/identity-api';
import { Page } from '../core/identity-contracts';

export class PagedDirectory<T> {
  readonly result = signal<Page<T> | null>(null);
  readonly loading = signal(false);
  readonly error = signal('');
  private term = '';
  private request = 0;

  constructor(private readonly read: (search: string, page: number) => Promise<Page<T>>) {}

  search(value: string): Promise<void> {
    this.term = value.trim();
    return this.load(1);
  }

  async load(page = this.result()?.page ?? 1): Promise<void> {
    const request = ++this.request;
    this.loading.set(true);
    this.error.set('');
    try {
      const result = await this.read(this.term, page);
      if (request === this.request) this.result.set(result);
    } catch (error) {
      if (request === this.request) {
        this.result.set(null);
        this.error.set(apiError(error));
      }
    } finally {
      if (request === this.request) this.loading.set(false);
    }
  }
}
