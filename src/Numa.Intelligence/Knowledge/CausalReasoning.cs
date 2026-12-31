using Numa.Core;

namespace Numa.Intelligence;

internal enum CausalEffect { Related, HandedAway, Cleared }
internal readonly record struct CausalAnchor(int Start,CausalEffect Effect);

// An audit identifies the change. The journal separately verifies its author,
// delivery and scope. No subject key, private assertion or future text is part
// of the resulting citation. A later unseen change retires an earlier proof.
internal sealed class CausalReasoning
{
    private readonly BookEdition book;
    private readonly Reading state;
    private readonly Scene here;
    private readonly record struct Key(string Kind,string Id);
    private sealed record Receipt(int Turn,string Label,CausalEffect Effect=CausalEffect.Related,int Chapter=0);
    private readonly Dictionary<Key,int> latest=[];
    private readonly Dictionary<Key,Receipt> verified=[];
    private readonly HashSet<string> facts;
    private readonly Dictionary<(string Origin,string Action),int> decisions=[];

    internal CausalReasoning(BookEdition book,Reading state,Scene here,int window,CancellationToken token)
    {
        this.book=book;
        this.state=state;
        this.here=here;
        facts=state.Facts.ToHashSet(StringComparer.Ordinal);
        foreach (var turn in state.Turns.TakeLast(Math.Clamp(window,0,4096)))
        {
            token.ThrowIfCancellationRequested();
            foreach (var change in turn.Audit?.Changes ?? [])
                if (change.Kind is "fact" or "situation" or "item")
                    latest[new(change.Kind,change.Subject)]=turn.Revision;
        }
    }

    internal bool HasChanges=>latest.Count>0 || book.AuthorPolicy?.PassageDependencies?.Count>0;
    internal bool Candidate(Turn turn)=>book.AuthorPolicy?.PassageDependencies?.Any(link=>
        link.Origin==turn.FromSceneId && link.Action==turn.ActionId)==true || turn.Audit?.Changes.Any(change=>
        change.CauseRevision==turn.Revision && change.KnownTo.Contains(here.ViewpointId) &&
        latest.GetValueOrDefault(new(change.Kind,change.Subject))==turn.Revision)==true;

    internal void Confirm(Turn turn,StoryAction action,IReadOnlyList<string> before,IReadOnlyList<string> after,
        IReadOnlyList<PersonalItem>? prior,IReadOnlyList<PersonalItem>? held)
    {
        if (turn.Typed || turn.ActionId!=action.Id || action.Label!=turn.Label || turn.Minute>state.Minute ||
            turn.Audit is {} source && source.Actor!=here.ViewpointId ||
            book.FindScene(turn.FromSceneId) is not {} origin || origin.ViewpointId!=here.ViewpointId ||
            !action.Requires.All(before.Contains) || action.Forbids.Any(before.Contains) ||
            action.Held is {} required && prior?.Any(i=>i.SourceId==required.ItemId &&
                i.HolderId==required.HolderId && !i.Consumed && i.Container==null && i.Placement==null)!=true) return;
        if (book.AuthorPolicy?.PassageDependencies is { Count:>0 })
            decisions.TryAdd((turn.FromSceneId,turn.ActionId),turn.Revision);
        if (turn.Audit is not {} audit) return;
        foreach (var change in audit.Changes)
        {
            var id=change.Subject;
            var key=new Key(change.Kind,id);
            if (latest.GetValueOrDefault(key)!=turn.Revision || change.CauseRevision!=turn.Revision ||
                !change.KnownTo.Contains(here.ViewpointId)) continue;
            switch (change.Kind)
            {
                case "fact" when book.FactsById.TryGetValue(id,out var fact) && FactVisibility.ForViewpoint(fact,here) &&
                    book.AuthorPolicy?.ProtectedFacts.Contains(id)!=true:
                    if (fact.Relationship is {} relation && AuthorialIntegrity.CharacterProtected(book,relation.To)) break;
                    if (change.Effect=="established" && action.Add.Contains(id) &&
                        !before.Contains(id) && after.Contains(id) && facts.Contains(id))
                        verified[key]=new(turn.Revision,fact.Label,Chapter:origin.Chapter);
                    else if (change.Effect=="cleared" && action.EffectiveRemovals.Contains(id) &&
                        before.Contains(id) && !after.Contains(id) && !facts.Contains(id))
                        verified[key]=new(turn.Revision,fact.Label,CausalEffect.Cleared,origin.Chapter);
                    break;
                case "item" when prior!=null && held!=null:
                    if (Transfer(action,change,prior,held) is {} receipt) verified[key]=receipt;
                    break;
                case "situation" when action.SituationChanges.Any(c=>c.SituationId==id && !c.Observe) &&
                    Situations.Last(state,id) is {Cause:SituationCause.Action,Value:not null} value &&
                    value.Revision==turn.Revision && value.SceneId==turn.FromSceneId && value.SourceId==action.Id &&
                    value.KnownTo.Contains(here.ViewpointId) && book.SituationsById.TryGetValue(id,out var definition) &&
                    value.Value!=definition.InitialValue:
                    verified[key]=new(turn.Revision,definition.Label);
                    break;
            }
        }
    }

