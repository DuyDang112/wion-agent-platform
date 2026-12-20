import { HttpClient } from '@angular/common/http';
import { Component, inject, OnInit, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { ConsoleSession, logoutRedirect, webClientId } from '../../core/auth/console-session';
import { Brand } from '../../shared/ui/brand';
import { Icon } from '../../shared/ui/icon';

interface FormToken { name: string; value: string }

@Component({ imports: [Brand, Icon, RouterLink], templateUrl: './auth-page.html' })
export class AuthPage implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly http = inject(HttpClient);
  protected readonly session = inject(ConsoleSession);
  protected readonly mode = this.route.snapshot.routeConfig?.path;
  protected readonly expired = this.route.snapshot.queryParamMap.get('reason') === 'session';
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly csrf = signal<FormToken | null>(null);
  protected readonly logoutRedirect = logoutRedirect;
  protected readonly clientId = webClientId;

  async ngOnInit(): Promise<void> {
    if (this.mode === 'callback') {
      const callback = location.href;
      history.replaceState(history.state, '', location.pathname);
      this.busy.set(true);
      try {
        const next = await this.session.complete(callback);
        await this.router.navigateByUrl(next, { replaceUrl: true });
      } catch {
        this.error.set('Sign-in could not be completed. Start a new sign-in request.');
      } finally {
        this.busy.set(false);
      }
    } else if (this.mode === 'sign-out') {
      await this.loadSignOut();
    }
  }

  protected async start(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.session.begin(this.route.snapshot.queryParamMap.get('next'));
    } catch {
      this.error.set('Could not open Identity. Check the service connection and try again.');
      this.busy.set(false);
    }
  }

  protected async loadSignOut(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      this.csrf.set(await firstValueFrom(this.http.get<FormToken>('/identity/interaction/logout')));
    } catch {
      this.error.set('Could not prepare sign-out. Refresh the request to try again.');
    } finally {
      this.busy.set(false);
    }
  }
}
