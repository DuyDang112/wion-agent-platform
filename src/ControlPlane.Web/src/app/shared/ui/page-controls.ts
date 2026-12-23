import { Component, input, output } from '@angular/core';
import { Icon } from './icon';

@Component({
  selector: 'wa-page-controls', imports: [Icon],
  template: `
    <footer class="directory-footer">
      <span>Page {{ offset() / pageSize() + 1 }}</span>
      <div class="actions">
        <button class="icon-button" type="button" aria-label="Previous page" [disabled]="offset() === 0"
          (click)="change.emit(offset() - pageSize())"><wa-icon name="previous" [size]="17" /></button>
        <button class="icon-button" type="button" aria-label="Next page" [disabled]="!hasMore() || offset() + pageSize() > 10000"
          (click)="change.emit(offset() + pageSize())"><wa-icon name="next" [size]="17" /></button>
      </div>
    </footer>
  `,
})
export class PageControls {
  readonly offset = input.required<number>();
  readonly pageSize = input.required<number>();
  readonly hasMore = input.required<boolean>();
  readonly change = output<number>();
}
