import { Component, input } from '@angular/core';
import {
  LucideActivity, LucideArrowLeft, LucideArrowRight, LucideArrowUpRight, LucideBot, LucideBox,
  LucideBuilding2, LucideChevronDown, LucideChevronLeft, LucideChevronRight, LucideCircleAlert,
  LucideCircleCheck, LucideCircleDot, LucideCircleX, LucideClipboardCheck, LucideClock3,
  LucideDynamicIcon, LucideFlag, LucideFolder, LucideGitBranch, LucideGitMerge, LucideHistory,
  LucideLayers, LucideLayoutGrid, LucideListChecks, LucideLogOut, LucideMenu, LucidePlug,
  LucideRefreshCw, LucideSettings2, LucideShieldCheck, LucideUsersRound, LucideWallet,
  LucideWorkflow, LucideX,
} from '@lucide/angular';

const icons = {
  activity: LucideActivity, arrowLeft: LucideArrowLeft, arrowRight: LucideArrowRight,
  external: LucideArrowUpRight, box: LucideBox, building: LucideBuilding2,
  previous: LucideChevronLeft, next: LucideChevronRight, alert: LucideCircleAlert, folder: LucideFolder,
  layers: LucideLayers, grid: LucideLayoutGrid, logout: LucideLogOut, menu: LucideMenu,
  refresh: LucideRefreshCw, shield: LucideShieldCheck, wallet: LucideWallet, workflow: LucideWorkflow,
  close: LucideX, agent: LucideBot, branch: LucideGitBranch, join: LucideGitMerge,
  approval: LucideClipboardCheck, task: LucideListChecks, flag: LucideFlag,
  check: LucideCircleCheck, clock: LucideClock3, dot: LucideCircleDot, failed: LucideCircleX,
  expand: LucideChevronDown, users: LucideUsersRound, settings: LucideSettings2, plug: LucidePlug,
  history: LucideHistory,
};

export type IconName = keyof typeof icons;

@Component({
  selector: 'wa-icon', imports: [LucideDynamicIcon], host: { 'aria-hidden': 'true' },
  template: '<svg [lucideIcon]="icons[name()]" [size]="size()" [strokeWidth]="1.75"></svg>',
})
export class Icon {
  readonly name = input.required<IconName>();
  readonly size = input(19);
  protected readonly icons = icons;
}
