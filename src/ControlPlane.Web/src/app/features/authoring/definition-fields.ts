import { NgTemplateOutlet } from '@angular/common';
import { Component, computed, input, linkedSignal, output, signal } from '@angular/core';
import { applyEdits, findNodeAtLocation, JSONPath, modify, parseTree } from 'jsonc-parser';
import { isObject, parseObject } from '../../shared/json-object';
import { jsonFormatting, jsonNode, jsonSource } from '../../shared/json-source';
import { DraftKind } from './authoring-api';
import { AuthoringPinPicker } from './authoring-pin-picker';

interface Field {
  key: string;
  label: string;
  type?: 'integer' | 'decimal' | 'boolean' | 'multiline';
  optional?: boolean;
}

const identity: Field[] = [
  { key: 'name', label: 'Definition name' },
  { key: 'version', label: 'Definition version', type: 'integer' },
];
const workflowFields: Field[] = [
  ...identity,
  { key: 'entrypoint', label: 'Entrypoint' },
  { key: 'maxModelCalls', label: 'Maximum model calls', type: 'integer' },
  { key: 'maxCostUsd', label: 'Maximum cost (USD)', type: 'decimal' },
];
const agentModel: Field = { key: 'modelVersionId', label: 'Agent model version ID', optional: true };
const agentFields: Field[] = [
  ...identity,
  { key: 'instruction', label: 'Instruction', type: 'multiline' },
  { key: 'readOnly', label: 'Read only', type: 'boolean' },
  agentModel,
];
const nodeFields: Field[] = [
  { key: 'id', label: 'Node ID' },
  { key: 'inputFrom', label: 'Input from' },
  { key: 'uses', label: 'Capability reference', optional: true },
  { key: 'next', label: 'Next node', optional: true },
  { key: 'timeoutSeconds', label: 'Timeout (seconds)', type: 'integer' },
  { key: 'maxAttempts', label: 'Maximum attempts', type: 'integer' },
];

@Component({
  selector: 'wa-definition-fields',
  imports: [AuthoringPinPicker, NgTemplateOutlet],
  templateUrl: './definition-fields.html',
})
export class DefinitionFields {
  readonly kind = input.required<DraftKind>();
  readonly source = input.required<string>();
  readonly root = input.required<string>();
  readonly editable = input.required<boolean>();
  readonly mayBrowse = input.required<boolean>();
  readonly changed = output<string>();
  protected readonly definition = computed(() => parseObject(this.source()));
  private readonly tree = computed(() => parseTree(this.source()));
  protected readonly fields = computed(() => this.kind() === 'agent' ? agentFields : workflowFields);
  protected readonly nodeFields = nodeFields;
  protected readonly selectedNode = signal(-1);
  protected readonly showAgentModels = signal(false);
  protected readonly invalidField = linkedSignal({ source: this.source, computation: () => '' });
  protected readonly nodes = computed(() => {
    const rows = this.definition()?.['nodes'];
    return Array.isArray(rows) ? rows : [];
  });
  protected readonly nodeIndex = computed(() => {
    const index = this.selectedNode();
    return isObject(this.nodes()[index]) ? index : -1;
  });

  protected value(field: Field, path: JSONPath): string {
    const tree = this.tree();
    const node = tree && findNodeAtLocation(tree, [...path, field.key]);
    if (!node) return '';
    if (node.type === 'number') return jsonSource(this.source(), node);
    return node.type === 'string' || node.type === 'boolean' ? String(node.value) : '';
  }

  protected update(field: Field, path: JSONPath, value: string): void {
    const source = this.source();
    if (!this.editable() || !parseObject(source)) return;
    const key = [...path, field.key];
    const node = jsonNode(source, key);
    const optionalEmpty = field.optional && value === '';
    if (field.type === 'integer' || field.type === 'decimal') {
      const pattern = field.type === 'integer' ? /^-?(?:0|[1-9]\d*)$/ : /^-?(?:0|[1-9]\d*)(?:\.\d+)?(?:[eE][+-]?\d+)?$/;
      if (!pattern.test(value)) {
        this.invalidField.set(field.label);
        return;
      }
      // Keep the decimal token verbatim and let the server check its range.
      const edited = node ? source : this.write(source, key, 0);
      const slot = node ?? jsonNode(edited, key);
      if (slot) this.changed.emit(edited.slice(0, slot.offset) + value + edited.slice(slot.offset + slot.length));
    } else {
      const next = optionalEmpty || (field.type === 'boolean' && value === '') ? undefined
        : field.type === 'boolean' ? value === 'true' : value;
      if (next !== node?.value || (next === undefined && node)) this.changed.emit(this.write(source, key, next));
    }
    this.invalidField.set('');
  }

  protected pinAgentModel(id: string): void {
    this.update(agentModel, [], id);
    this.showAgentModels.set(false);
  }

  private write(source: string, path: JSONPath, value: string | boolean | number | undefined): string {
    return applyEdits(source, modify(source, path, value, { formattingOptions: jsonFormatting }));
  }
}
