import { Component, DestroyRef, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed, toObservable, toSignal } from '@angular/core/rxjs-interop';
import { firstValueFrom, startWith, switchMap, timeout } from 'rxjs';
import { commandProblem } from '../../core/http/command-problem';
import { requestState } from '../../core/http/request-state';
import { ProjectRoute } from '../../core/workspace/project-route';
import { StatusPanel } from '../../shared/ui/status-panel';
import { DeploymentAccessApi } from './deployment-access-api';

@Component({
  selector: 'wa-deployment-knowledge',
  imports: [StatusPanel],
  templateUrl: './deployment-knowledge.html',
})
export class DeploymentKnowledge {
  readonly project = input.required<ProjectRoute>();
  readonly deploymentId = input.required<string>();
  private readonly api = inject(DeploymentAccessApi);
  private readonly destroy = inject(DestroyRef);
  private readonly attempt = signal(0);
  protected readonly busy = signal(false);
  protected readonly confirmation = signal<string | null>(null);
  protected readonly error = signal('');
  protected readonly state = toSignal(toObservable(this.attempt).pipe(switchMap(() =>
    requestState(this.api.knowledge(this.project().api, this.deploymentId()).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const)),
  )), { initialValue: { status: 'loading' } });

  constructor() {
    effect(() => {
      if (!this.project().access.publish) this.confirmation.set(null);
    });
  }

  protected refresh(): void {
    this.confirmation.set(null);
    this.attempt.update(value => value + 1);
  }

  protected async revoke(): Promise<void> {
    const id = this.confirmation();
    const state = this.state();
    if (!id || this.busy() || !this.project().access.publish ||
        state.status !== 'ready' || !state.value.some(row => row.documentVersion === id && row.enabled)) return;

    this.confirmation.set(null);
    this.busy.set(true);
    this.error.set('');
    try {
      await firstValueFrom(this.api.revokeKnowledge(this.project().api, this.deploymentId(), id)
        .pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
    } catch (error) {
      if (!this.destroy.destroyed) this.error.set(commandProblem(error, 'Revocation could not be confirmed. Check the document access state.'));
    } finally {
      if (!this.destroy.destroyed) {
        this.refresh();
        this.busy.set(false);
      }
    }
  }
}
