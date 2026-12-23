import { CurrencyPipe, DatePipe } from '@angular/common';
import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { firstValueFrom, startWith, switchMap, tap, timeout } from 'rxjs';
import { commandProblem } from '../../core/http/command-problem';
import { requestState, RequestState } from '../../core/http/request-state';
import { ProjectRoute } from '../../core/workspace/project-route';
import { prettyJson } from '../../shared/json-object';
import { Icon } from '../../shared/ui/icon';
import { StatusPanel } from '../../shared/ui/status-panel';
import { WorkflowTopology } from '../../shared/workflows/workflow-topology';
import { DeploymentDetail, DeploymentManifest, ExecutionApi } from './execution-api';
import { RunAdmission } from './run-admission';
import { ConversationConsent } from './deployment-access-api';
import { DeploymentConversation } from './deployment-conversation';
import { DeploymentKnowledge } from './deployment-knowledge';

@Component({
  selector: 'wa-deployment-details',
  imports: [CurrencyPipe, DatePipe, DeploymentConversation, DeploymentKnowledge, Icon, RouterLink, RunAdmission,
    StatusPanel, WorkflowTopology],
  templateUrl: './deployment-details.html',
})
export class DeploymentDetails {
  readonly project = input.required<ProjectRoute>();
  readonly deploymentId = input.required<string>();
  private readonly api = inject(ExecutionApi);
  private readonly destroy = inject(DestroyRef);
  private readonly attempts = signal(0);
  protected readonly pretty = prettyJson;
  protected readonly confirmation = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly conversation = signal<ConversationConsent | null>(null);

  protected readonly state = toSignal(toObservable(this.attempts).pipe(switchMap(() =>
    requestState(this.api.deployment(this.project().api, this.deploymentId()).pipe(timeout(15_000))).pipe(
      tap(result => {
        if (result.status === 'ready' && !result.value.deployment.enabled) this.error.set('');
        this.busy.set(false);
      }),
      startWith<RequestState<DeploymentDetail>>({ status: 'loading' }),
    ),
  )), { initialValue: { status: 'loading' } });

  constructor() {
    effect(() => {
      if (!this.project().access.publish) this.confirmation.set(false);
      if (!this.project().access.operate) this.conversation.set(null);
    });
  }

  protected needsConsent(plan: NonNullable<DeploymentManifest['Plan']>): boolean {
    return plan.Nodes.some(node => node.ConversationMemory === true);
  }

  protected refresh(): void {
    this.confirmation.set(false);
    this.conversation.set(null);
    this.attempts.update(attempt => attempt + 1);
  }

  protected async revoke(): Promise<void> {
    const state = this.state();
    if (this.busy() || !this.confirmation() || !this.project().access.publish ||
        state.status !== 'ready' || !state.value.deployment.enabled) return;

    this.confirmation.set(false);
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.revokeDeployment(this.project().api, this.deploymentId())
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
    } catch (error) {
      if (!this.destroy.destroyed) {
        this.error.set(commandProblem(error, 'Revocation could not be confirmed. Review the current deployment state.'));
      }
    } finally {
      if (!this.destroy.destroyed) this.refresh();
    }
  }
}
