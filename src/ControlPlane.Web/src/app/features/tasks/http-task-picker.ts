import { Component, computed, inject, input, output, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of, startWith, switchMap, timeout } from 'rxjs';
import { requestState } from '../../core/http/request-state';
import { PageControls } from '../../shared/ui/page-controls';
import { StatusPanel } from '../../shared/ui/status-panel';
import {
  connectionPageSize, HttpConnectionSummary, HttpConnectionsApi, HttpConnectionVersion, HttpOperationVersion,
} from '../connections/http-connections-api';

export interface HttpTaskReferences {
  connectionRef: string;
  operationRef: string;
}

@Component({
  selector: 'wa-http-task-picker',
  imports: [PageControls, StatusPanel],
  templateUrl: './http-task-picker.html',
})
export class HttpTaskPicker {
  readonly root = input.required<string>();
  readonly selected = output<HttpTaskReferences>();
  private readonly api = inject(HttpConnectionsApi);
  private readonly attempts = signal(0);
  protected readonly pageSize = connectionPageSize;
  protected readonly connectionsOffset = signal(0);
  protected readonly versionsOffset = signal(0);
  protected readonly operationsOffset = signal(0);
  protected readonly connection = signal<HttpConnectionSummary | null>(null);
  protected readonly version = signal<HttpConnectionVersion | null>(null);
  protected readonly operation = signal<HttpOperationVersion | null>(null);
  private readonly connectionPath = computed(() => {
    const connection = this.connection();
    return connection ? `${this.root()}/connections/${encodeURIComponent(connection.id)}` : null;
  });
  private readonly connectionsQuery = computed(() => ({
    root: this.root(), offset: this.connectionsOffset(), attempt: this.attempts(),
  }));
  private readonly versionsQuery = computed(() => ({
    path: this.connectionPath(), offset: this.versionsOffset(), attempt: this.attempts(),
  }));
  private readonly operationsQuery = computed(() => ({
    path: this.connectionPath(), id: this.version()?.versionId, offset: this.operationsOffset(), attempt: this.attempts(),
  }));

  protected readonly connections = toSignal(toObservable(this.connectionsQuery).pipe(
    switchMap(({ root, offset }) => requestState(this.api.list(root, offset).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const))),
  ), { initialValue: { status: 'loading' } });

  protected readonly versions = toSignal(toObservable(this.versionsQuery).pipe(
    switchMap(({ path, offset }) => path ? requestState(this.api.versions(path, offset).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const)) : of(null)),
  ));

  protected readonly operations = toSignal(toObservable(this.operationsQuery).pipe(
    switchMap(({ path, id, offset }) => path && id ? requestState(this.api.operations(path, id, offset).pipe(timeout(15_000)))
      .pipe(startWith({ status: 'loading' } as const)) : of(null)),
  ));

  protected reload(): void {
    this.chooseConnection(null);
    this.attempts.update(value => value + 1);
  }

  protected selectConnection(rows: HttpConnectionSummary[], id: string): void {
    this.chooseConnection(rows.find(row => row.id === id) ?? null);
  }

  protected selectVersion(rows: HttpConnectionVersion[], id: string): void {
    this.chooseVersion(rows.find(row => row.versionId === id) ?? null);
  }

  protected selectOperation(rows: HttpOperationVersion[], id: string): void {
    this.operation.set(rows.find(row => row.versionId === id) ?? null);
  }

  protected chooseConnection(connection: HttpConnectionSummary | null): void {
    this.connection.set(connection);
    this.versionsOffset.set(0);
    this.chooseVersion(null);
  }

  protected chooseVersion(version: HttpConnectionVersion | null): void {
    this.version.set(version);
    this.operationsOffset.set(0);
    this.operation.set(null);
  }

  protected apply(): void {
    const connection = this.connection();
    const version = this.version();
    const operation = this.operation();
    if (!connection || !version || !operation) return;
    this.selected.emit({
      connectionRef: `${connection.name}@${version.version}`,
      operationRef: `${operation.name}@${operation.version}`,
    });
  }
}
