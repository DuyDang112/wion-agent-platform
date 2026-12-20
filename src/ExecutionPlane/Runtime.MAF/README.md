# Runtime.MAF

See [solution README](../../../README.md), [architecture](../../../architecture.MD), [scope](../../../docs/WIONAGENT.md#1-scope-and-system-principles) and [next milestones](../../../docs/WIONAGENT.md#13-engineering-decisions-and-roadmap).

Native MAF invocation and middleware. Read Runtime/MafAgentInvoker.cs → Agents/MafAgentFactory.cs →
Context/ → Pipeline/ → Gateway/GatewayChatClient.cs → Gateway/ModelGateway.cs. The gateway owns the
at-most-one local dispatch contract; the native SDK owns the agent lifecycle, never provider authority.

The OpenAiChatProvider is a bounded HTTP provider behind the same gateway contract. It cannot bypass the published route, activity authority, price reservation or durable model receipt. Agent.Worker owns the provider selection and key injection.

Advanced profile: native context provider, native guardrail middleware and bounded AIFunction via JSON intent. Runtime.MAF uses IAgentContextReader, IToolInvoker, IModelGateway only; PostgreSQL details remain in Infrastructure. No direct provider or tool endpoints in agent instructions. See the manual, Agent runtime and tools.
