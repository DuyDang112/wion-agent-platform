import { Component } from '@angular/core';

@Component({
  selector: 'wa-brand',
  template: '<span class="brand-mark" aria-hidden="true"><i></i><i></i><i></i></span><span>WionAgent</span>',
  host: { class: 'brand' },
})
export class Brand {}
