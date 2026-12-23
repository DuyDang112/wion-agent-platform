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
const membersPage = () => import('./features/governance/members-page').then(module => module.MembersPage);
const modelEntitlementsPage = () => import('./features/models/model-entitlements-page').then(module => module.ModelEntitlementsPage);
const budgetsPage = () => import('./features/finops/budgets-page').then(module => module.BudgetsPage);
const auditPage = () => import('./features/finops/audit-page').then(module => module.AuditPage);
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
  {
    path: 'mcp/callback', title: 'MCP authorization · WionAgent',
    loadComponent: () => import('./features/mcp/mcp-oauth-callback').then(module => module.McpOAuthCallbackPage),
  },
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
        path: 'organizations/:org/members', title: 'Organization members · WionAgent',
        canActivate: [validScope], loadComponent: membersPage,
      },
      {
        path: 'organizations/:org/model-providers', title: 'Organization providers · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/models/organization-providers-page').then(module => module.OrganizationProvidersPage),
      },
      {
        path: 'organizations/:org/model-entitlements', title: 'Organization model entitlements · WionAgent',
        canActivate: [validScope], loadComponent: modelEntitlementsPage,
      },
      {
        path: 'organizations/:org/budget', title: 'Organization budget · WionAgent',
        canActivate: [validScope], loadComponent: budgetsPage,
      },
      {
        path: 'organizations/:org/audit', title: 'Organization audit · WionAgent',
        canActivate: [validScope], loadComponent: auditPage,
      },
      {
        path: `${projectPath}/members`, title: 'Project members · WionAgent',
        canActivate: [validScope], loadComponent: membersPage,
      },
      {
        path: `${projectPath}/roles`, title: 'Project roles · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/governance/roles-page').then(module => module.RolesPage),
      },
      {
        path: `${projectPath}/service-accounts`, title: 'Service accounts · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/governance/service-accounts-page').then(module => module.ServiceAccountsPage),
      },
      {
        path: `${projectPath}/settings`, title: 'Project settings · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/governance/project-settings-page').then(module => module.ProjectSettingsPage),
      },
      {
        path: `${projectPath}/connections`, title: 'HTTP Connections · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/connections/http-connection-list-page').then(module => module.HttpConnectionListPage),
      },
      {
        path: `${projectPath}/connections/:id`, title: 'HTTP Connection · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/connections/http-connection-page').then(module => module.HttpConnectionPage),
      },
      {
        path: `${projectPath}/mcp`, title: 'MCP registry · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/mcp/mcp-page').then(module => module.McpPage),
      },
      {
        path: `${projectPath}/model-entitlements`, title: 'Project model entitlements · WionAgent',
        canActivate: [validScope], loadComponent: modelEntitlementsPage,
      },
      {
        path: `${projectPath}/finops`, title: 'Project FinOps · WionAgent', canActivate: [validScope],
        loadComponent: budgetsPage,
      },
      {
        path: `${projectPath}/audit`, title: 'Project audit · WionAgent', canActivate: [validScope],
        loadComponent: auditPage,
      },
      {
        path: 'organizations/:org/projects/:project', title: 'Project overview · WionAgent',
        canActivate: [validScope], loadComponent: projectPage, data: { section: 'overview' },
      },
      {
        path: 'organizations/:org/projects/:project/operations', title: 'Operations · WionAgent',
        canActivate: [validScope], loadComponent: projectPage, data: { section: 'operations' },
      },
      {
        path: `${projectPath}/reconciliation`, title: 'Reconciliation · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/reconciliation/reconciliation-page').then(module => module.ReconciliationPage),
      },
      ...draftRoutes('workflows', 'workflow'),
      ...draftRoutes('agents', 'agent'),
      {
        path: `${projectPath}/catalog`, title: 'Catalog · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/catalog/catalog-page').then(module => module.CatalogPage),
      },
      {
        path: `${projectPath}/catalog/versions`, title: 'Published versions · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/catalog/published-versions-page').then(module => module.PublishedVersionsPage),
      },
      {
        path: `${projectPath}/catalog/versions/:id`, title: 'Published version · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/catalog/published-version-page').then(module => module.PublishedVersionPage),
      },
      {
        path: `${projectPath}/tasks`, title: 'Tasks · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/tasks/task-pages').then(module => module.TaskListPage),
      },
      {
        path: `${projectPath}/tasks/new`, title: 'New task · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/tasks/task-pages').then(module => module.TaskDraftPage),
      },
      {
        path: `${projectPath}/tasks/:id`, title: 'Task draft · WionAgent', canActivate: [validScope],
        loadComponent: () => import('./features/tasks/task-pages').then(module => module.TaskDraftPage),
      },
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
