import { Component, computed, input, output } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RequestFailure } from '../../core/http/request-state';
import { Icon } from './icon';

const messages: Record<RequestFailure, { title: string; message: string }> = {
  session: { title: 'Your session has ended', message: 'Sign in again to continue in the console.' },
  denied: { title: 'Access unavailable', message: 'Your account cannot access this view. Check your workspace selection or ask your administrator to review your access.' },
  missing: { title: 'Workspace or resource unavailable', message: 'The resource could not be found in your current workspace.' },
  busy: { title: 'Too many requests', message: 'Wait a moment, then refresh this view.' },
  unavailable: { title: 'Could not load this view', message: 'The service is temporarily unavailable. Refresh the view to reconnect.' },
};

@Component({
  selector: 'wa-status-panel', imports: [Icon, RouterLink],
  template: `
    @if (details(); as error) {
      <section class="panel status-panel" role="alert">
        <span class="icon-tile"><wa-icon name="alert" /></span>
        <h2>{{ error.title }}</h2><p>{{ error.message }}</p>
        <div class="actions">
          @if (reason() === 'session') { <a class="button primary" routerLink="/welcome">Sign in</a> }
          @else {
            <button class="button" type="button" (click)="retry.emit()">Refresh view</button>
            <a class="button subtle" routerLink="/">Workspaces</a>
          }
        </div>
      </section>
    } @else {
      <div class="panel status-panel loading" role="status"><span class="spinner" aria-hidden="true"></span>{{ loadingLabel() }}</div>
    }
  `,
})
export class StatusPanel {
  readonly reason = input<RequestFailure>();
  readonly loadingLabel = input('Loading workspace…');
  readonly retry = output<void>();
  protected readonly details = computed(() => {
    const reason = this.reason();
    return reason ? messages[reason] : null;
  });
}
