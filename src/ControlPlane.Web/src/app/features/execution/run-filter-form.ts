import { Component, output } from '@angular/core';
import { RunFilters } from './execution-api';

@Component({ selector: 'wa-run-filter-form', templateUrl: './run-filter-form.html' })
export class RunFilterForm {
  readonly applied = output<RunFilters>();
}
