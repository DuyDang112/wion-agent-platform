import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map } from 'rxjs';
import { formatJsonSource, jsonPropertySource } from '../../shared/json-source';

export interface RegisteredWorkflow {
  name: string;
  version: number;
  entrypoint: string;
  nodes: { id: string; type: string; uses: string | null }[];
}

export interface RegisteredCapability {
  name: string;
  version: number;
  kind: string;
  reference: string;
  inputSchema: string;
  outputSchema: string;
}

export interface PublishedVersion {
  versionId: string;
  kind: string;
  digest: string;
  publishedAt: string;
}

export interface PublishedDefinition extends PublishedVersion {
  name: string | undefined;
  version: number | undefined;
  canonicalJson: string | null;
}

@Injectable({ providedIn: 'root' })
export class CatalogApi {
  private readonly http = inject(HttpClient);

  capabilities(root: string) {
    return this.http.get<RegisteredCapability[]>(root + '/catalog/capabilities');
  }

  workflows(root: string) {
    return this.http.get<RegisteredWorkflow[]>(root + '/catalog/workflows');
  }

  versions(root: string, kind: string, offset: number, limit: number) {
    const params: Record<string, string | number> = { offset, limit };
    if (kind) params['kind'] = kind;
    return this.http.get<PublishedVersion[]>(root + '/catalog/versions', { params });
  }

  version(root: string, id: string) {
    return this.http.get(root + '/catalog/versions/' + encodeURIComponent(id), { responseType: 'text' })
      .pipe(map((body): PublishedDefinition => {
        // JsonElement retains the publication serializer's PascalCase names.
        const { definition, ...metadata } = JSON.parse(body) as PublishedVersion & {
          definition: { Name?: string; Version?: number; Model?: string; Id?: string };
        };
        return {
          ...metadata, name: definition.Name ?? definition.Model ?? definition.Id, version: definition.Version,
          canonicalJson: metadata.kind === 'knowledge' ? null : formatJsonSource(jsonPropertySource(body, ['definition'])),
        };
      }));
  }
}
