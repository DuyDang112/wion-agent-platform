# Runtime.MAF

See [solution README](../../../README.md), [architecture](../../../architecture.MD), [scope](../../../docs/WIONAGENT.md#1-scope-and-system-principles) and [next milestones](../../../docs/WIONAGENT.md#13-engineering-decisions-and-roadmap).

`IAgentRuntime` resolves to `MafAgentRuntime` in the Agent Worker activity
scope. The runtime checks the exact pins and live policy before loading input
and creating a native session. The factory and middleware assemble authorized
context and validate the candidate. The chat client calls the metered gateway,
which owns the local send-once contract. The runtime rechecks policy before
handing its candidate to the step journal. [Runtime](Runtime/MafAgentRuntime.cs) ·
[Factory](Sessions/MafAgentFactory.cs) · [Chat client](Pipeline/GatewayChatClient.cs) ·
[Model gateway](../Runtime.Models/Gateway/ModelGateway.cs)

The OpenAiChatProvider is a bounded HTTP provider behind the same gateway contract. It cannot bypass the published route, activity authority, price reservation or durable model receipt. Agent.Worker owns the provider selection and key injection.

Advanced profile: native context provider, native guardrail middleware and bounded AIFunction via JSON intent. Runtime.MAF uses IAgentContextReader, IToolInvoker, IModelGateway only; PostgreSQL details remain in Infrastructure. No direct provider or tool endpoints in agent instructions. See the manual, Agent runtime and tools.
