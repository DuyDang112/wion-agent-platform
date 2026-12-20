export interface Operator { subject: string; username: string }
export interface Overview { users: number; restrictedUsers: number; clients: number }
export interface Page<T> { items: T[]; page: number; hasNext: boolean }
export interface IdentityUser { subject: string; username: string; status: 'active' | 'locked' | 'disabled' }
export type UserAction = 'disable' | 'enable' | 'revoke-sessions';
export interface OAuthClient {
  clientId: string;
  kind: 'browser' | 'managed' | 'configured' | 'system';
  enabled: boolean;
  organizationId: string | null;
  projectId: string | null;
  scope: string | null;
  audience: string | null;
  revision: string | null;
}
export interface ClientRegistration {
  clientId: string;
  organizationId: string;
  projectId: string;
  scope: string;
  audience: string;
}
export interface ClientSecret { clientId: string; secret: string }
export interface IdentityConfiguration {
  issuer: string;
  consoleClientId: string;
  redirectUri: string;
  apiScope: string;
  accessTokenMinutes: number;
  authorizationCodeMinutes: number;
  machineScopes: string[];
}
export interface FormToken { name: string; value: string }
