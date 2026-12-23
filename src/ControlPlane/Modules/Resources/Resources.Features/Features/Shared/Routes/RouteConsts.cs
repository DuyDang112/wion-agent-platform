namespace WionAgent.ControlPlane.Resources.Features;

internal static class RouteConsts
{
    internal const string HttpConnections = "/connections";

    internal const string Mcp = "/mcp";

    internal const string Knowledge = "/deployments/{id:guid}/knowledge";

    internal const string EffectiveModels = "/models";

    internal const string PlatformModels = "/platform/model-versions/";

    internal const string OrganizationProviders = "/organizations/{org:guid}/model-providers";

}
