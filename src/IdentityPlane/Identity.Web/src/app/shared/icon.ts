import { Component, input } from '@angular/core';
import {
  LucideArrowLeft, LucideArrowRight, LucideArrowUpRight, LucideChevronLeft, LucideChevronRight,
  LucideCodeXml, LucideCopy, LucideDynamicIcon, LucideEye, LucideEyeOff, LucideFingerprint, LucideKeyRound,
  LucideLayoutGrid, LucideLockKeyhole, LucideLogOut, LucideMenu, LucidePlus, LucideRefreshCw, LucideSearch,
  LucideShield, LucideUsers, LucideX,
} from '@lucide/angular';

const icons = {
  arrowLeft: LucideArrowLeft, arrowRight: LucideArrowRight, external: LucideArrowUpRight,
  previous: LucideChevronLeft, next: LucideChevronRight, code: LucideCodeXml, copy: LucideCopy,
  eye: LucideEye, eyeOff: LucideEyeOff, fingerprint: LucideFingerprint, key: LucideKeyRound,
  grid: LucideLayoutGrid, lock: LucideLockKeyhole, logout: LucideLogOut, menu: LucideMenu, plus: LucidePlus,
  refresh: LucideRefreshCw, search: LucideSearch, shield: LucideShield, users: LucideUsers, close: LucideX,
};

@Component({
  selector: 'wa-icon',
  imports: [LucideDynamicIcon],
  host: { 'aria-hidden': 'true' },
  template: '<svg [lucideIcon]="icons[name()]" [size]="size()" [strokeWidth]="1.75"></svg>',
})
export class Icon {
  readonly name = input.required<keyof typeof icons>();
  readonly size = input(19);
  protected readonly icons = icons;
}
