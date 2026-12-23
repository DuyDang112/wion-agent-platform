import { Component, computed, input } from '@angular/core';
import { Icon } from '../../shared/ui/icon';
import { executionState } from './execution-state';

@Component({
  selector: 'wa-run-status-badge',
  imports: [Icon],
  template: `
    <span class="tag execution-badge" [attr.data-tone]="status().tone">
      <wa-icon [name]="status().icon" [size]="15" />{{ status().label }}
    </span>
  `,
})
export class RunStatusBadge {
  readonly state = input.required<string>();
  protected readonly status = computed(() => executionState(this.state()));
}
