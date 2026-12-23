import { isObject, JsonObject } from '../json-object';
import type { IconName } from '../ui/icon';

interface WorkflowEdge {
  label: string;
  target: string;
}

export interface WorkflowNode {
  id: string;
  type: string;
  icon: IconName;
  reference: string | null;
  outcome: string | null;
  edges: WorkflowEdge[];
}

interface WorkflowGraph {
  entry: string | null;
  total: number;
  stages: WorkflowNode[][];
  remaining: WorkflowNode[];
}

const topologyIcons: ReadonlyMap<string, IconName> = new Map([
  ['agent', 'agent'], ['task', 'task'], ['switch', 'branch'], ['parallel', 'branch'],
  ['join', 'join'], ['approval', 'approval'], ['end', 'flag'],
]);

// Draft definitions use camelCase and immutable compiled plans use PascalCase.
function read(source: JsonObject, key: string): unknown {
  return source[key] ?? source[key.charAt(0).toUpperCase() + key.slice(1)];
}

function readText(source: JsonObject, key: string): string | null {
  const value = read(source, key);
  return typeof value === 'string' && value.trim() ? value : null;
}

function readEdges(source: JsonObject, type: string): WorkflowEdge[] {
  const edges: WorkflowEdge[] = [];
  const branches = read(source, 'branches');
  if (Array.isArray(branches)) {
    for (const target of branches.slice(0, 32)) {
      if (typeof target === 'string' && target) edges.push({ label: 'Branch', target });
    }
  }

  const cases = read(source, 'cases');
  if (Array.isArray(cases)) {
    for (const route of cases.slice(0, 16).filter(isObject)) {
      const target = readText(route, 'target');
      if (target) edges.push({ label: readText(route, 'value') ?? 'Case', target });
    }
  }

  const fallback = readText(source, 'default');
  if (fallback) edges.push({ label: 'Default', target: fallback });

  const next = readText(source, 'next');
  if (next) edges.push({ label: type === 'parallel' ? 'Join' : 'Next', target: next });

  return edges;
}

export function readWorkflowGraph(definition: unknown): WorkflowGraph {
  const source = isObject(definition) ? read(definition, 'nodes') : null;
  const entry = isObject(definition) ? readText(definition, 'entrypoint') : null;
  const nodes = Array.isArray(source) ? source.slice(0, 32).filter(isObject).map(node => {
    const type = readText(node, 'type') ?? 'Unknown';
    return {
      id: readText(node, 'id') ?? 'Unnamed step',
      type,
      icon: topologyIcons.get(type) ?? 'workflow',
      reference: readText(node, 'uses'),
      outcome: readText(node, 'outcome'),
      edges: readEdges(node, type),
    } satisfies WorkflowNode;
  }) : [];

  const total = Array.isArray(source) ? source.length : 0;
  const byId = new Map(nodes.map(node => [node.id, node]));
  if (!entry || !byId.has(entry) || byId.size !== nodes.length) {
    return { entry, total, stages: [], remaining: nodes };
  }

  const reachable = new Set([entry]);
  for (const id of reachable) {
    for (const edge of byId.get(id)?.edges ?? []) {
      if (byId.has(edge.target)) reachable.add(edge.target);
    }
  }

  const incoming = new Map([...reachable].map(id => [id, 0]));
  for (const id of reachable) {
    for (const edge of byId.get(id)?.edges ?? []) {
      const count = incoming.get(edge.target);
      if (count !== undefined) incoming.set(edge.target, count + 1);
    }
  }

  const stages: WorkflowNode[][] = [];
  const pending = nodes.filter(node => reachable.has(node.id));
  let ready = pending.filter(node => incoming.get(node.id) === 0);
  const placed = new Set<WorkflowNode>();
  while (ready.length) {
    stages.push(ready);
    for (const node of ready) {
      placed.add(node);
      for (const edge of node.edges) {
        const count = incoming.get(edge.target);
        if (count !== undefined) incoming.set(edge.target, count - 1);
      }
    }
    ready = pending.filter(node => !placed.has(node) && incoming.get(node.id) === 0);
  }

  return { entry, total, stages, remaining: nodes.filter(node => !placed.has(node)) };
}
