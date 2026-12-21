using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

// Keep the edition's role order and derive seat numbers from the chosen
// story. The same character can occupy a different seat in another story.
internal sealed class SharedRoutePicker
{
    internal sealed record Invitation(SharedBook Story, int Seat, bool InSync)
    {
        internal string Role => Story.Roles[Seat];
    }

    internal SharedSetup Menu { get; }
    internal int[] Sizes { get; }
    internal string Query { get; set; } = "";
    internal int? Partner { get; set; }
    internal int? GroupSize { get; set; }
    internal bool MostDecisions { get; set; }
    internal bool InSync { get; set; }
    internal bool Filtered => Partner != null || GroupSize != null || MostDecisions || !string.IsNullOrWhiteSpace(Query);
    internal PersonaCard[] Hosts { get; private set; } = [];
    internal SharedBook[] Stories { get; private set; } = [];
    internal PersonaCard? Host { get; private set; }
    internal SharedBook? Story { get; private set; }
    internal Invitation? Review => Story == null || Host == null ? null :
        new(Story, Array.IndexOf(Story.RoleIds, Host.ActionId), InSync);
    private SharedBook[] compatible = [];

    internal SharedRoutePicker(SharedSetup menu)
    {
        Menu = menu;
        Sizes = menu.Routes.SelectMany(route => route.IsChapterReading
            ? Enumerable.Range(2, route.Roles.Length - 1) : Enumerable.Repeat(route.Roles.Length, 1)).Distinct().Order().ToArray();
        Reset();
    }

    internal void Reset()
    {
        Query = "";
        GroupSize = Partner = null;
        MostDecisions = false;
        Filter();
        if (Host == null && Hosts.Length > 0) ChooseHost(Hosts[0]);
    }

    internal void Filter()
    {
        var partnerId = Partner is int index ? Menu.Roles.ElementAtOrDefault(index)?.ActionId : null;
        var candidates = Menu.Roles.Where(p => p.ActionId != partnerId && ReaderDiscovery.Matches(p, Query)).ToArray();
        var requested = candidates.Select(p => p.ActionId).ToHashSet(StringComparer.Ordinal);
        compatible = Menu.Routes.Where(route =>
            (Partner == null || partnerId != null && route.RoleIds.Contains(partnerId)) &&
            (GroupSize is not int size || size >= 2 && (route.IsChapterReading
                ? size <= route.Roles.Length : size == route.Roles.Length)) &&
            route.RoleIds.Any(requested.Contains)).ToArray();
        if (MostDecisions && compatible.Length > 0)
        {
            var maximum = compatible.Max(route => route.JointDecisions);
            compatible = compatible.Where(route => route.JointDecisions == maximum).ToArray();
        }
        var available = compatible.SelectMany(route => route.RoleIds).ToHashSet(StringComparer.Ordinal);
        Hosts = candidates.Where(person => available.Contains(person.ActionId)).ToArray();
        if (Host != null && Hosts.Contains(Host)) ChooseHost(Host);
        else
        {
            // A filter must not silently assign the host a different character.
            Host = null;
            Story = null;
            Stories = [];
        }
    }

    internal void ChooseHost(PersonaCard person)
    {
        if (!Hosts.Contains(person)) return;
        Host = person;
        Stories = compatible.Where(route => route.RoleIds.Contains(person.ActionId)).ToArray();
        if (Story == null || !Stories.Contains(Story)) Story = Stories[0];
    }

    internal void ChooseStory(SharedBook story)
    {
        if (Stories.Contains(story)) Story = story;
    }

    internal string OtherRoles(SharedBook story) =>
        string.Join(", ", story.SeatOrder.Where(seat => story.RoleIds[seat] != Host?.ActionId).Select(seat => story.Roles[seat]));
}
