import { HttpErrorResponse } from '@angular/common/http';
import { Component, OnInit, inject, signal } from '@angular/core';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { ConsoleSession } from '../../core/console-session';
import { IdentityApi } from '../../core/identity-api';
import { FormToken } from '../../core/identity-contracts';
import { Brand } from '../../shared/brand';
import { Icon } from '../../shared/icon';

@Component({ selector: 'wa-auth-page', imports: [Brand, Icon, RouterLink], templateUrl: './auth-page.html' })
export class AuthPage implements OnInit {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  protected readonly session = inject(ConsoleSession);
  private readonly api = inject(IdentityApi);
  protected readonly mode = this.route.snapshot.routeConfig?.path;
  protected readonly returnUrl = this.route.snapshot.queryParamMap.get('returnUrl') ?? '';
  protected readonly failed = this.route.snapshot.queryParamMap.get('failed') === '1';
  protected readonly busy = signal(false);
  protected readonly error = signal('');
  protected readonly token = signal<FormToken | null>(null);
  protected readonly showPassword = signal(false);
  protected readonly logoutRedirect = location.origin + '/identity/';

  async ngOnInit(): Promise<void> {
    if (this.mode === 'resume') {
      if (this.returnUrl.length <= 8192 && /^\/connect\/authorize(?:\?|$)/.test(this.returnUrl) &&
          !/[\r\n\\]/.test(this.returnUrl)) {
        this.busy.set(true);
        location.replace(this.returnUrl);
      } else {
        this.error.set('This sign-in request is invalid. Start a new sign-in request.');
      }
    } else if (this.mode === 'callback') {
      const callback = location.href;
      history.replaceState(history.state, '', location.pathname);
      this.busy.set(true);
      try {
        const destination = await this.session.complete(callback);
        await this.router.navigateByUrl(destination, { replaceUrl: true });
      } catch (error) {
        this.error.set(error instanceof HttpErrorResponse && error.status === 403
          ? 'This account is signed in but does not have Identity Plane access.'
          : 'Sign-in could not be completed. Start a new sign-in request.');
      } finally {
        this.busy.set(false);
      }
    } else if (this.mode === 'sign-in' || this.mode === 'sign-out') {
      this.busy.set(true);
      try {
        const token = this.mode === 'sign-in' ? await this.api.loginToken(this.returnUrl) : await this.api.logoutToken();
        this.token.set(token);
      } catch {
        this.error.set('This request could not be loaded. Return to the console and try again.');
      } finally {
        this.busy.set(false);
      }
    }
  }

  protected async start(): Promise<void> {
    this.busy.set(true);
    this.error.set('');
    try {
      await this.session.begin(this.route.snapshot.queryParamMap.get('next'));
    } catch {
      this.error.set('Could not start sign-in. Check the connection to your Identity Plane and try again.');
      this.busy.set(false);
    }
  }
}
