namespace WionAgent.ControlPlane.Resources.Domain;

public static class ResourceInput
{
    public static bool IsText(
        string? value,
        int maximum) =>
        value is { Length: > 0 } && value.Length <= maximum && !value.Any(char.IsControl);

    public static bool IsVisible(
        string value,
        int maximum) =>
        value.Length > 0 && value.Length <= maximum && value.All(character => character is >= '!' and <= '~');

    public static bool IsOptionalSecret(string? value) => value is null || IsVisible(value, 4096);

    public static bool IsKey(string? key) =>
        key is { Length: >= 1 and <= 64 } && key[0] is >= 'a' and <= 'z' &&
        key.All(character => character is >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '.');
}
