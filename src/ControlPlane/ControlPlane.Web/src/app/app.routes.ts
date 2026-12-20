import { inject } from '@angular/core';
import { CanActivateFn, Router, Routes } from '@angular/router';
import { ConsoleSession } from './core/auth/console-session';
import { consoleDestination, isScopeId } from './core/routing/console-paths';

const requireSession: CanActivateFn = (_, state) => inject(ConsoleSession).signedIn()
  ? true
  : inject(Router).createUrlTree(['/welcome'], { queryParams: { next: consoleDestination(state.url) } });

const validScope: CanActivateFn = route => {
  const ids = route.paramMap;
  return ['org', 'project', 'id'].every(key => !ids.has(key) || isScopeId(ids.get(key) ?? ''))
    ? true : inject(Router).createUrlTree(['/not-found']);
};

const authPage = () => import('./features/auth/auth-page').then(module => module.AuthPage);
const projectPage = () => import('./features/project/project-page').then(module => module.ProjectPage);
const draftsPage = () => import('./features/authoring/drafts-page').then(module => module.DraftsPage);
const draftPage = () => import('./features/authoring/draft-page').then(module => module.DraftPage);
const projectPath = 'organizations/:org/projects/:project';

function draftRoutes(path: 'workflows' | 'agents', kind: 'workflow' | 'agent'): Routes {
  const title = kind === 'workflow' ? 'Workflows' : 'Agents';
  const parent = `${projectPath}/${path}`;
  return [
    { path: parent, title: `${title} · WionAgent`, canActivate: [validScope], loadComponent: draftsPage, data: { kind } },
    { path: `${parent}/new`, title: `New ${kind} · WionAgent`, canActivate: [validScope], loadComponent: draftPage, data: { kind } },
    { path: `${parent}/:id`, title: `Edit ${kind} · WionAgent`, canActivate: [validScope], loadComponent: draftPage, data: { kind } },
  ];
}

export const routes: Routes = [
  { path: 'welcome', title: 'Sign in · WionAgent', loadComponent: authPage },
  { path: 'callback', title: 'Completing sign-in · WionAgent', loadComponent: authPage },
  { path: 'sign-out', title: 'Sign out · WionAgent', loadComponent: authPage },
  {
    path: '',
    canActivateChild: [requireSession],
    loadComponent: () => import('./layout/console-layout').then(module => module.ConsoleLayout),
    children: [
      {
        path: '', pathMatch: 'full', title: 'Workspaces · WionAgent',
        loadComponent: () => import('./features/directory/workspaces-page').then(module => module.WorkspacesPage),
      },
      {
        path: 'organizations/:org', title: 'Organization · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/directory/organization-page').then(module => module.OrganizationPage),
      },
      {
        path: 'organizations/:org/projects/:project', title: 'Project overview · WionAgent',
        canActivate: [validScope], loadComponent: projectPage, data: { section: 'overview' },
      },
      {
        path: 'organizations/:org/projects/:project/operations', title: 'Operations · WionAgent',
        canActivate: [validScope], loadComponent: projectPage, data: { section: 'operations' },
      },
      ...draftRoutes('workflows', 'workflow'),
      ...draftRoutes('agents', 'agent'),
      {
        path: `${projectPath}/deployments`, title: 'Deployments · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/execution/execution-list-page').then(module => module.ExecutionListPage),
        data: { section: 'deployments' },
      },
      {
        path: `${projectPath}/deployments/:id`, title: 'Deployment · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/execution/deployment-page').then(module => module.DeploymentPage),
      },
      {
        path: `${projectPath}/runs`, title: 'Runs · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/execution/execution-list-page').then(module => module.ExecutionListPage),
        data: { section: 'runs' },
      },
      {
        path: `${projectPath}/runs/:id`, title: 'Run details · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/execution/run-page').then(module => module.RunPage),
      },
      {
        path: 'platform', title: 'Platform · WionAgent',
        loadComponent: () => import('./features/platform/platform-page').then(module => module.PlatformPage),
      },
      {
        path: 'not-found', title: 'Page not found · WionAgent',
        loadComponent: () => import('./shared/not-found-page').then(module => module.NotFoundPage),
      },
      { path: '**', redirectTo: 'not-found' },
    ],
  },
];
