import { Component, input } from '@angular/core';
import { ModelVersion } from './models-api';

@Component({
  selector: 'wa-model-identifiers',
  template: `
    @let row = version();
    <strong>{{ row.model.model }}</strong>
    <small>{{ row.model.provider }}</small>
    <dl class="model-identifiers">
      <div><dt>Model version</dt><dd class="mono">{{ row.id }}</dd></div>
      <div><dt>Price version</dt><dd class="mono">{{ row.model.priceVersionId }}</dd></div>
    </dl>
  `,
})
export class ModelIdentifiers {
  readonly version = input.required<ModelVersion>();
}
