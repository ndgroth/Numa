namespace Numa.Core;

internal static class EvidenceDialogue
{
    private static string? Challenge(string words) => words.Length is 0 or > 160 || words.Any(char.IsControl)
        ? null : StoryEngine.NormalizeWords(words) switch
        {
            "how do you know" or "how do you know that" or "how can you be sure" or
                "what makes you say that" or "why should i believe you" or
                "comment le savez vous" or "comment le sais tu" => "basis",
            "who told you" or "who told you that" or "who said so" or "who is your source" or
                "qui vous l a dit" or "qui te l a dit" => "source",
            "did you see it yourself" or "did you see that yourself" or "were you there" or
                "vous l avez vu" or "l avez vous vu vous même" => "witness",
            "didn t you say something different yesterday" or "did you say something different yesterday" or
                "hier vous avez dit autre chose" => "yesterday",
            "didn t you say something different" or "but you said otherwise" or
                "why did you change your story" or "vous avez dit autre chose" => "earlier",
            _ => null
        };

    // Resolve the addressee from what the player heard. Private memories of
    // who knows the answer are consulted only after committing the question.
    private static IEnumerable<CharacterMemory> Testimony(Reading state,string viewer) =>
        state.CharacterMemories.AsEnumerable().Reverse().Where(m => m.CharacterId == viewer &&
            m.Revision <= state.Revision && m.ReportedBy != null && m.Topic != null &&
            m.Kind is "account-heard" or "account-correction" && !m.Item.EndsWith('?') &&
            KnowledgeHistory.LearnedMinute(state,m) <= state.Minute && ReadingConcepts.Remembered(state,m));

    internal static (string Target, string Words, string? Mode)? Target(Scene scene, Reading state, string request)
    {
        if (Challenge(request) == null) return null;
        var claims = Testimony(state,scene.ViewpointId).Where(m => m.SceneId == scene.Id);
        if (claims.FirstOrDefault() is not { } latest) return null;
        var speakers = claims.TakeWhile(m => m.Revision == latest.Revision).Select(m => m.ReportedBy!).ToHashSet();
        var contacts = CharacterDialogue.Partners(scene).Where(p => speakers.Contains(p.Id) &&
            !CharacterReality.Masked(scene,state,p.Id) && CharacterReality.ActorPresent(scene,state,p.Id)).Take(4).ToArray();
        if (contacts.Length > 1)
            throw new ClarificationNeeded(contacts.Select(p => $"Ask {p.Name}, “{request}”").ToArray());
        return contacts is [var listener] ? (listener.Id,request,null) : null;
    }

    internal static Reading? Answer(BookEdition book, Scene scene, Reading state, string speaker, string words)
    {
        if (Challenge(words) is not { } form || CharacterReality.Masked(scene,state,speaker) ||
            !CharacterDialogue.CanReply(scene,state,speaker,out var language) ||
            scene.People.Find(p => p.Id == speaker) is not { } partner ||
            !state.CharacterMemories.Exists(m => m.Revision == state.Revision && m.Kind == "heard-from" &&
                m.CharacterId == speaker && m.SubjectId == scene.ViewpointId && m.Item == words)) return null;
        var account = Testimony(state,scene.ViewpointId).FirstOrDefault(m => m.ReportedBy == speaker);
        if (account == null || !CharacterAccounts.PublicTopic(book,account)) return null;
        var (reply,outcome) = Explain(book,scene,state,account,speaker,form);
        if (!CommunicationProfile.ValidSignal(reply) || !PassageSafety.Allows(book,scene,state,reply)) return null;
        var memories = new List<CharacterMemory>(state.CharacterMemories);
        CharacterDialogue.Remember(scene,partner,state.Revision,memories,reply,language,false,true,state);
        string line = $"“{reply}”";
        var question = new SocialChange(state.Revision,scene.Id,account.Topic!,scene.ViewpointId,speaker,"challenge")
            { Minute = state.Minute, Detail = form, Response = outcome };
        var transcript = new SocialChange(state.Revision,scene.Id,account.Topic!,speaker,scene.ViewpointId,"exchange")
            { Minute = state.Minute, Detail = line, Response = "report", Speech = [new(0,line.Length,speaker)] };
        return state with { CharacterMemories=memories, SocialHistory=[..state.SocialHistory,question,transcript] };
    }

