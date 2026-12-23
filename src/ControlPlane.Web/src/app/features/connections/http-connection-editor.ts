import { Component, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, Observable, timeout } from 'rxjs';
import { parseObject, prettyJson } from '../../shared/json-object';
import { connectionProblem, HttpConnectionDefinition, HttpConnectionsApi } from './http-connections-api';

@Component({
  selector: 'wa-http-connection-editor',
  template: `
    <section class="panel feature-card" aria-label="Connection publication">
      <h2>Publish connection version</h2>
      <p>Use an origin approved by your operator. Enter credential material after publication.</p>
      <form autocomplete="off" (submit)="$event.preventDefault(); publish(definition.value)">
        <fieldset [disabled]="busy()">
          <details>
            <summary>Import connection YAML</summary>
            <label>Connection YAML <textarea #yaml rows="8" spellcheck="false"></textarea></label>
            <button type="button" class="button" (click)="importYaml(yaml)">Import YAML</button>
          </details>
          <label>Connection definition (JSON)
            <textarea #definition [value]="source()" rows="12" spellcheck="false" required
              (input)="source.set(definition.value)"></textarea>
          </label>
          <div class="actions">
            <button type="submit" class="button primary">Publish connection</button>
            <button type="button" class="button subtle" (click)="closed.emit()">Cancel</button>
          </div>
        </fieldset>
      </form>
      @if (error()) { <p class="notice danger" role="alert">{{ error() }}</p> }
    </section>
  `,
})
export class HttpConnectionEditor {
  readonly scope = input.required<string>();
  readonly closed = output<void>();
  readonly published = output<string>();
  private readonly api = inject(HttpConnectionsApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly source = signal(prettyJson({
    apiVersion: 'wionagent.io/connection/v1',
    name: '',
    version: 1,
    kind: 'http',
    origin: '',
    authentication: { type: 'none' },
    operations: [],
  } satisfies HttpConnectionDefinition));

  protected importYaml(yaml: HTMLTextAreaElement): void {
    if (!yaml.value.trim()) {
      this.error.set('Enter a connection YAML declaration.');
      return;
    }
    void this.submit(this.api.importYaml(this.scope(), yaml.value), definition => {
      this.source.set(prettyJson(definition));
      yaml.value = '';
    }, 'The YAML could not be imported.');
  }

  protected publish(text: string): void {
    const definition = parseObject(text) as HttpConnectionDefinition | null;
    if (!definition) {
      this.error.set('Enter a JSON object for the connection definition.');
      return;
    }
    void this.submit(this.api.publishConnection(this.scope(), definition), result => {
      this.published.emit(result.connectionId);
    }, 'Publication could not be confirmed. Check HTTP Connections before trying again.');
  }

  private async submit<T>(request: Observable<T>, accept: (value: T) => void, fallback: string): Promise<void> {
    if (this.busy()) return;
    this.error.set('');
    this.busy.set(true);
    try {
      const response = await firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) accept(response);
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(connectionProblem(error, 'This version already exists with different content. Use a new version.', fallback));
      }
    } finally {
      this.busy.set(false);
    }
  }
}