    // Both sides of an actual transfer must name the same authored object.
    // An empty inventory, a skipped pickup or another copy is no proof.
    private Receipt? Transfer(StoryAction action,StoryChange change,IReadOnlyList<PersonalItem> prior,
        IReadOnlyList<PersonalItem> held)
    {
        var id=change.Subject;
        var actor=here.ViewpointId;
        if (prior.FirstOrDefault(i=>i.SourceId==id) is not {Consumed:false,Placement:null,HolderId:{} from} before ||
            held.FirstOrDefault(i=>i.SourceId==id) is not {Consumed:false,Placement:null,Container:null,HolderId:{} to} after ||
            before.Id==Guid.Empty || before.Id!=after.Id || before.Name!=after.Name || before.OriginSceneId!=after.OriginSceneId ||
            from==to || from!=actor && to!=actor || change.Effect!=to || !state.PersonalItems.Contains(after) ||
            AuthorialIntegrity.CharacterProtected(book,from) || AuthorialIntegrity.CharacterProtected(book,to) ||
            book.FindScene(before.OriginSceneId)?.Possessions.Any(p=>p.Id==id && p.Name==before.Name)!=true) return null;
        bool handoff=action.Handoff is {} h && h.ItemId==id && h.FromId==from && h.ToId==to;
        bool exchanged=action.Exchange is {} e && (e.GiveId==id && from==actor && to==e.PersonId ||
            e.ReceiveId==id && from==e.PersonId && to==actor);
        if (!handoff && !exchanged) return null;
        if (from==actor)
        {
            var name=StoryEngine.MatchText(after.Name);
            bool Copy(PersonalItem item)=>item.Id!=after.Id && !item.Consumed &&
                (item.SourceId==id || StoryEngine.MatchText(item.Name)==name);
            if (name.Length==0 || prior.Any(Copy) || held.Any(Copy) || state.PersonalItems.Any(Copy)) return null;
        }
        return new(change.CauseRevision,after.Name,from==actor ? CausalEffect.HandedAway : CausalEffect.Related);
    }

