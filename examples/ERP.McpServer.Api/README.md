# Internal ERP MCP example

This ASP.NET Core sample uses the official .NET MCP SDK and exposes the read-only
`lookup_order` tool at `/mcp`. Its synthetic result contains the requested order
ID and the organization and project from the authenticated access token. The
resource server requires an active OpenIddict machine token for audience
`wionagent-erp` with scope `mcp_erp_read`. Its separate confidential client
credential is used only for introspection.

Run the combined Compose stack and lifecycle smoke using the
[v2.2 deployment guide](../../docs/V2.2.md#deployment-and-examples). The smoke
uses generated identifiers and sends secrets only in authenticated HTTP requests.
