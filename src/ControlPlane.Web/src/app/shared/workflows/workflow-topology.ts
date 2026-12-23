import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input } from '@angular/core';
import { Icon } from '../ui/icon';
import { readWorkflowGraph } from './workflow-graph';

@Component({
  selector: 'wa-workflow-topology',
  imports: [Icon, NgTemplateOutlet],
  templateUrl: './workflow-topology.html',
})
export class WorkflowTopology {
  readonly definition = input<unknown>(null);
  protected readonly graph = computed(() => readWorkflowGraph(this.definition()));
}
