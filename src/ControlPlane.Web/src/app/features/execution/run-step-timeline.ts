import { DatePipe } from '@angular/common';
import { Component, input } from '@angular/core';
import { Icon } from '../../shared/ui/icon';
import type { StepReceipt } from './execution-api';
import { executionState } from './execution-state';

@Component({
  selector: 'wa-run-step-timeline',
  imports: [DatePipe, Icon],
  templateUrl: './run-step-timeline.html',
})
export class RunStepTimeline {
  readonly steps = input.required<readonly StepReceipt[]>();
  protected readonly stateOf = executionState;
}
