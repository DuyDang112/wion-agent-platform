import { CurrencyPipe } from '@angular/common';
import { Component, computed, DestroyRef, inject, input, OnInit, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Router, RouterLink } from '@angular/router';
import { firstValueFrom, timeout } from 'rxjs';
import { commandProblem, httpStatus } from '../../core/http/command-problem';
import { ProjectRoute } from '../../core/workspace/project-route';
import { parseObject } from '../../shared/json-object';
import { Icon } from '../../shared/ui/icon';
import { DeploymentDetail, ExecutionApi, RunRequest } from './execution-api';
import { ConversationConsent, hasCurrentConsent } from './deployment-access-api';
import { collectInput, inputFields } from './run-input';

@Component({ selector: 'wa-run-admission', imports: [CurrencyPipe, Icon, RouterLink], templateUrl: './run-admission.html' })
export class RunAdmission implements OnInit {
  readonly project = input.required<ProjectRoute>();
  readonly detail = input.required<DeploymentDetail>();
  readonly inputSchema = input.required<string>();
  readonly maxBudget = input.required<number>();
  readonly conversationRequired = input(false);
  readonly conversation = input<ConversationConsent | null>(null);
  private readonly api = inject(ExecutionApi);
  private readonly router = inject(Router);
  private readonly destroy = inject(DestroyRef);
  protected readonly fields = computed(() => inputFields(this.inputSchema()));
  protected readonly values = signal<ReadonlyMap<string, string>>(new Map());
  protected readonly json = signal('{}');
  protected readonly budget = signal('');
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly pending = signal<RunRequest | null>(null);
  protected readonly canRetry = signal(false);

  ngOnInit(): void { this.budget.set(Math.min(this.maxBudget(), 0.05).toFixed(8).replace(/0+$/, '').replace(/\.$/, '')); }

  protected update(name: string, value: string): void {
    this.values.update(values => new Map(values).set(name, value));
  }

  protected start(): void {
    if (this.busy() || this.pending() || !this.project().access.operate || !this.detail().deployment.enabled) return;
    this.error.set('');
    const deploymentId = this.detail().deployment.deploymentId;
    const conversation = this.conversationRequired() ? this.conversation() : null;
    if (this.conversationRequired() &&
        (!conversation || conversation.deploymentId !== deploymentId || !hasCurrentConsent(conversation, Date.now()))) {
      this.error.set('Check active consent for this deployment before starting a run.');
      return;
    }
    const budget = this.budget().trim();
    const budgetUsd = Number(budget);
    if (!/^\d+(?:\.\d{1,8})?$/.test(budget) || budgetUsd > Math.min(this.maxBudget(), 100)) {
      this.error.set('Enter a USD budget within the published limit, with up to eight decimal places.');
      return;
    }
    try {
      const fields = this.fields();
      const runInput = fields ? collectInput(fields, this.values()) : parseObject(this.json());
      if (!runInput || new TextEncoder().encode(JSON.stringify(runInput)).length > 16_384) {
        this.error.set('Run input must be a JSON object within the 16 KiB schema limit.');
        return;
      }
      const request: RunRequest = {
        runId: crypto.randomUUID(), deploymentId, budgetUsd, input: runInput,
        ...(conversation ? { conversationId: conversation.conversationId } : {}),
      };
      this.pending.set(request);
      void this.send(request, false);
    } catch (error) {
      this.error.set(error instanceof Error ? error.message : 'Check the run input.');
    }
  }

  protected async check(): Promise<void> {
    const request = this.pending();
    if (!request || this.busy() || !this.project().access.read) return;
    this.busy.set(true);
    this.canRetry.set(false);
    this.error.set('');
    try {
      const run = await firstValueFrom(this.api.run(this.project().api, request.runId).pipe(timeout(15_000), takeUntilDestroyed(this.destroy)));
      if (!this.destroy.destroyed && run.runId === request.runId) await this.openRun(request.runId);
    } catch (error) {
      if (this.destroy.destroyed) return;
      if (httpStatus(error) === 404) this.canRetry.set(true);
      else this.error.set(commandProblem(error, 'Could not confirm the run status. Check the same run ID again.'));
    } finally { this.busy.set(false); }
  }

  protected retry(): void {
    const request = this.pending();
    if (request && this.canRetry() && !this.busy() && this.project().access.operate) void this.send(request, true);
  }

  private async send(request: RunRequest, previouslyUnconfirmed: boolean): Promise<void> {
    this.busy.set(true);
    this.canRetry.set(false);
    this.error.set('');
    const root = this.project().api;
    try {
      const reply = await firstValueFrom(this.api.admit(root, request).pipe(timeout(20_000), takeUntilDestroyed(this.destroy)));
      if (this.destroy.destroyed) return;
      if (reply.status !== 202 || reply.body?.runId !== request.runId || reply.body.deploymentId !== request.deploymentId ||
          reply.body.statusUrl !== `${root}/runs/${request.runId}`) {
        this.error.set('The admission response could not be verified. Check the same run ID.');
        return;
      }
      await this.openRun(request.runId);
    } catch (error) {
      if (this.destroy.destroyed) return;
      const status = httpStatus(error);
      if (!previouslyUnconfirmed && status >= 400 && status < 500 && status !== 408 && status !== 409) this.pending.set(null);
      this.error.set(commandProblem(error, 'Admission could not be confirmed. Check the same run ID before retrying.'));
    } finally { this.busy.set(false); }
  }

  private async openRun(id: string): Promise<void> {
    await this.router.navigate([...this.project().link, 'runs', id]);
  }
}
