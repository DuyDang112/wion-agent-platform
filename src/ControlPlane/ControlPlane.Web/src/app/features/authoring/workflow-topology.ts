import { Component, computed, input } from '@angular/core';
import { isObject, JsonObject } from '../../shared/json-object';
import { Icon } from '../../shared/ui/icon';

@Component({
  selector: 'wa-workflow-topology', imports: [Icon],
  template: `
    <section class="panel feature-card" aria-label="Workflow topology">
      <h2>Workflow topology</h2>
      @if (nodes().length === 0) { <p>Nodes appear when the definition contains a node list.</p> }
      @else {
        <ol class="topology-list">
          @for (node of nodes(); track $index) {
            <li>
              <div class="topology-node"><wa-icon name="workflow" [size]="17" /><strong>{{ node.id }}</strong><span class="tag">{{ node.type }}</span></div>
              @if (node.reference) { <small class="mono">{{ node.reference }}</small> }
              @if (node.id === definition()?.['entrypoint']) { <small>Entrypoint</small> }
              @if (node.targets.length) {
                <ul class="topology-edges">@for (target of node.targets; track $index) { <li><wa-icon name="arrowRight" [size]="14" />{{ target }}</li> }</ul>
              }
            </li>
          }
        </ol>
      }
    </section>
  `,
})
export class WorkflowTopology {
  readonly definition = input<JsonObject | null>(null);
  protected readonly nodes = computed(() => {
    const source = this.definition()?.['nodes'];
    if (!Array.isArray(source)) return [];
    return source.slice(0, 32).filter(isObject).map(node => {
      const targets: string[] = [];
      if (typeof node['next'] === 'string') targets.push(node['next']);
      if (typeof node['default'] === 'string') targets.push(`Default → ${node['default']}`);
      if (Array.isArray(node['branches'])) targets.push(...node['branches'].filter((item): item is string => typeof item === 'string'));
      if (Array.isArray(node['cases'])) {
        for (const route of node['cases'].filter(isObject)) {
          if (typeof route['target'] === 'string') targets.push(`${String(route['value'] ?? 'Case')} → ${route['target']}`);
        }
      }
      return {
        id: typeof node['id'] === 'string' ? node['id'] : 'Unnamed step',
        type: typeof node['type'] === 'string' ? node['type'] : 'Unknown',
        reference: typeof node['uses'] === 'string' ? node['uses'] : null,
        targets,
      };
    });
  });
}
