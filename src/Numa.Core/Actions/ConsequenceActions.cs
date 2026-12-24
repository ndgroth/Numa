namespace Numa.Core;

// Second decisions earned by a real observation or a change to this
// reading. A proposed response has no effect until the reader chooses it.
internal static class ConsequenceActions
{
    internal static void Append(BookEdition book,Scene scene,Reading state,List<StoryAction> allowed)
    {
        if(!ReaderIntentions.Available(scene,state) || ReaderIntentions.Freedom(state)==NarrativeFreedom.Faithful ||
            state.Revision==0 || state.Minute==int.MaxValue || allowed.Count==0)return;
        void Offer(StoryAction? option) => TryOffer(book, scene, state, allowed, option);
        ReaderIntentions.OfferReflections(book,scene,state,allowed);
        Offer(ContextualReasoning.Prepare(book, scene, state));
        if(state.Environment is {} condition)
        {
            Offer(WaitForConditions(book,scene,state,condition));
            if(condition.Kind is "rain" or "storm" or "snow" && StoryEnvironment.Exposed(scene.Location))
                Offer(IncidentalActions.StowHeld(book,scene,state));
        }
        if(book.Inspections.Count!=0 && state.Facts.Count!=0)
            Offer(PrepareReport(book,scene,state));
    }

    // All derived options obey the same collision, disclosure and physical
    // checks. An unavailable authored method still reserves its command.
    internal static bool TryOffer(BookEdition book, Scene scene, Reading state,
        List<StoryAction> allowed, StoryAction? option, string? earlierExcerpt = null)
    {
        if(option==null || option.Label.Length>160 || option.Passage.Length>600 ||
            allowed.Any(a=>a.Id==option.Id || ReaderIntentions.EquivalentCommands(a.Label,option.Label) ||
                a.Aliases.Any(s=>ReaderIntentions.EquivalentCommands(s,option.Label))) ||
            StoryEngine.NamesPreparedAction(book,state,option.Id) ||
            StoryEngine.NamesPreparedAction(book,state,option.Label) || WorldLaws.NamesOperation(scene,option.Label) ||
            option.SourceUse?.Discovered != true && PhysicalItems.NamesUse(book,scene,option.Label) ||
            ReadingWorld.NamesInteraction(state,option.Label) ||
            !option.IsConcept && ReadingConcepts.NamesStep(book,state,scene,option.Label) ||
            !WorldRules.Eligible(book,scene,state,option) || !SocialDynamics.Eligible(scene,state,option) ||
            !CharacterReality.Eligible(scene,state,option) || !Embodiment.Eligible(scene,state,option) ||
            ReadingConcepts.Denied(scene,state,option) || !PassageSafety.Allows(book,scene,state,option.Label) ||
            !PassageSafety.Allows(book,scene,state,option.Passage,approvedOutcome:earlierExcerpt))return false;
        allowed.Add(option);
        return true;
    }

    internal static string MonitorId(EnvironmentCondition condition)=>$"monitor-{condition.Kind}";

    private static StoryAction? WaitForConditions(BookEdition book,Scene scene,Reading state,EnvironmentCondition condition)
    {
        // Waiting is optional. It cannot clear a reader-directed condition,
        // bypass a blocked route or make an imperceptible signal perceptible.
        bool fr=StoryEnvironment.French(book);
        (string Sense,string Name,string FrenchName,string Label,string FrenchLabel) cue=(condition.Kind,condition.Ambient) switch
        {
            ("rain" or "storm","rain")=>("hearing","rain","la pluie","Listen for a break in the rain","Guetter une accalmie dans la pluie"),
            ("wind","wind")=>("hearing","wind","le vent","Listen for a lull in the wind","Guetter une accalmie dans le vent"),
            ("fog",_)=>("sight","fog","le brouillard","Watch for a gap in the fog","Guetter une trouée dans le brouillard"),
            ("snow",_)=>("sight","snow","la neige","Watch for a break in the snow","Guetter une accalmie dans la neige"),
            _=>default
        };
        if(cue.Sense==null || !WorldRules.CanSense(scene,scene.ViewpointId,cue.Sense) ||
            cue.Sense=="sight" && !StoryEnvironment.Exposed(scene.Location))return null;
        // The active condition supersedes the earlier background track.
        // An audio preference is independent of the viewpoint's senses.
        var id=MonitorId(condition);
        if(state.Turns.AsEnumerable().Reverse().TakeWhile(t=>t.Revision>=condition.Revision && t.SceneId==scene.Id)
            .Any(t=>t.ActionId==id && t.FromSceneId==scene.Id))return null;
        var duration=StoryTime.WaitDuration(book,scene,state,5);
        bool past=StoryEnvironment.Past(book,scene);
        string elapsed=fr ? duration==1 ? "Une minute passe." : $"{duration} minutes passent." :
            past ? duration==1 ? "One minute passed." : $"{duration} minutes passed." :
            duration==1 ? "One minute passes." : $"{duration} minutes pass.";
        var report=fr ? $"Pendant la pause, {cue.FrenchName} a persisté." : $"The {cue.Name} persisted through the pause.";
        var detail=fr ? $"Pendant cette pause, {cue.FrenchName} persiste." :
            past ? report : $"The {cue.Name} persists through the pause.";
        var topic=fr ? $"les conditions pendant la pause ({scene.Location})" :
            $"the conditions during the pause ({scene.Location})";
        if(topic.Length>100 || !PassageSafety.Allows(book,scene,state,topic))return null;
        return new()
        {
            Id=id,FollowUp=FollowUpKind.Monitor,Label=(fr?cue.FrenchLabel:cue.Label)+$" ({duration} min)",Minutes=duration,Quiet=true,
            IsReaderControl=true,Passage=elapsed+" "+detail,
            Account=new(scene.ViewpointId,topic,report,"observed")
        };
    }

    // Only public inspections actually made by this character may become
    // conversational evidence. A chapter visit or a private fact is insufficient.
    private static StoryAction? PrepareReport(BookEdition book,Scene scene,Reading state)
    {
        foreach(var turn in state.Turns.TakeLast(128).Reverse())
        {
            if(!book.Inspections.TryGetValue(turn.ActionId,out var inspection) ||
                turn.FromSceneId==scene.Id || inspection.From>scene.Chapter || book.FindScene(turn.FromSceneId) is not {Interventions.Count:0} site ||
                site.ViewpointId!=scene.ViewpointId || turn.Passage!=inspection.Detail || !state.Facts.Contains(inspection.Fact) ||
                inspection.Topic is not {Length:>0 and <=72} topic || inspection.Detail is not {Length:>0 and <=280} detail ||
                topic.Any(char.IsControl) || detail.Any(char.IsControl) || detail.IndexOfAny(['"','“','”','«','»'])>=0 ||
                state.CharacterMemories.Any(m=>m.CharacterId==scene.ViewpointId && m.Topic==topic) ||
                !PassageSafety.Allows(book,scene,state,detail) || !PassageSafety.Allows(book,scene,state,topic))continue;
            var fr=StoryEnvironment.French(book);
            var statement=fr ? "Observation antérieure · "+detail : "Earlier observation · "+detail;
            return new()
            {
                Id="revisit-"+turn.ActionId,FollowUp=FollowUpKind.Recall,
                Label=fr ? $"Préparer un récit sur {topic}" : $"Prepare to describe {topic}",
                Passage=statement,Minutes=StoryTime.WaitDuration(book,scene,state,1),Quiet=true,IsReaderControl=true,
                Account=new(scene.ViewpointId,topic,detail,"observed")
            };
        }
        return null;
    }
}
