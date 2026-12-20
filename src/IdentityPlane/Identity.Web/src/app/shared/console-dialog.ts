import { Component, ElementRef, input, output, viewChild } from '@angular/core';
import { Icon } from './icon';

@Component({
  selector: 'wa-dialog',
  imports: [Icon],
  template: `
    <dialog #dialog class="console-dialog" aria-labelledby="dialog-title"
      (cancel)="cancel($event)" (close)="closed.emit()">
      <div class="dialog-heading">
        <h2 id="dialog-title">{{ title() }}</h2>
        <button type="button" class="icon-button" [disabled]="busy()" aria-label="Close dialog" (click)="close()">
          <wa-icon name="close" />
        </button>
      </div>
      <ng-content />
    </dialog>
  `,
})
export class ConsoleDialog {
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  readonly title = input.required<string>();
  readonly busy = input(false);
  readonly closed = output<void>();

  open(): void { this.dialog().nativeElement.showModal(); }
  close(): void { this.dialog().nativeElement.close(); }
  protected cancel(event: Event): void { if (this.busy()) event.preventDefault(); }
}
