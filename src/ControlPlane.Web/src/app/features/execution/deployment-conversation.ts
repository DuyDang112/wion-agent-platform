import { DatePipe } from '@angular/common';
import { Component, computed, DestroyRef, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom, map, Observable, timeout, timer } from 'rxjs';
import { commandProblem } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { isScopeId } from '../../core/routing/console-paths';
import { ProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ConversationConsent, DeploymentAccessApi, hasCurrentConsent } from './deployment-access-api';

@Component({
  selector: 'wa-deployment-conversation',
  imports: [DatePipe, StatusPanel],
  templateUrl: './deployment-conversation.html',
})
export class DeploymentConversation {
  readonly project = input.required<ProjectRoute>();
  readonly deploymentId = input.required<string>();
  readonly enabled = input.required<boolean>();
  readonly selected = output<ConversationConsent | null>();
  private readonly api = inject(DeploymentAccessApi);
  private readonly destroy = inject(DestroyRef);
  private readonly now = toSignal(timer(0, 1000).pipe(map(() => Date.now())), { initialValue: Date.now() });
  protected readonly idText = signal('');
  private readonly id = computed(() => this.idText().trim().toLowerCase());
  protected readonly validId = computed(() => isScopeId(this.id()));
  protected readonly attested = signal(false);
  protected readonly busy = signal(false);
  protected readonly confirmRevoke = signal(false);
  protected readonly error = signal('');
  protected readonly state = signal<RequestState<ConversationConsent> | null>(null);
  protected readonly consentState = computed(() => {
    const result = this.state();
    if (result?.status !== 'ready') return null;
    const conversation = result.value;
    if (conversation.deploymentId !== this.deploymentId()) return 'Different deployment';
    if (!conversation.consent) return 'Consent revoked';
    return hasCurrentConsent(conversation, this.now()) ? 'Consent active' : 'Consent expired';
  });
  private readonly usable = computed(() => {
    const result = this.state();
    return this.enabled() && this.project().access.operate && result?.status === 'ready' &&
      this.consentState() === 'Consent active' ? result.value : null;
  });

  constructor() {
    effect(() => this.selected.emit(this.usable()));
  }

  protected updateId(id: string): void {
    this.idText.set(id);
    this.attested.set(false);
    this.confirmRevoke.set(false);
    this.state.set(null);
    this.error.set('');
  }

  protected generateId(): void { this.updateId(crypto.randomUUID()); }

  protected open(): void {
    if (!this.enabled() || !this.attested() || this.state()?.status === 'ready') return;
    void this.refresh(this.api.openConversation(this.project().api, this.id(), this.deploymentId()));
  }

  protected revoke(): void {
    const result = this.state();
    if (!this.confirmRevoke() || result?.status !== 'ready' || !result.value.consent ||
        result.value.deploymentId !== this.deploymentId()) return;
    void this.refresh(this.api.revokeConversation(this.project().api, this.id()));
  }

  protected async refresh(command?: Observable<void>): Promise<void> {
    if (!this.validId() || this.busy() || !this.project().access.operate) return;
    const id = this.id();
    const root = this.project().api;
    this.busy.set(true);
    this.state.set({ status: 'loading' });
    this.confirmRevoke.set(false);
    this.error.set('');
    try {
      if (command) await firstValueFrom(command.pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
    } catch (error) {
      if (!this.destroy.destroyed) this.error.set(commandProblem(error, 'The consent change could not be confirmed. Review this conversation before trying again.'));
    }
    if (this.destroy.destroyed) return;
    if (!this.project().access.operate) {
      this.state.set(null);
      this.busy.set(false);
      return;
    }
    const result = await firstValueFrom(requestState(this.api.conversation(root, id).pipe(timeout(15_000)))
      .pipe(takeUntilDestroyed(this.destroy)), { defaultValue: null });
    if (this.destroy.destroyed) return;
    this.state.set(result?.status === 'ready' && result.value.conversationId !== id
      ? { status: 'error', reason: 'unavailable' } : result);
    this.busy.set(false);
  }
}
