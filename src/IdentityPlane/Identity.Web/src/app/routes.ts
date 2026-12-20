import { inject } from '@angular/core';
import { CanActivateFn, Router, Routes } from '@angular/router';
import { ConsoleSession, consoleDestination } from './core/console-session';

const requireSession: CanActivateFn = (_, state) => inject(ConsoleSession).operator()
  ? true
  : inject(Router).createUrlTree(['/welcome'], { queryParams: { next: consoleDestination(state.url) } });

export const routes: Routes = [
  { path: 'welcome', title: 'Sign in · WionAgent', loadComponent: () => import('./features/auth/auth-page').then(m => m.AuthPage) },
  { path: 'sign-in', title: 'Sign in · WionAgent', loadComponent: () => import('./features/auth/auth-page').then(m => m.AuthPage) },
  { path: 'resume', title: 'Continuing sign-in · WionAgent', loadComponent: () => import('./features/auth/auth-page').then(m => m.AuthPage) },
  { path: 'callback', title: 'Completing sign-in · WionAgent', loadComponent: () => import('./features/auth/auth-page').then(m => m.AuthPage) },
  { path: 'sign-out', title: 'Sign out · WionAgent', loadComponent: () => import('./features/auth/auth-page').then(m => m.AuthPage) },
  {
    path: '',
    canActivate: [requireSession],
    loadComponent: () => import('./layout/console-layout').then(m => m.ConsoleLayout),
    children: [
      { path: '', pathMatch: 'full', title: 'Overview · WionAgent', loadComponent: () => import('./features/overview/overview-page').then(m => m.OverviewPage) },
      { path: 'users', title: 'Users · WionAgent', loadComponent: () => import('./features/users/users-page').then(m => m.UsersPage) },
      { path: 'clients', title: 'OAuth clients · WionAgent', loadComponent: () => import('./features/clients/clients-page').then(m => m.ClientsPage) },
      { path: 'security', title: 'Security · WionAgent', loadComponent: () => import('./features/security/security-page').then(m => m.SecurityPage) },
    ],
  },
  { path: '**', redirectTo: '' },
];
