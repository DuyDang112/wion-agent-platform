import { Component, input, output } from '@angular/core';
import { Icon } from './icon';

@Component({
  selector: 'wa-directory-tools',
  imports: [Icon],
  template: `
    <div class="directory-tools">
      <form role="search" class="search-box" (submit)="$event.preventDefault(); search.emit(field.value)">
        <wa-icon name="search" [size]="17" />
        <input #field type="search" [placeholder]="placeholder()" [attr.aria-label]="placeholder()" maxlength="256"
          (search)="search.emit(field.value)">
        <button class="button secondary compact" type="submit" [disabled]="loading()">Search</button>
      </form>
      <button class="button secondary compact" type="button" [disabled]="loading()" (click)="refresh.emit()">
        <wa-icon name="refresh" [size]="16" /> Refresh
      </button>
    </div>
  `,
})
export class DirectoryTools {
  readonly placeholder = input.required<string>();
  readonly loading = input(false);
  readonly search = output<string>();
  readonly refresh = output<void>();
}

@Component({
  selector: 'wa-page-controls',
  imports: [Icon],
  template: `
    <nav class="page-controls" aria-label="List pagination">
      <span>Page {{ page() }}</span>
      <div>
        <button class="button secondary compact" type="button" [disabled]="loading() || page() <= 1" (click)="change.emit(page() - 1)">
          <wa-icon name="previous" [size]="16" /> Previous
        </button>
        <button class="button secondary compact" type="button" [disabled]="loading() || !hasNext()" (click)="change.emit(page() + 1)">
          Next <wa-icon name="next" [size]="16" />
        </button>
      </div>
    </nav>
  `,
})
export class PageControls {
  readonly page = input.required<number>();
  readonly hasNext = input.required<boolean>();
  readonly loading = input(false);
  readonly change = output<number>();
}
