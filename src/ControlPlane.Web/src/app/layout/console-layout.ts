import { Component, computed, effect, inject, signal } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ConsoleSession } from '../core/auth/console-session';
import { consoleDestination, organizationRoute, projectRoute } from '../core/routing/console-paths';
import { ConsoleContext } from '../core/workspace/console-context';
import { Brand } from '../shared/ui/brand';
import { Icon } from '../shared/ui/icon';
import { StatusPanel } from '../shared/ui/status-panel';

@Component({
  imports: [RouterLink, RouterLinkActive, RouterOutlet, Brand, Icon, StatusPanel],
  providers: [ConsoleContext],
  templateUrl: './console-layout.html',
})
export class ConsoleLayout {
  private readonly router = inject(Router);
  private readonly session = inject(ConsoleSession);
  protected readonly context = inject(ConsoleContext);
  protected readonly menuOpen = signal(false);
  protected readonly orgLink = computed(() => {
    const org = this.context.data()?.organizationAccess?.organization;
    return org ? organizationRoute(org.id) : null;
  });
  protected readonly projectLink = computed(() => {
    const workspace = this.context.data();
    const org = workspace?.organizationAccess?.organization;
    const project = workspace?.projectAccess?.project;
    return org && project ? projectRoute(org.id, project.id) : null;
  });
  protected readonly operationLink = computed(() => {
    const link = this.projectLink();
    return link ? [...link, 'operations'] : null;
  });

  constructor() {
    effect(() => {
      if (this.session.signedIn()) return;
      void this.router.navigate(['/welcome'], {
        replaceUrl: true, queryParams: { reason: 'session', next: consoleDestination(this.router.url) },
      });
    });
  }

  protected closeMenu(focusTarget: HTMLElement): void {
    if (this.menuOpen()) {
      this.menuOpen.set(false);
      focusTarget.focus();
    }
  }
}
