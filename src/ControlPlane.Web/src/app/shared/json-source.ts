import { applyEdits, createScanner, findNodeAtLocation, format, JSONPath, Node, parseTree } from 'jsonc-parser';

export const jsonFormatting = { tabSize: 2, insertSpaces: true };

export function formatJsonSource(source: string): string {
  return applyEdits(source, format(source, undefined, jsonFormatting));
}

export function compactJsonSource(source: string): string {
  const scanner = createScanner(source, true);
  const tokens: string[] = [];
  for (scanner.scan(); scanner.getTokenLength() > 0; scanner.scan()) {
    tokens.push(source.slice(scanner.getTokenOffset(), scanner.getPosition()));
  }
  return tokens.join('');
}

export function jsonNode(source: string, path: JSONPath): Node | undefined {
  const tree = parseTree(source);
  return tree && findNodeAtLocation(tree, path);
}

export function jsonSource(source: string, node: Node): string {
  return source.slice(node.offset, node.offset + node.length);
}

export function jsonPropertySource(source: string, path: JSONPath): string {
  const node = jsonNode(source, path);
  if (!node) throw new Error('Expected JSON field missing.');
  return jsonSource(source, node);
}

export function jsonArraySources(source: string, path: JSONPath): string[] {
  const node = jsonNode(source, path);
  return node?.type === 'array' ? (node.children ?? []).map(item => jsonSource(source, item)) : [];
}
