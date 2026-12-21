using System.Text.Json;
using Microsoft.JSInterop;

namespace Numa.Web.Services;

internal static class FavoriteMigration
{
    public static async Task ImportAsync(IJSRuntime js, ReaderLibrary library)
    {
        string? stored;
        try { stored = await js.InvokeAsync<string?>("localStorage.getItem", "numa.favorites"); }
        catch (JSDisconnectedException) { return; }
        if (string.IsNullOrWhiteSpace(stored)) return;
        if (stored.Length > 65536) throw new InvalidDataException("Saved favourites exceed the supported size.");
        var favorites = JsonSerializer.Deserialize<string[]>(stored) ?? [];
        if (favorites.Length == 0) return;
        await library.ImportFavoritesAsync(favorites);
    }
}
