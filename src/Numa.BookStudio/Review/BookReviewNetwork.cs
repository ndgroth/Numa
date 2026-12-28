namespace Numa.BookStudio;

internal sealed partial class BookReviewRecords
{
    internal static IReadOnlyList<(string Id,string Label)> NetworkViews { get; } =
    [
        ("gaps","Passages to review"), ("people","Character timelines"), ("relationships","Directed relationships"),
        ("groups","Recurring groups"), ("mentions","Co-mentions only")
    ];

    internal static IReadOnlyList<string> NetworkNames(CastNetworkReport report) =>
        report.People.Select(p=>p.Name)
            .Concat(report.Pairs.SelectMany(p=>new[]{p.First,p.Second}))
            .Concat(report.Groups.SelectMany(g=>g.Names))
            .Concat(report.Priorities.Select(p=>p.Name))
            .Concat(report.ReviewedGroups is {} study
                ? study.First.Members.Concat(study.Second.Members).Select(m=>m.Name) : [])
            .Distinct(StringComparer.Ordinal).Order(StringComparer.OrdinalIgnoreCase).ToArray();

    // Keep a small, navigable neighbourhood around the selected person.
    // Show a return arrow only if there are citations in both directions.
    internal static IEnumerable<(string Other,string Label)> Connections(CastNetworkReport report,string member)
    {
        return report.Pairs.Where(p=>p.First==member || p.Second==member).Select(pair=>
        {
            string other=pair.First==member ? pair.Second : pair.First;
            bool outward=pair.Moments.Any(m=>m.From==member && m.To==other);
            bool inward=pair.Moments.Any(m=>m.To==member && m.From==other);
            var label=(outward,inward) switch
            {
                (true,true) => $"{member} ↔ {other}",
                (true,false) => $"{member} → {other}",
                (false,true) => $"{other} → {member}",
                _ => $"{other} · Co-mention only"
            };
            return (other,label,directed:outward || inward,pair.Chapters);
        }).OrderByDescending(e=>e.directed).ThenByDescending(e=>e.Chapters).ThenBy(e=>e.other,StringComparer.Ordinal)
            .Take(8).Select(e=>(e.other,e.label));
    }

    // Member filters select a participant in the record. The ordinary text
    // search also finds names that appear incidentally in the citations.
    internal static IEnumerable<ReviewEntry> NetworkEntries(CastNetworkReport report,string? view,string? member,
        bool published=false)
    {
        string unit=published ? "Chapter" : "Section";
        if (view is null or "groups" && report.ReviewedGroups is {} study)
        {
            var members=study.First.Members.Concat(study.Second.Members).ToArray();
            if (member==null || members.Any(m=>m.Name==member))
                yield return new($"{study.First.Name} and {study.Second.Name}",
                    study.Relation=="compete" ? "Competition between groups" : "Cooperation between groups",
                    Summary:"Private interpretation of how the groups' interests developed.")
                {
                    Chapters=members.Select(m=>m.Chapter).Append(study.EarlierChapter).Append(study.LaterChapter),
                    Fields=[F(study.First.Name,Join(study.First.Members.Select(m=>m.Name))),
                        F(study.Second.Name,Join(study.Second.Members.Select(m=>m.Name))),
                        F("Reviewed interpretation",study.Interpretation)],
                    Evidence=[
                        ..members.Select(m=>new ReviewCitation(m.Name,m.Evidence.Quote,m.Evidence.ParagraphId,m.Chapter)),
                        new("Earlier encounter",study.Earlier.Quote,study.Earlier.ParagraphId,study.EarlierChapter),
                        new("Later encounter",study.Later.Quote,study.Later.ParagraphId,study.LaterChapter)]
                };
        }
        if (view is null or "gaps")
            foreach (var item in report.Priorities)
            {
                if (member!=null && member!=item.Name) continue;
                yield return new(item.Name,"Passage to review",Summary:item.Reason)
                {
                    Chapters=[item.Chapter], Evidence=Cite([item.Evidence],"Check this passage")
                };
            }

        if (view is null or "relationships")
            foreach (var pair in Pairs(directed:true)) yield return pair;

        if (view is null or "people")
            foreach (var person in report.People)
            {
                if (member!=null && member!=person.Name) continue;
                string extent=person.FirstChapter==person.LastChapter ? $"{unit} {person.FirstChapter}" :
                    $"{unit}s {person.FirstChapter}–{person.LastChapter}";
                string summary=$"{extent} · {Count(person.Paragraphs,"paragraph")} · " +
                    (published ? Count(person.Chapters,"chapter") : $"{person.ReviewedChapters} of {person.Chapters} sections reviewed.");
                yield return new(person.Name,"Character timeline",Summary:summary)
                {
                    Chapters=person.Moments.Select(m=>m.Chapter).Append(person.FirstChapter).Append(person.LastChapter),
                    Fields=[F("Other characters named alongside",Number(person.Partners)),..Interpretations(person.Moments)],
                    Evidence=Sources(person.Moments)
                };
            }

        if (view is null or "groups")
            foreach (var group in report.Groups)
            {
                if (member!=null && !group.Names.Contains(member,StringComparer.Ordinal)) continue;
                yield return new(Join(group.Names),"Recurring group",Summary:
                    $"These names appear together in {Count(group.Paragraphs,"paragraph")} across {Count(group.Chapters,unit.ToLowerInvariant())}.")
                {
                    Chapters=group.Moments.Select(m=>m.Chapter),
                    Fields=Interpretations(group.Moments),Evidence=Sources(group.Moments)
                };
            }

        if (view is null or "mentions")
            foreach (var pair in Pairs(directed:false)) yield return pair;

        static string Count(int value,string unit)=>value==1 ? $"1 {unit}" : $"{value:N0} {unit}s";

        IEnumerable<ReviewEntry> Pairs(bool directed)
        {
            foreach (var pair in report.Pairs)
            {
                if (member!=null && member!=pair.First && member!=pair.Second) continue;
                var directions=pair.Moments.Where(m=>m.From!=null && m.To!=null)
                    .Select(m=>$"{m.From} → {m.To}").Distinct(StringComparer.Ordinal).ToArray();
                if (directed!=(directions.Length>0)) continue;
                var title=directed ? Join(directions) : $"{pair.First} · {pair.Second}";
                var summary=published && directed ? "The published profile describes this direction. Check its cited chapters." :
                    directed ? "Follow the cited relationship in the direction shown." :
                    "The text names both people. A relationship still needs evidence.";
                yield return new(title,directed ? "Directed relationship" : "Co-mention only",Summary:summary)
                {
                    Chapters=pair.Moments.Select(m=>m.Chapter),
                    Fields=published && directed ? Interpretations(pair.Moments) :
                        [F(unit+"s",Number(pair.Chapters)),F("Paragraphs",Number(pair.Paragraphs)),..Interpretations(pair.Moments)],
                    Evidence=Sources(pair.Moments)
                };
            }
        }

        static string Moment(NetworkMoment m)=>m.From!=null && m.To!=null ? $"{m.Kind} · {m.From} → {m.To}" : m.Kind;
        IEnumerable<ReviewField> Interpretations(IEnumerable<NetworkMoment> moments) =>
            moments.Where(m=>!string.IsNullOrWhiteSpace(m.Interpretation))
                .Select(m=>F($"{unit} {m.Chapter} · {Moment(m)}",m.Interpretation));
        static IEnumerable<ReviewCitation> Sources(IEnumerable<NetworkMoment> moments) =>
            moments.Select(m=>new ReviewCitation(Moment(m),m.Evidence.Quote,m.Evidence.ParagraphId,m.Chapter));
    }
}
