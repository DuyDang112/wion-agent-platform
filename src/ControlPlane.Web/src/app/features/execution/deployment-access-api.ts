import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';

export interface KnowledgeAccess {
  documentVersion: string;
  digest: string;
  enabled: boolean;
}

export interface ConversationConsent {
  conversationId: string;
  deploymentId: string;
  consent: boolean;
  expiresAt: string;
  revision: number;
}

export function hasCurrentConsent(conversation: ConversationConsent, now: number): boolean {
  return conversation.consent && Date.parse(conversation.expiresAt) > now;
}

@Injectable({ providedIn: 'root' })
export class DeploymentAccessApi {
  private readonly http = inject(HttpClient);

  knowledge(root: string, deployment: string) {
    return this.http.get<KnowledgeAccess[]>(`${root}/deployments/${deployment}/knowledge`);
  }

  revokeKnowledge(root: string, deployment: string, documentVersion: string) {
    return this.http.post<void>(`${root}/deployments/${deployment}/knowledge/${documentVersion}/revoke`, null);
  }

  conversation(root: string, id: string) {
    return this.http.get<ConversationConsent>(`${root}/conversations/${id}`);
  }

  openConversation(root: string, conversationId: string, deploymentId: string) {
    return this.http.post<void>(`${root}/conversations`, { conversationId, deploymentId, consentAttested: true });
  }

  revokeConversation(root: string, id: string) {
    return this.http.post<void>(`${root}/conversations/${id}/revoke`, null);
  }
}
