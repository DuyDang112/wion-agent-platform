# WionAgent architecture

- [v2.2 candidate architecture, MCP and identity ERD](docs/V2.2.md#architecture)
- [v2.1 architecture, package boundaries, ERDs and sequence diagrams](docs/V2.1.md)
- [v2.0 foundation system architecture and execution mechanics](docs/WIONAGENT.md#2-architecture-and-data-model)

The v2.3 candidate hosts the existing workflow, activity and tool pools in a
single Execution.Task.Worker application. Execution.Agent.Worker retains agent
execution and DurableDispatch.Worker independently delivers durable commands.
The [Task Worker deployment guide](src/ExecutionPlane/Workers/Execution.Task.Worker/README.md)
describes the pool credentials and resource limits.
