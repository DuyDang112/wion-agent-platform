import type { IconName } from '../../shared/ui/icon';

interface ExecutionState {
  label: string;
  icon: IconName;
  tone: 'success' | 'info' | 'warning' | 'danger' | 'neutral';
}

const states: ReadonlyMap<string, ExecutionState> = new Map([
  ['accepted', { label: 'Accepted', icon: 'clock', tone: 'info' }],
  ['running', { label: 'Running', icon: 'activity', tone: 'info' }],
  ['completed', { label: 'Completed', icon: 'check', tone: 'success' }],
  ['failed', { label: 'Failed', icon: 'failed', tone: 'danger' }],
  ['canceled', { label: 'Canceled', icon: 'failed', tone: 'neutral' }],
  ['cancel_requested', { label: 'Cancellation requested', icon: 'clock', tone: 'warning' }],
  ['needs_reconciliation', { label: 'Needs reconciliation', icon: 'alert', tone: 'warning' }],
]);

export function executionState(state: string): ExecutionState {
  return states.get(state) ?? { label: state, icon: 'dot', tone: 'neutral' };
}
