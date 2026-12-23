import { Component, computed, inject, input, output } from '@angular/core';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ProjectRoute } from '../../core/workspace/project-route';
import { ProjectGovernanceApi } from './project-governance-api';
import { projectAdminList } from './project-admin-list';

@Component({
  selector: 'wa-custom-role-picker',
  imports: [PageControls, StatusPanel],
  template: `
    @let result = list.state();
    @switch (result.status) {
      @case ('loading') { <wa-status-panel loadingLabel="Loading custom roles…" /> }
      @case ('error') { <wa-status-panel [reason]="result.reason" (retry)="list.reload()" /> }
      @case ('ready') {
        @let visible = result.value.slice(0, list.pageSize);
        <label><span>Custom role</span>
          <select #role aria-label="Custom role" (change)="chosen.emit(role.value)" required>
            @if (selection() && !containsSelection()) {
              <option [value]="selection()" selected>{{ selection() }}</option>
            }
            <option value="" disabled [selected]="!selection()">Select a role</option>
            @for (option of visible; track option.id) {
              <option [value]="option.id" [selected]="selection() === option.id">{{ option.name }} · {{ option.id }}</option>
            }
          </select>
        </label>
        @if (!visible.length) { <p>No custom roles on this page.</p> }
        @if (list.offset() > 0 || result.value.length > list.pageSize) {
          <wa-page-controls [offset]="list.offset()" [pageSize]="list.pageSize" [hasMore]="result.value.length > list.pageSize"
            (change)="list.offset.set($event)" />
        }
      }
    }
  `,
})
export class CustomRolePicker {
  readonly project = input.required<ProjectRoute>();
  readonly selection = input('');
  readonly chosen = output<string>();
  private readonly api = inject(ProjectGovernanceApi);
  protected readonly list = projectAdminList(this.project, (api, offset, limit) => this.api.roles(api, offset, limit));
  protected readonly containsSelection = computed(() => {
    const state = this.list.state();
    return state.status === 'ready' && state.value.slice(0, this.list.pageSize).some(role => role.id === this.selection());
  });
}
