import { Component, input } from '@angular/core';
import {
  LucideActivity, LucideArrowLeft, LucideArrowRight, LucideArrowUpRight, LucideBox, LucideBuilding2,
  LucideChevronLeft, LucideChevronRight, LucideCircleAlert, LucideDynamicIcon, LucideFolder,
  LucideLayers, LucideLayoutGrid, LucideLogOut, LucideMenu, LucideRefreshCw, LucideShieldCheck,
  LucideWallet, LucideWorkflow, LucideX,
} from '@lucide/angular';

const icons = {
  activity: LucideActivity, arrowLeft: LucideArrowLeft, arrowRight: LucideArrowRight,
  external: LucideArrowUpRight, box: LucideBox, building: LucideBuilding2,
  previous: LucideChevronLeft, next: LucideChevronRight, alert: LucideCircleAlert, folder: LucideFolder,
  layers: LucideLayers, grid: LucideLayoutGrid, logout: LucideLogOut, menu: LucideMenu,
  refresh: LucideRefreshCw, shield: LucideShieldCheck, wallet: LucideWallet, workflow: LucideWorkflow,
  close: LucideX,
};

@Component({
  selector: 'wa-icon', imports: [LucideDynamicIcon], host: { 'aria-hidden': 'true' },
  template: '<svg [lucideIcon]="icons[name()]" [size]="size()" [strokeWidth]="1.75"></svg>',
})
export class Icon {
  readonly name = input.required<keyof typeof icons>();
  readonly size = input(19);
  protected readonly icons = icons;
}
