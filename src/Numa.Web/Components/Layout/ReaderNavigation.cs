using Microsoft.AspNetCore.Components;

namespace Numa.Web.Components.Layout;

internal static class ReaderNavigation
{
    // Match link navigation in navigation.js. Only the current reader location
    // belongs in browser history. The book owns its page and turn history.
    internal static void OpenInPlace(this NavigationManager navigation, string destination) =>
        navigation.NavigateTo(destination, replace: true);
}
