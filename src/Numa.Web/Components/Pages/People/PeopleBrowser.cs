using Numa.Web.Services;

namespace Numa.Web.Components.Pages;

public sealed class PeopleBrowser
{
    internal enum Questions { All, Either, ToAnswer, AwaitingReply }
    internal const int EncounterPageSize = 12;
    internal PeopleHistory History { get; }
    internal string Query { get; set; } = "";
    internal Questions Pending { get; set; }
    internal bool CommitmentsOnly { get; set; }
    internal int Chapter { get; set; }
    internal string Location { get; set; } = "";
    internal bool ByVisit => Chapter != 0 || Location.Length != 0;
    internal bool Filtered => ByVisit || Query.Length > 0 || Pending != Questions.All || CommitmentsOnly;
    internal int Limit { get; private set; } = 24;
    internal PeopleHistory.Person[] Matches { get; private set; } = [];

    internal PeopleBrowser(ReadingView view, int segment, int seenThrough)
    {
        History = new(view, segment, seenThrough);
        Filter();
    }

    internal void Filter()
    {
        Limit = 24;
        Refresh();
    }

    internal void More() => Limit += 24;
    internal void LoadOlder()
    {
        History.LoadOlder();
        Refresh();
    }

    internal void Clear()
    {
        Query = Location = "";
        Chapter = 0;
        Pending = Questions.All;
        CommitmentsOnly = false;
        Filter();
    }

    private void Refresh()
    {
        var term = Query.Trim();
        Matches = History.People.Where(p => (!CommitmentsOnly || p.Commitments > 0) &&
            (Pending switch
            {
                Questions.Either => p.ToAnswer > 0 || p.AwaitingReply > 0,
                Questions.ToAnswer => p.ToAnswer > 0,
                Questions.AwaitingReply => p.AwaitingReply > 0,
                _ => true
            }) && (!ByVisit || p.Encounters.Any(AtVisit)) &&
            (ReaderDiscovery.Contains(p.Name, term) || ReaderDiscovery.Contains(p.Description, term))).ToArray();
    }

    // Both filters must apply to the same visit, including return journeys.
    private bool AtVisit(PeopleHistory.Encounter encounter) =>
        (Chapter == 0 || encounter.Source.Chapter == Chapter) &&
        (Location.Length == 0 || encounter.Source.Location == Location);

    internal PeopleHistory.Encounter? Latest(PeopleHistory.Person person) => person.Encounters.FirstOrDefault(AtVisit);
    internal PeopleHistory.Encounter[] Encounters(string name) =>
        History.Find(name)?.Encounters.Where(AtVisit).ToArray() ?? [];
}