    private static (string Words,string Status) Explain(BookEdition book,Scene scene,Reading state,
        CharacterMemory account,string speaker,string form)
    {
        bool french = StoryEnvironment.French(book);
        string Say(string en,string fr) => french ? fr : en;
        string viewer = scene.ViewpointId;
        var audience = state.SocialHistory.FindLast(s => s.Revision <= account.Revision && s.ActorId == speaker &&
            s.SubjectId == viewer && s.Key == account.Topic && s.Kind == "asserted");
        var relation = SocialDynamics.Attitude(state,speaker,viewer);
        if (audience?.Claim?.Cover == true || relation.Suspicion - relation.Trust >= 3)
            return (Say("I’m not discussing that.","Je ne veux pas en parler."),"refused");

        // A disagreement must have been heard by this listener. Never quote
        // an earlier confidence to someone else or infer yesterday's conversation.
        if (form is "yesterday" or "earlier")
        {
            int day = book.Calendar?.MinutesPerDay ?? 1440;
            var prior = Testimony(state,viewer).FirstOrDefault(m => m.ReportedBy == speaker && m.Topic == account.Topic &&
                m.Revision < account.Revision && StatementMeaning.Disagree(m,account) &&
                (form != "yesterday" || KnowledgeHistory.LearnedMinute(state,m) / day == state.Minute / day - 1));
            if (prior == null)
                return (Say("Which words do you mean?","De quels mots parlez-vous ?"),"uncertain");
            if (account.Kind == "account-correction")
                return (Say("I did. I corrected that.","Oui. J’ai rectifié ce que j’avais dit."),"corrected");
            if (KnowledgeHistory.ObservedMinute(state,prior) < KnowledgeHistory.ObservedMinute(state,account))
                return (Say("I did. That was earlier.","Oui. C’était avant."),"defended");
            return (Say("I did. I can’t explain the difference.","Oui. Je ne peux pas expliquer la différence."),"disputed");
        }

        // Link to the supporting observation at the time of the statement.
        // Later discoveries and private annotations cannot explain old speech.
        var support = state.CharacterMemories.FindLast(m => m.CharacterId == speaker && m.Topic == account.Topic &&
            m.Revision <= account.Revision && KnowledgeHistory.LearnedMinute(state,m) <= KnowledgeHistory.LearnedMinute(state,account) &&
            CharacterAccounts.Reportable(book,state,m) && EvidenceLineage.SourceOf(m) == EvidenceLineage.SourceOf(account) &&
            StatementMeaning.Equivalent(m.Item,account.Item,StatementMeaning.SharedDays(m.PaidDaysPerWeek,account.PaidDaysPerWeek)));
        if (support == null)
            return (Say("I can’t say for certain.","Je ne peux pas le confirmer."),"uncertain");
        // A shared check can expose a mistake. Merely changing the speaker's
        // private knowledge must not identify an unseen check or its contents.
        if (!KnowledgeHistory.Direct(support) &&
            KnowledgeHistory.Preferred(state,speaker,account.Topic!) is { } revised &&
            KnowledgeHistory.Direct(revised) && revised.Revision > account.Revision &&
            StatementMeaning.Disagree(revised,account) &&
            KnowledgeHistory.Preferred(state,viewer,account.Topic!) is { } shared &&
            KnowledgeHistory.Direct(shared) && shared.Revision == revised.Revision &&
            shared.SceneId == revised.SceneId && shared.Item == revised.Item)
            return (Say("I was wrong. I’ve checked since.","J’avais tort. J’ai vérifié depuis."),"corrected");
        if (support.ReportedBy is { } source)
        {
            if (form == "source")
            {
                // A public attribution requires a shared, identified source.
                // A shared backend origin by itself is never permission to name a person.
                var name = Testimony(state,viewer).FirstOrDefault(m => m.ReportedBy == source &&
                    m.Revision == support.Revision && m.Topic == support.Topic && m.Item == support.Item)?.SubjectName;
                if (!string.IsNullOrWhiteSpace(name) && name == support.SubjectName &&
                    !CharacterReality.Masked(scene,state,source) && PassageSafety.Allows(book,scene,state,name))
                    return (Say($"{name} told me.",$"C’est {name} qui me l’a dit."),"answered");
                return (Say("I won’t give a name.","Je ne donnerai pas de nom."),"refused");
            }
            if (support.EvidenceSource?.StartsWith("message/",StringComparison.Ordinal) == true)
                return (Say("I got it in a message.","Je l’ai appris par message."),"answered");
            return (Say("I heard it from someone else.","On me l’a raconté."),"answered");
        }
        if (support.EvidenceSource?.StartsWith("document/",StringComparison.Ordinal) == true)
            return (Say("I read it in the document.","Je l’ai lu dans le document."),"answered");
        if (support.Kind is "account-inferred" or "account-mistaken")
            return (Say("That was my inference.","C’est ce que j’en ai déduit."),"answered");
        return (Say("I observed it myself.","Je l’ai constaté moi-même."),"answered");
    }
}