    internal IReadOnlyDictionary<int,CausalAnchor[]> Anchors(Scene target,CancellationToken token)
    {
        var matches=new Dictionary<int,List<CausalAnchor>>();
        if (verified.Count==0 && decisions.Count==0 || target.Passage.Length>128*1024 || target.HistoryScope!=here.HistoryScope ||
            target.ViewpointId!=here.ViewpointId || target.Chapter<here.Chapter ||
            book.ProfileIdentities.At(here.ViewpointId,null,here.Chapter)!=
                book.ProfileIdentities.At(target.ViewpointId,null,target.Chapter) ||
            !ChapterPlan.Supported(book,target)) return new Dictionary<int,CausalAnchor[]>();
        var positions=new HashSet<(int Offset,int Turn,CausalEffect Effect)>();
        foreach (var link in book.AuthorPolicy?.PassageDependencies ?? [])
        {
            if (positions.Count>=64) break;
            if (link.Destination==target.Id && decisions.TryGetValue((link.Origin,link.Action),out int turn) &&
                target.Passage.IndexOf(link.Quote,StringComparison.Ordinal) is >=0 and var offset)
                positions.Add((offset,turn,CausalEffect.Related));
        }
        var searched=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
        void Phrase(Receipt receipt,string name)
        {
            if (name.Length is <3 or >240 || positions.Count>=64) return;
            if (!searched.TryGetValue(name,out var offset))
            {
                if (searched.Count>=128) return;
                token.ThrowIfCancellationRequested();
                offset=WorldStudy.FindPhrase(target.Passage,name.TrimEnd('.'),StringComparison.OrdinalIgnoreCase);
                searched[name]=offset;
            }
            if (offset>=0) positions.Add((offset,receipt.Turn,receipt.Effect));
        }
        void Locate(Key key,int? start=null,bool cleared=false)
        {
            if (positions.Count>=64 || !verified.TryGetValue(key,out var receipt) ||
                (receipt.Effect==CausalEffect.Cleared)!=cleared) return;
            if (start is int offset) positions.Add((offset,receipt.Turn,receipt.Effect));
            else Phrase(receipt,receipt.Label);
            if (key.Kind!="fact" || !book.FactsById.TryGetValue(key.Id,out var definition)) return;
            // Alternative assertions are private comparison vocabulary. Only
            // the offset of a literal occurrence survives this check.
            foreach (var phrase in definition.Assertions ?? []) Phrase(receipt,phrase);
            if (cleared || definition.Relationship is not {} relation ||
                book.ProfileIdentities.At(relation.To,null,receipt.Chapter)!=
                    book.ProfileIdentities.At(relation.To,null,target.Chapter)) return;
            var present=target.Id==here.Id ? target.At(state) : target;
            if (present.People.Find(p=>p.Id==relation.To) is not {} person ||
                !SocialInteractions.Identified(present,state,person) ||
                !Attention.Sees(present,person.Id,present.ViewpointId)) return;
            foreach (var name in person.Aliases.Prepend(person.Name).Take(12))
                if (!present.People.Any(p=>p.Id!=person.Id && (p.Name.Equals(name,StringComparison.OrdinalIgnoreCase) ||
                    p.Aliases.Contains(name,StringComparer.OrdinalIgnoreCase)))) Phrase(receipt,name);
        }
        // The offset of an authored claim is stronger than a name match. The
        // usual protected-span check still prevents rewriting that claim.
        foreach (var claim in target.Claims)
            switch (claim)
            {
                case SituationClaim s: Locate(new("situation",s.SituationId),s.Start); break;
                case LocationClaim p: Locate(new("item",p.ItemId),p.Start); break;
            }
        if (SceneContinuity.Arrival(target,state) is {} arrival)
        {
            foreach (var id in arrival.Requires) Locate(new("fact",id));
            if (arrival.Held is {} guard) Locate(new("item",guard.ItemId));
        }
        // A future action is only a possible dependency. Recheck the actual
        // eligible pool at arrival before making any live consultation.
        var actions=target.Actions.Where(a=>a.Requires.Count!=0 || a.Forbids.Count!=0 || a.Held!=null ||
            a.SituationRequires.Count!=0).Take(128).ToArray();
        var eligible=target==here && actions.Length>0
            ? StoryEngine.Available(book,state).Select(a=>a.Id).ToHashSet(StringComparer.Ordinal) : null;
        foreach (var action in actions)
        {
            token.ThrowIfCancellationRequested();
            if (eligible?.Contains(action.Id)==false || !StoryEngine.IsEligible(action,facts) ||
                !SceneContinuity.Matches(action.Held,state) ||
                action.SituationRequires.Any(s=>!Situations.Meets(state,s,target.ViewpointId))) continue;
            foreach (var id in action.Requires) Locate(new("fact",id));
            foreach (var id in action.Forbids) Locate(new("fact",id),cleared:true);
            if (action.Held is {} guard) Locate(new("item",guard.ItemId));
            foreach (var s in action.SituationRequires) Locate(new("situation",s.SituationId));
        }
        // A missing physical prerequisite can make a later command
        // unavailable. Cite only the independently visible object in prose,
        // never the command, label, destination or hypothetical outcome.
        foreach (var (key,receipt) in verified.Where(p=>p.Value.Effect==CausalEffect.HandedAway).Take(32))
        {
            if (target.Possessions.Any(p=>p.Id!=key.Id && p.Name.Equals(receipt.Label,StringComparison.OrdinalIgnoreCase)) ||
                target.InitialPlacements.Any(p=>p.Id!=key.Id && p.Name.Equals(receipt.Label,StringComparison.OrdinalIgnoreCase)))
                continue;
            Phrase(receipt,receipt.Label);
        }
        if (positions.Count>0)
            foreach (var (start,line) in ReasoningQuestions.Sentences(target.Passage))
            {
                token.ThrowIfCancellationRequested();
                foreach (var (offset,turn,effect) in positions)
                {
                    if (offset<start || offset>=start+line.Length) continue;
                    if (!matches.TryGetValue(turn,out var starts)) matches[turn]=starts=[];
                    var anchor=new CausalAnchor(start,effect);
                    if (starts.Count<4 && !starts.Contains(anchor)) starts.Add(anchor);
                }
            }
        return matches.OrderByDescending(p=>p.Key).Take(16).ToDictionary(p=>p.Key,p=>p.Value.ToArray());
    }
}
