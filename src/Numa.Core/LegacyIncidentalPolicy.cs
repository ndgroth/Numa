namespace Numa.Core;

// Version 1 editions shipped with these defaults. New editions declare their own policy.
internal static class LegacyIncidentalPolicy
{
    internal static readonly string[] ProtectedTerms =
    [
        "key", "keys", "phone", "letter", "report", "photograph", "photo", "prescription",
        "medication", "medicine", "pill", "passport", "identification", "gold", "vault"
    ];
    internal static readonly string[] CommonObjects =
    [
        "book", "toast", "pen", "pencil", "napkin", "spoon", "fork", "cup", "mug", "glass", "cloth", "paperclip", "bread", "leaflet", "stone", "flower"
    ];
    internal static bool FitsEnvironment(Scene scene, string head)
    {
        var foodSetting = scene.Location.Contains("kitchen", StringComparison.OrdinalIgnoreCase) ||
            scene.Location.Contains("café", StringComparison.OrdinalIgnoreCase) ||
            scene.Location.Contains("cafe", StringComparison.OrdinalIgnoreCase);
        return foodSetting && head is "toast" or "bread" or "spoon" or "fork" or "napkin" or "mug" or "cup";
    }
}
