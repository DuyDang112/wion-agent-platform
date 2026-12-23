import { Component } from '@angular/core';
import { RouterLink } from '@angular/router';

@Component({
  imports: [RouterLink],
  template: `<section class="panel status-panel"><h1>Page not found</h1>
    <p>Open an organization or project from your workspaces.</p>
    <a class="button primary" routerLink="/">Go to workspaces</a></section>`,
})
export class NotFoundPage {}
