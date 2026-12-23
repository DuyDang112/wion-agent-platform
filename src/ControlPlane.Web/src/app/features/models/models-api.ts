import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';

export const providers = ['mock', 'openai', 'anthropic', 'local'] as const;
export type Provider = typeof providers[number];

interface ModelSpec {
  provider: Provider;
  model: string;
  maxOutputTokens: number;
  priceVersionId: string;
}

interface ModelPrice {
  priceVersionId: string;
  inputUsdPerToken: number;
  outputUsdPerToken: number;
  cachedInputUsdPerToken?: number | null;
  maxInputTokens: number;
  maxOutputTokens: number;
  maximumUsd: number;
}

export interface ModelVersion {
  id: string;
  model: ModelSpec;
  price: ModelPrice;
  revision: number;
  enabled: boolean;
}

export interface ModelEntitlement extends ModelVersion {
  platformEnabled: boolean;
  organizationEnabled: boolean;
  effectiveEnabled: boolean;
}

export interface RegisterModelVersion {
  provider: Provider;
  modelName: string | null;
  inputUsdPerToken: number;
  outputUsdPerToken: number;
  cachedInputUsdPerToken: number;
}

interface ModelAudit {
  id: number;
  actor: string;
  action: string;
  modelVersionId: string;
  revision: number;
  createdAt: string;
}

export interface ProviderMetadata {
  provider: Provider;
  revision: number;
  enabled: boolean;
  hasCredential: boolean;
}

const catalog = '/v1/platform/model-versions';
const entitlements = '/model-entitlements';
const credentials = '/model-providers';

@Injectable({ providedIn: 'root' })
export class ModelsApi {
  private readonly http = inject(HttpClient);

  versions(offset: number, limit: number) {
    return this.http.get<ModelVersion[]>(catalog, { params: { offset, limit } });
  }

  register(request: RegisterModelVersion) {
    return this.http.post<ModelVersion>(catalog, request);
  }

  audit(offset: number, limit: number) {
    return this.http.get<ModelAudit[]>(`${catalog}/audit`, { params: { offset, limit } });
  }

  entitlements(scope: string, offset: number, limit: number) {
    return this.http.get<ModelEntitlement[]>(scope + entitlements, { params: { offset, limit } });
  }

  toggle(row: ModelVersion, scope?: string) {
    const path = scope ? scope + entitlements : catalog;
    return this.http.put<void>(`${path}/${encodeURIComponent(row.id)}`, {
      expectedRevision: row.revision, enabled: !row.enabled,
    });
  }

  providers(scope: string) {
    return this.http.get<ProviderMetadata[]>(scope + credentials);
  }

  changeProvider(scope: string, provider: ProviderMetadata, enabled: boolean, apiKey: string | null) {
    return this.http.put<void>(`${scope}${credentials}/${provider.provider}`, {
      expectedRevision: provider.revision, enabled, apiKey,
    });
  }
}
