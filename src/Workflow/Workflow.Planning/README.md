# Workflow.Planning

The compiler and validator use `dag-v5` for every workflow. This library references
`Workflow.Definitions`.

- `Workflows.WorkflowPlanCompiler` builds canonical plans from workflow definitions and resolved capabilities. The prepared result keeps the plan and its capability inputs together for publication.
- `Workflows.WorkflowPlanValidator` checks version identity, compiled node shape and capability compatibility. Execution supplies the plan and capabilities after checking scoped storage.
- `Tasks.TaskDefinitionCompiler` normalizes declarative task definitions with exact operation or MCP metadata supplied by the caller. `Tasks.TaskCapabilityValidator` checks canonical task payloads and determines their `TaskKind`.
- `Agents` validates authoring-time profile and graph bindings.

Control Plane and Runtime Infrastructure own catalog access, database
transactions, credentials and live policy. Temporal receives the existing
compiled plan contract through an activity.
