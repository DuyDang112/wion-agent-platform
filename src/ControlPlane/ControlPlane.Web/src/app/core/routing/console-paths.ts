const guid = '[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}';
const scopeId = new RegExp(`^${guid}$`, 'i');
const projectSection = `operations|(?:agents|workflows)(?:/(?:new|${guid}))?|(?:deployments|runs)(?:/${guid})?`;
const workspacePath = new RegExp(`^/organizations/${guid}(?:/projects/${guid}(?:/(?:${projectSection}))?)?$`, 'i');

export function isScopeId(value: string): boolean {
  return scopeId.test(value) && value !== '00000000-0000-0000-0000-000000000000';
}

export function consoleDestination(value: unknown): string {
  if (typeof value === 'string' && (value === '/platform' || workspacePath.test(value)) && !/\s/.test(value)) {
    return value;
  }
  return '/';
}

export function organizationRoute(org: string): readonly string[] {
  return ['/organizations', org];
}

export function projectRoute(org: string, project: string): readonly string[] {
  return [...organizationRoute(org), 'projects', project];
}

export function organizationApi(org: string): string {
  return `/v1/organizations/${encodeURIComponent(org)}`;
}

export function projectApi(org: string, project: string): string {
  return `${organizationApi(org)}/projects/${encodeURIComponent(project)}`;
}
