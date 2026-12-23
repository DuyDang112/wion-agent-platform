import { DatePipe, DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { ConsoleContext } from '../../core/workspace/console-context';
import { Icon } from '../../shared/ui/icon';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import { ModelIdentifiers } from '../models/model-identifiers';
import { scopedPage } from '../../core/http/scoped-page';
import { ModelChangeResult, ModelToggle, modelToggleCommand } from '../models/model-toggle';
import { ModelsApi, ModelVersion } from '../models/models-api';
import { RegisterModelForm } from './register-model-form';

@Component({
  imports: [DatePipe, DecimalPipe, Icon, ModelIdentifiers, ModelToggle, PageControls, RegisterModelForm, StatusPanel],
  templateUrl: './platform-page.html',
})
export class PlatformPage {
  private readonly api = inject(ModelsApi);
  protected readonly context = inject(ConsoleContext);
  protected readonly admin = computed(() => {
    const viewer = this.context.data()?.viewer;
    return viewer?.platformAdmin ? viewer : null;
  });
  protected readonly models = scopedPage(this.admin, (offset, limit) => this.api.versions(offset, limit));
  protected readonly audit = scopedPage(this.admin, (offset, limit) => this.api.audit(offset, limit));
  protected readonly result = signal<ModelChangeResult | null>(null);
  protected readonly registered = signal<ModelVersion | null>(null);
  protected readonly toggle = modelToggleCommand(result => {
    this.result.set(result);
    this.refresh();
    if (result.denied) this.context.refresh();
  });

  protected setRegistered(row: ModelVersion): void {
    this.registered.set(row);
    this.result.set(null);
    this.refresh();
  }

  protected refresh(): void {
    this.models.reload();
    this.audit.reload();
  }
}
