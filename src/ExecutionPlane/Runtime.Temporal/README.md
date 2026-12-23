# Runtime.Temporal

`DynamicWorkflow` runs `dag-v5` plans with deterministic control flow,
native approval timers and Signal/Update handlers. Database and connector
I/O runs in activities or the dispatcher.

Task Worker hosts separate Temporal workers for workflow/control and task
execution. They share project discovery and a Temporal client. Each
queue retains its own activity registrations and slot limits.
