import { HttpClient } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { map, Observable } from 'rxjs';
import { readDecimalJson } from '../../core/http/decimal-json';
import { ToolReceipt } from '../execution/execution-api';

export type QueueKind = 'models' | 'tools';

interface ModelHold {
  runId: string;
  callId: string;
  state: string;
  accounting: string;
  reserved: string;
  createdAt: string;
}

export type ReconciliationItem =
  | (ModelHold & { kind: 'models'; key: string })
  | (ToolReceipt & { kind: 'tools'; key: string; runId: string });

export type ReconciliationIntent = { item: ReconciliationItem; body: string };
const exactFields = new Set(['reserved']);

@Injectable({ providedIn: 'root' })
export class ReconciliationApi {
  private readonly http = inject(HttpClient);

  pending(root: string, kind: QueueKind): Observable<ReconciliationItem[]> {
    const path = `${root}/reconciliation/${kind}`;
    return kind === 'models'
      ? this.http.get(path, { responseType: 'text' }).pipe(
        map(body => readDecimalJson<ModelHold[]>(body, exactFields).map(item => ({
          ...item, kind, key: `${item.runId}/${item.callId}`,
        }))),
      )
      : this.http.get<(ToolReceipt & { runId: string })[]>(path).pipe(
        map(items => items.map(item => ({ ...item, kind, key: item.actionKey }))),
      );
  }

  submit(root: string, { item, body }: ReconciliationIntent) {
    const target = item.kind === 'models' ? item.callId : item.nodeId;
    return this.http.post<void>(
      `${root}/reconciliation/runs/${item.runId}/${item.kind}/${encodeURIComponent(target)}`,
      body, { headers: { 'Content-Type': 'application/json' }, observe: 'response' },
    );
  }
}
