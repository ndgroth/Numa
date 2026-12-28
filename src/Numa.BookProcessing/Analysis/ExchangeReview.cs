using System.Text.RegularExpressions;
using Numa.Core;

namespace Numa.BookStudio;

// Compare the wording of two direct exchanges the same role took part in.
// The choice concerns the reader's attention. It cannot grant speech,
// agreement, access, independent knowledge or physical co-presence.
internal static partial class ExchangeReview
{
    internal sealed record Account(string Actor,string Listener,string Name,string Kind,StudioEvidence Evidence);
    private sealed record Visit(int Index,int Position,AdaptedScene Scene,Account Account)
    {
        internal string Id=>EditionCompiler.RouteSceneId(Scene.Viewpoint,Position);
    }

    [GeneratedRegex(@"^(?<actor>\p{Lu}[\p{L}’-]+(?: \p{Lu}[\p{L}’-]+)?) (?<act>asked|told) (?<listener>\p{Lu}[\p{L}’-]+(?: \p{Lu}[\p{L}’-]+)?) (?<form>to|that|whether|why|when|who|where|how|what) [^“”""?!;:]{3,134}\.$",
        RegexOptions.CultureInvariant,100)]
    private static partial Regex Direct();

    internal static Account? Read(AdaptedScene scene,IReadOnlyDictionary<string,CastProfile> names,ParticipationImport identity)
    {
        if (scene.Viewpoint==FullBookCompiler.BaselineId || scene.Evidence is not [var citation] ||
            citation.Quote!=scene.Passage || citation.Quote.Length>185 || scene.SourceContext==null ||
            !CapabilityPreparation.DirectStatement(scene.SourceContext,citation.Quote) ||
            scene.ReviewFindings.Count!=0 ||
            Direct().Match(citation.Quote) is not {Success:true} match ||
            // The outer attribution establishes only that one person told
            // the other something. Keep nested and remote accounts out.
            ParticipationImport.Nonlocal(citation.Quote[match.Groups["form"].Index..])) return null;
        string? Person(string name) =>
            names.GetValueOrDefault(StudioSource.Key(name)) is {} profile &&
            identity.Speakers.At(scene.Chapter).Identify(name)==profile.Id ? profile.Id : null;
        var name=match.Groups["actor"].Value;
        var actor=Person(name);
        var other=Person(match.Groups["listener"].Value);
        if (actor==null || other==null || scene.Viewpoint!=actor && scene.Viewpoint!=other ||
            !identity.DistinctPeople(scene.Chapter,actor,other)) return null;
        var kind=(match.Groups["act"].Value,match.Groups["form"].Value) switch
        {
            ("asked","to")=>"request",("told","that")=>"account",
            ("asked",not "that")=>"question",_=>null
        };
        return kind==null ? null : new(actor,other,name,kind,citation);
    }

    internal static StudioDraft Improve(StudioDraft draft,ImportedBook source,IReadOnlyList<string> roles,
        StoryPackage baseline,CancellationToken token)
    {
        var names=ManuscriptCast.UniqueNames(draft.Cast);
        var identity=new ParticipationImport(draft,source);
        var proposed=new List<(Visit First,Visit Last,SceneChoice Choice)>();
        foreach (var route in draft.Scenes.Index().Where(p=>p.Item.Viewpoint!=FullBookCompiler.BaselineId)
            .GroupBy(p=>p.Item.Viewpoint))
        {
            token.ThrowIfCancellationRequested();
            var visits=route.OrderBy(p=>p.Item.Order)
                .Select((p,i)=>Read(p.Item,names,identity) is {} a ? new Visit(p.Index,i,p.Item,a) : null)
                .OfType<Visit>().ToArray();
            foreach (var first in visits)
            {
                if (first.Scene.RoleEnriched || first.Scene.Choices.Count is <1 or >=4 ||
                    first.Scene.Choices.Any(c=>c.ChoiceEvidence!=null || c.TargetOrder!=null || c.AlternateEnding!=null) ||
                    first.Scene.World!=null ||
                    draft.Histories?.Paths.Any(p=>p.Viewpoint==route.Key && p.OriginOrder==first.Scene.Order)==true) continue;
                var later=visits.FirstOrDefault(b=>b.Position>first.Position && b.Position-first.Position<=16 &&
                    b.Scene.Chapter>first.Scene.Chapter && b.Account.Actor==first.Account.Actor &&
                    b.Account.Listener==first.Account.Listener && b.Scene.World==null && b.Scene.Passage!=first.Scene.Passage &&
                    b.Account.Name==first.Account.Name && !b.Scene.RoleEnriched);
                if (later==null) continue;
                bool Stable(string id)=>draft.CastIdentities?.ActorFor(id,first.Scene.Chapter)==
                    draft.CastIdentities?.ActorFor(id,later.Scene.Chapter);
                if (!Stable(first.Account.Actor) || !Stable(first.Account.Listener)) continue;
                var subject=first.Account.Actor==route.Key ? $"your {first.Account.Kind}" :
                    $"{first.Account.Name}’s {first.Account.Kind}";
                var choice=new SceneChoice($"Pick out the exact terms of {subject}",
                    $"You fix the wording in your mind, keeping it separate from anything you might read into it.\n\n{first.Scene.Passage}",
                    first.Scene.Passage,null,null,$"Compare this with {subject}",
                    $"{first.Scene.Passage}\n\n{later.Scene.Passage}")
                    {ChoiceEvidence=first.Account.Evidence,CallbackTarget=new(later.Scene.Order,later.Account.Evidence)};
                proposed.Add((first,later,choice));
                break;
            }
            if (proposed.Count==12) break;
        }
        if (proposed.Count==0) return draft;
        // A speaker's own comparison is possible even if there is no
        // repeated listener route. Never invent the missing viewpoint.
        proposed=proposed.OrderByDescending(c=>c.First.Scene.Viewpoint==c.First.Account.Listener)
            .DistinctBy(c=>(c.First.Account.Evidence,c.Last.Account.Evidence)).Take(3).ToList();
        var scenes=draft.Scenes.ToList();
        foreach (var (first,_,choice) in proposed)
            scenes[first.Index]=first.Scene with {Choices=[..first.Scene.Choices,choice]};
        var revised=draft with {Scenes=scenes};
        if (ConsequenceEditing.TryCompile(revised,source,roles,token) is not {} edition) return draft;
        var probe=new AgencyPlaytest(edition);
        foreach (var (first,last,choice) in proposed)
        {
            token.ThrowIfCancellationRequested();
            var move=EditionCompiler.RouteChoiceId(first.Id,first.Scene.Choices.Count+1);
            var skip=baseline.Book.FindScene(first.Id)?.Actions.FirstOrDefault(ReadingControls.Continue);

            if (skip==null || baseline.Book.FindScene(last.Id)?.Actions.Any(a=>a.Label==choice.CallbackLabel)!=false ||
                probe.Probe(first.Id,move,skip.Id,token,EditionCompiler.CallbackId(move),last.Id)
                    is not {Verified:true,FirstEarned:true}) return draft;
        }
        return revised;
    }
}
