import { Component } from '@angular/core';
import { Icon } from './icon';

@Component({
  selector: 'wa-brand', imports: [Icon],
  template: `<span class="brand-mark"><wa-icon name="layers" [size]="21" /></span>
    <span>WionAgent <small>Platform console</small></span>`,
})
export class Brand {}
