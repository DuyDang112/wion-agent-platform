import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { Component, provideZonelessChangeDetection } from '@angular/core';
import { bootstrapApplication } from '@angular/platform-browser';
import { provideRouter, RouterOutlet, withInMemoryScrolling } from '@angular/router';
import { routes } from './app/app.routes';
import { apiSessionInterceptor } from './app/core/http/api-session.interceptor';

@Component({ selector: 'wa-root', imports: [RouterOutlet], template: '<router-outlet />' })
class AppComponent {}

void bootstrapApplication(AppComponent, {
  providers: [
    provideZonelessChangeDetection(),
    provideRouter(routes, withInMemoryScrolling({ scrollPositionRestoration: 'top' })),
    provideHttpClient(withInterceptors([apiSessionInterceptor])),
  ],
});
