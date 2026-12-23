import { Component, computed, DestroyRef, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom, startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { parseObject, prettyJson } from '../../shared/json-object';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { connectionPageSize, connectionProblem, HttpConnectionsApi, HttpConnectionVersion, HttpOperationDefinition } from './http-connections-api';

const starterSchema = JSON.stringify({ type: 'object', properties: {}, additionalProperties: false });

@Component({
  selector: 'wa-http-operation-editor',
  template: `
    <form autocomplete="off" (submit)="$event.preventDefault(); publish(definition.value)">
      <fieldset [disabled]="busy()">
        <p>Publish an operation for connection version {{ version().version }}.</p>
        <label>Operation definition (JSON)
          <textarea #definition [value]="initial" rows="13" required spellcheck="false"></textarea>
        </label>
        <div class="actions">
          <button class="button primary" type="submit">Publish operation</button>
          <button class="button subtle" type="button" (click)="closed.emit()">Cancel</button>
        </div>
      </fieldset>
      @if (error()) { <p class="notice danger" role="alert">{{ error() }}</p> }
    </form>
  `,
})
export class HttpOperationEditor {
  readonly path = input.required<string>();
  readonly version = input.required<HttpConnectionVersion>();
  readonly closed = output<void>();
  readonly published = output<string>();
  readonly refresh = output<void>();
  private readonly api = inject(HttpConnectionsApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly error = signal('');
  protected readonly busy = signal(false);
  protected readonly initial = prettyJson({
    name: '',
    version: 1,
    method: 'GET',
    pathTemplate: '',
    requiredPathParameters: [],
    queryParameters: [],
    inputSchema: starterSchema,
    outputSchema: starterSchema,
    readOnly: true,
    timeoutSeconds: 5,
  } satisfies HttpOperationDefinition);

  protected async publish(text: string): Promise<void> {
    if (this.busy()) return;
    const operation = parseObject(text) as HttpOperationDefinition | null;
    if (!operation) {
      this.error.set('Enter a JSON object for the operation definition.');
      return;
    }
    this.error.set('');
    this.busy.set(true);
    try {
      const publication = await firstValueFrom(this.api.publishOperation(this.path(), this.version().versionId, operation)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed) this.published.emit(publication.versionId);
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(connectionProblem(error, 'This operation version already exists with different content. Use a new version.',
          'Publication could not be confirmed. Check the refreshed operations before trying again.'));
        this.refresh.emit();
      }
    } finally {
      this.busy.set(false);
    }
  }
}

@Component({
  selector: 'wa-http-operation-list',
  imports: [HttpOperationEditor, PageControls, StatusPanel],
  templateUrl: './http-operation-list.html',
})
export class HttpOperationList {
  readonly path = input.required<string>();
  readonly version = input.required<HttpConnectionVersion>();
  readonly admin = input.required<boolean>();
  private readonly api = inject(HttpConnectionsApi);
  private readonly attempts = signal(0);
  protected readonly offset = signal(0);
  protected readonly pageSize = connectionPageSize;
  protected readonly editing = signal(false);
  protected readonly publishedId = signal('');
  private readonly request = computed(() => ({
    path: this.path(), versionId: this.version().versionId, offset: this.offset(), attempt: this.attempts(),
  }));
  protected readonly state = toSignal(toObservable(this.request).pipe(switchMap(({ path, versionId, offset }) =>
    requestState(this.api.operations(path, versionId, offset).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const)),
  )), { initialValue: { status: 'loading' } });

  protected reload(): void { this.attempts.update(value => value + 1); }

  protected published(id: string): void {
    this.publishedId.set(id);
    this.editing.set(false);
    this.offset.set(0);
    this.reload();
  }
}
