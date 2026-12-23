import { Component, computed, inject, input, output } from '@angular/core';
import { map } from 'rxjs';
import { scopedPage } from '../../core/http/scoped-page';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ModelsApi } from '../models/models-api';
import { AuthoringApi, DraftPin } from './authoring-api';

type Choice =
  | { kind: 'agent'; id: string; label: string; revision: number }
  | { kind: 'model'; id: string; label: string; provider: string; enabled: boolean; priceId: string };

@Component({
  selector: 'wa-authoring-pin-picker',
  imports: [PageControls, StatusPanel],
  templateUrl: './authoring-pin-picker.html',
})
export class AuthoringPinPicker {
  readonly root = input.required<string>();
  readonly kind = input.required<Choice['kind']>();
  readonly provider = input('');
  readonly agentPicked = output<DraftPin>();
  readonly modelPicked = output<string>();
  private readonly drafts = inject(AuthoringApi);
  private readonly models = inject(ModelsApi);
  private readonly scope = computed(() => this.root());
  protected readonly list = scopedPage(this.scope, (offset, limit) => this.read(offset, limit));

  protected readonly choices = computed(() => {
    const page = this.list.state();
    if (page.status !== 'ready') return [];
    return page.value.slice(0, this.list.pageSize).filter(item => item.kind === 'agent' ||
      (item.enabled && (!this.provider() || item.provider === this.provider())));
  });

  protected pick(item: Choice): void {
    if (item.kind === 'agent') this.agentPicked.emit({ id: item.id, revision: item.revision });
    else this.modelPicked.emit(item.id);
  }

  private read(offset: number, limit: number) {
    if (this.kind() === 'agent') {
      return this.drafts.drafts(this.root(), 'agent', offset, limit).pipe(map(rows => rows.map((row): Choice => ({
        kind: 'agent', id: row.id, revision: row.revision, label: row.name,
      }))));
    }
    return this.models.entitlements(this.root(), offset, limit).pipe(map(rows => rows.map((row): Choice => ({
      kind: 'model', id: row.id, provider: row.model.provider, label: row.model.model,
      enabled: row.effectiveEnabled, priceId: row.model.priceVersionId,
    }))));
  }
}
