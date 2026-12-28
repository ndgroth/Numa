using System.Text.RegularExpressions;

namespace Numa.Core;

// Concurrent requests share a single departure, one clock change and one
// journal entry. The secondary activity must be grounded at the origin.
public static partial class JointIntention
{
    [GeneratedRegex(@"^(?<move>.+?)(?:\s*,\s*|\s+(?:while|whilst|tout en|en)\s+)(?<side>(?:taking|picking up|carrying|holding|looking at|watching|listening|inspecting|take|pick up|prenant|emportant|tenant|regardant|observant|écoutant|prendre|ramassant)\b.*)$",RegexOptions.CultureInvariant|RegexOptions.IgnoreCase|RegexOptions.NonBacktracking)]
    private static partial Regex Pair();
    [GeneratedRegex(@"\s+(?:without (?:being (?:seen|noticed)|attracting attention|anyone noticing|drawing attention)|unnoticed|sans (?:être vu[e]?|attirer l.attention|me faire remarquer))$",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Unseen();
    [GeneratedRegex(@"\b(?:quietly|silently|discreetly|en silence|silencieusement|discrètement)\b",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant)]
    private static partial Regex Quiet();

    public static (StoryAction Action,Reading State)? TryResolve(BookEdition book,WorldGuide guide,Reading state,
        IReadOnlyList<StoryAction> allowed,string input)
    {
        if(input.Length>600 || input.IndexOfAny([';','“','”','"','«','»',':','?'])>=0 ||
            CharacterDialogue.IsDirectUtterance(input) || ReaderIntentions.IsControl(input) ||
            StoryEngine.MatchAction(allowed,input)!=null)return null;
        var scene=book.FindScene(state.SceneId)!.At(state);
        if(!ReaderIntentions.Available(scene,state) || ReaderIntentions.Freedom(state)==NarrativeFreedom.Faithful)return null;
        var text=input.Trim().TrimEnd('.','!');
        bool unseen=Unseen().IsMatch(text);
        var match=Pair().Match(Unseen().Replace(text,""));
        if(!match.Success)return null;
        var move=match.Groups["move"].Value.Trim();
        var side=match.Groups["side"].Value.Trim();
        bool quiet=Quiet().IsMatch(move);
        if(quiet)move=string.Join(' ',Quiet().Replace(move,"").Split(' ',StringSplitOptions.RemoveEmptyEntries));
        var exact=StoryEngine.MatchAction(allowed,move);
        if(exact==null && CommandPhrasing.Parse(move,true) is {Cautious:true})
            throw new InvalidOperationException("Spell out the movement and each condition separately.");
        var choices=allowed.Where(a=>exact==null ? ReaderIntentions.EquivalentCommands(move,a.Label) : a.Id==exact).Take(2).ToArray();
        // Leave ordinary noun conjunctions and already supported stationary
        // observations to the main grammar.
        if(choices is not [{To:not null} primary] || primary.To==scene.Id)
        {
            if(!unseen && !quiet && !text.Contains(" while ",StringComparison.OrdinalIgnoreCase) &&
                !text.Contains(", taking ",StringComparison.OrdinalIgnoreCase))return null;
            throw new InvalidOperationException("Choose a reachable destination and a supported companion action.");
        }
        var french=ReaderIntentions.InFrench(input);
        InvalidOperationException Unable()=>new(french?"Ces actions ne peuvent pas être vérifiées ensemble. Rien n’a changé.":
            "I can’t verify both actions together. Nothing has changed.");
        ReaderIntentions.ValidateUtterance(move);
        ReaderIntentions.ValidateUtterance(side);
        var destination=book.FindScene(primary.To!);
        if(primary.IsIncidental || primary.Timing != null || primary.Speech.Count>0 || primary.Hearing!=null || primary.Handoff!=null || primary.Exchange!=null ||
            primary.Account!=null || primary.Attempt!=null || primary.Object!=null || primary.Held!=null ||
            primary.Audible && (quiet || unseen) || destination?.ViewpointId!=scene.ViewpointId ||
            scene.SourceHandoffs.Count>0 || scene.SourceSituations.Count>0)throw Unable();
        if(quiet && !primary.Quiet && !Quiet().IsMatch(primary.Label) || unseen &&
            (scene.People.Any(p=>p.Id!=scene.ViewpointId && (WorldRules.Watches(scene,p) || WorldRules.Listens(scene,p))) ||
            !primary.Quiet && !Quiet().IsMatch(primary.Label)))
            throw new InvalidOperationException(french?"Impossible de garantir la discrétion. Aucune action effectuée.":
                "I can’t establish that this can be done unnoticed. Neither action was taken.");
        var words=side.Split(' ',2,StringSplitOptions.RemoveEmptyEntries);
        string rest=words.Length==2 ? words[1] : "";
        var other=words[0].ToLowerInvariant() switch
        {
            "taking" or "picking"=>words[0].Equals("taking",StringComparison.OrdinalIgnoreCase) ? "take "+rest : "pick "+rest,
            "prenant" or "emportant" or "ramassant"=>"prendre "+rest,
            "looking"=>"look "+rest, "watching" or "inspecting"=>"inspect "+rest,
            "regardant" or "observant"=>"examiner "+rest, "listening"=>"listen "+rest, "écoutant"=>"écouter "+rest,
            _=>side
        };
        bool held=words[0].ToLowerInvariant() is "holding" or "carrying" or "tenant";
        if(held)other=(french?"prendre ":"take ")+rest;
        other=other.Trim();
        if(StoryEngine.NamesPreparedAction(book,state,other) || StoryEngine.MatchAction(allowed,other)!=null ||
            WorldLaws.NamesOperation(scene,other) || PhysicalItems.NamesUse(book,scene,other) ||
            ReadingConcepts.NamesStep(book,state,scene,other) || ReadingWorld.NamesInteraction(state,other))throw Unable();

        PersonalItem? acquired=null;
        CharacterMemory? memory=null;
        string detail="",secondary="";
        string? witness=null;
        if(IncidentalActions.ParsePickup(other) is { } pickup)
        {
            if(pickup.Container!=null || pickup.FromStorage)throw Unable();
            if(held)
            {
                if(!IncidentalActions.IsCarried(scene,state,pickup) ||
                    !state.PersonalItems.Any(i=>!i.Consumed && i.HolderId==scene.ViewpointId && i.Container==null &&
                        StoryEngine.MatchText(i.Name)==StoryEngine.MatchText(pickup.Name)))throw Unable();
                secondary=(french?"En main · ":"Carrying ")+pickup.Name;
            }
            else
            {
                if(!IncidentalActions.CanRetrieve(scene,state,pickup) || !IncidentalActions.CanAttempt(book,scene,state,pickup) ||
                    !WorldRules.CanSense(scene,scene.ViewpointId,"sight"))throw Unable();
                var take=IncidentalActions.PickUp(book,state,pickup).Action;
                if(take.Id!="retrieve-incidental-item" || take.ItemUpdate is not {Consumed:false} item)throw Unable();
                acquired=item;
                secondary=take.Label;
                var loaded=state with {PersonalItems=[..state.PersonalItems.Where(i=>i.Id!=item.Id),item]};
                if(!Embodiment.Eligible(scene,loaded,primary) ||
                    !StoryEngine.Available(book,loaded).Any(c=>c.Id==primary.Id))throw Unable();
                detail=take.Passage;
                witness=take.WitnessSummary;
            }
        }
        else
        {
            var observation=SceneObservation.TryObserve(book,guide,state,other,SceneContinuity.Passage(scene,state));
            if(observation is not { } found || found.Action.Id is not ("observe-surroundings" or "survey-scene") ||
                found.Action.Minutes!=0 || found.Action.Speech.Count!=0 || found.State.Studies.Count!=state.Studies.Count)throw Unable();
            detail=found.Action.Passage;
            secondary=found.Action.Label;
            memory=found.State.CharacterMemories.Skip(state.CharacterMemories.Count).FirstOrDefault(m=>
                m.CharacterId==scene.ViewpointId && m.Kind=="observed-detail");
        }
        var label=primary.Label+" · "+secondary;
        if(label.Length>600 || !PassageSafety.Allows(book,scene,state,label))throw Unable();
        var joint=new StoryAction
        {
            Id=primary.Id,Label=label,To=primary.To,Minutes=primary.Minutes,Quiet=primary.Quiet,Topic=primary.Topic,
            Aliases=[primary.Label,..primary.Aliases],Add=primary.Add,Remove=[..primary.EffectiveRemovals],VisitsFixtures=primary.VisitsFixtures,
            ArcChanges=primary.ArcChanges,SituationChanges=primary.SituationChanges,EmotionalEffect=primary.EmotionalEffect,
            Passage=detail.Length==0?primary.Passage:detail+"\n\n"+primary.Passage,
            Audible=primary.Audible,WitnessSummary=witness==null?primary.WitnessSummary:
                primary.WitnessSummary==null?witness:witness+" · "+primary.WitnessSummary,
            ItemUpdate=acquired,Concurrent=true
        };
        var next=StoryEngine.ApplyResolved(book,state,joint);
        if(memory!=null)next=next with {CharacterMemories=[..next.CharacterMemories,memory]};
        if(unseen && next.CharacterMemories.Skip(state.CharacterMemories.Count).Any(m=>m.CharacterId!=scene.ViewpointId &&
            m.SubjectId==scene.ViewpointId && m.Kind is "witnessed-action" or "heard-action"))throw Unable();
        return(joint,next);
    }
}
