import { Component, inject, signal } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { ConsoleSession } from '../core/console-session';
import { Brand } from '../shared/brand';
import { Icon } from '../shared/icon';

@Component({
  selector: 'wa-console-layout',
  imports: [Brand, Icon, RouterLink, RouterLinkActive, RouterOutlet],
  templateUrl: './console-layout.html',
})
export class ConsoleLayout {
  protected readonly operator = inject(ConsoleSession).operator;
  protected readonly menuOpen = signal(false);
  protected readonly links = [
    { label: 'Overview', path: '/', icon: 'grid' },
    { label: 'Users', path: '/users', icon: 'users' },
    { label: 'OAuth clients', path: '/clients', icon: 'key' },
    { label: 'Security', path: '/security', icon: 'shield' },
  ] as const;
}
