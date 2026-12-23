import { Component, DestroyRef, effect, inject, input, output, signal, untracked } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { firstValueFrom, Observable, timeout } from 'rxjs';
import { connectionProblem, HttpConnectionsApi, HttpConnectionSummary, HttpConnectionVersion } from './http-connections-api';

export interface ConnectionChange {
  failed: boolean;
  message: string;
}

type Intent =
  | { kind: 'state'; enabled: boolean }
  | { kind: 'rotate'; versionId: string; version: number; oauth: boolean }
  | { kind: 'revoke'; versionId: string };

@Component({
  selector: 'wa-http-connection-controls',
  templateUrl: './http-connection-controls.html',
})
export class HttpConnectionControls {
  readonly path = input.required<string>();
  readonly connection = input.required<HttpConnectionSummary>();
  readonly credentialVersionId = input.required<string | null>();
  readonly version = input<HttpConnectionVersion>();
  readonly changed = output<ConnectionChange>();
  private readonly api = inject(HttpConnectionsApi);
  private readonly destroy = inject(DestroyRef);
  protected readonly intent = signal<Intent | null>(null);
  protected readonly busy = signal(false);

  constructor() {
    effect(() => {
      const versionId = this.version()?.versionId;
      const intent = untracked(this.intent);
      if (intent?.kind === 'rotate' && intent.versionId !== versionId) this.intent.set(null);
    });
  }

  protected openRotation(): void {
    const version = this.version();
    if (!version || version.authenticationType === 'none') return;
    this.intent.set({
      kind: 'rotate', versionId: version.versionId, version: version.version,
      oauth: version.authenticationType === 'oauth2-client-credentials',
    });
  }

  protected confirm(intent: Intent): void {
    const expectedRevision = this.connection().revision;
    if (intent.kind === 'state') {
      void this.submit(this.api.setState(this.path(), expectedRevision, intent.enabled),
        intent.enabled ? 'Connection enabled.' : 'Connection disabled.');
    } else if (intent.kind === 'revoke') {
      void this.submit(this.api.changeCredential(this.path(), {
        connectionVersionId: intent.versionId, expectedRevision, secret: null,
      }), 'Credential revoked.');
    }
  }

  protected rotate(intent: Intent, secret: HTMLInputElement, clientId?: HTMLInputElement): void {
    if (intent.kind !== 'rotate' || this.version()?.versionId !== intent.versionId || this.busy()) return;
    const request = this.api.changeCredential(this.path(), {
      connectionVersionId: intent.versionId,
      expectedRevision: this.connection().revision,
      secret: secret.value,
      ...(clientId ? { clientId: clientId.value } : {}),
    });
    secret.value = '';
    if (clientId) clientId.value = '';
    void this.submit(request, 'Credential saved.');
  }

  private async submit(request: Observable<{ revision: number }>, success: string): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.intent.set(null);
    let result: ConnectionChange;
    try {
      await firstValueFrom(request.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      result = { failed: false, message: success };
    } catch (error) {
      result = {
        failed: true,
        message: connectionProblem(error, 'The connection revision changed. Review the refreshed metadata before trying again.',
          'The change could not be confirmed. Review the refreshed connection before trying again.'),
      };
    } finally {
      this.busy.set(false);
    }
    if (!this.destroy.destroyed) this.changed.emit(result);
  }
}
