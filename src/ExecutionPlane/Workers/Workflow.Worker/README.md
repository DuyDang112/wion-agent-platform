# Workflow.Worker

Temporal DynamicWorkflow poller and deterministic control activity host. No dispatch loop, no management CLI, no operator or publisher credentials. ControlPlane.Api is the management/admission surface; DurableDispatch.Worker owns delivery and projection.
