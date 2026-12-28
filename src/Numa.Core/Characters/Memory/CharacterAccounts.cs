namespace Numa.Core;

public sealed record CharacterAccount(string SpeakerId, string Topic, string Text, string Basis)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Source { get; init; }
    internal CharacterMemory? Origin { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ValidForMinutes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? TruthFact { get; init; }
    // Runtime prompts carry the question only. Resolve its answer after commit.
    internal string? QuestionForm { get; init; }
    public List<string> HeardBy { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Language { get; init; }
}

public sealed record AccountRequirement(string CharacterId, string Topic, string Text)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? MinimumSources { get; init; }
}

internal static class CharacterAccounts
{
    internal static bool Matches(Reading state, AccountRequirement? required) => required is null ||
        KnowledgeHistory.Preferred(state, required.CharacterId, required.Topic) is { } known &&
            StatementMeaning.Equivalent(known.Item, required.Text, known.PaidDaysPerWeek) &&
            (required.MinimumSources is not int count ||
                EvidenceLineage.IndependentSources(state, required.CharacterId, required.Topic, required.Text) >= count);

    internal static Reading Record(Reading state, Scene scene, CharacterAccount account, int format=0,
        string? recipient=null, string? absent=null, string? interpretation=null,string? receivedDelivery=null)
    {
        var memories = new List<CharacterMemory>(state.CharacterMemories);
        var language = account.Language ?? CharacterDialogue.DefaultLanguage(scene,account.SpeakerId);
        if (account.QuestionForm is { } form)
        {
            var partner = scene.People.Single(p=>p.Id == account.HeardBy[0]);
            CharacterDialogue.Remember(scene,partner,state.Revision,memories,account.Text,language,false,false,state);
            return SocialDynamics.Ask(state with { CharacterMemories=memories },scene,partner.Id,account.Topic,form);
        }
        var addressed = new List<string>();
        // A scheduled report already passed through the acoustic and language
        // checks with its actual words. Its intended listener may have missed it.
        var target = recipient ?? account.HeardBy.FirstOrDefault();
        var delivery = recipient == null ? state.Turns.LastOrDefault()?.Speech?.Find(span =>
            span.CharacterId == account.SpeakerId)?.Delivery : receivedDelivery;
        var source = account.Origin is { } origin ? EvidenceLineage.SourceOf(origin) :
            account.Source == null ? "speaker/" + account.SpeakerId : "edition/" + account.Source;
        int? version = account.Origin?.EvidenceVersion;
        var path = account is { Basis:"reported",Origin:{ } prior } &&
            (format >= BookEdition.SocietyFormat || prior.RelayPath != null) ? SocialRelay.ForwardPath(prior) : null;
        if (version == null && format >= 21 && account.Basis != "cover" && path == null)
        {
            version = state.CharacterMemories.FindLast(m=>m.CharacterId==account.SpeakerId && m.Topic==account.Topic &&
                m.EvidenceSource==source && m.Revision<=state.Revision)?.EvidenceVersion ?? 0;
            if (account.Basis == "correction") version++;
        }
        var observed = account.Origin == null ? state.Minute : KnowledgeHistory.ObservedMinute(state, account.Origin);
        var expiry = account.Origin?.ValidUntil ??
            (account.ValidForMinutes is int delay ? (int?)Math.Min(int.MaxValue, (long)observed + delay) : null);
        var audience = account.Basis == "cover" ? account.HeardBy.Concat(scene.People
            .Where(p => WorldRules.Listens(scene, p)).Select(p => p.Id)) : account.HeardBy;
        foreach (var hearer in audience.Distinct(StringComparer.Ordinal).Where(id=>id!=account.SpeakerId).Append(account.SpeakerId))
        {
            var mine = hearer == account.SpeakerId;
            if (mine && account.Basis is "reported" or "cover") continue;
            if (!mine && (path != null && !SocialRelay.CanForward(account.Origin!,hearer) ||
                !CharacterReality.ActorPresent(scene,state,hearer) ||
                !WorldRules.CanSense(scene,hearer,"hearing") || !CharacterDialogue.Speaks(scene,account.SpeakerId,language) ||
                !CharacterDialogue.Understands(scene,hearer,language))) continue;
            bool witness = account.Basis switch
            {
                "cover" => !account.HeardBy.Contains(hearer),
                "reported" => target != hearer,
                _ => true
            };
            if (!mine && witness && recipient == null && !Attention.Full(scene,state,account.SpeakerId,hearer,language,account.Text,
                delivery,
                CharacterDialogue.MemoryName(scene,state,hearer,account.SpeakerId,Name(scene,account.SpeakerId)),
                state.Revision,memories,namedListener:true)) continue;
            if (!mine) addressed.Add(hearer);
            var kind = mine || account.Basis == "correction" ? "account-" + account.Basis :
                version > 0 ? "account-correction" : "account-heard";
            var received = target == hearer && interpretation != null ? interpretation : account.Text;
            memories.Add(new(hearer,account.SpeakerId,kind,
                received,scene.Id,state.Revision,CharacterDialogue.MemoryName(scene,state,hearer,account.SpeakerId,
                    Name(scene.Canonical,account.SpeakerId)))
            {
                Topic = account.Topic, ReportedBy = mine ? null : account.SpeakerId, Language = mine ? null : language,
                InCompany = !mine && KnowledgeHistory.InCompany(scene,state,hearer,account.SpeakerId,delivery,absent),
                EvidenceSource = source, EvidenceVersion=version, ObservedAt = observed, ReceivedAt = mine ? null : state.Minute, ValidUntil = expiry,
                RelayPath = path,
                LocationBound = account.Origin?.LocationBound ?? false,
                PaidDaysPerWeek = account.Origin?.PaidDaysPerWeek ?? scene.World?.Social?.PayPeriod?.PaidDaysPerWeek,
                AddressedTo = mine && addressed.Count > 0 ? addressed.ToArray() : null
            });
        }
        if ((version != null || path != null) && addressed.Count > 0)
        {
            var receipts=addressed.Where(id=>account.Basis != "reported" || id == target)
                .Select(id=>new SocialChange(state.Revision,scene.Id,account.Topic,account.SpeakerId,id,"reported-to")
                    { Minute=state.Minute, EvidenceSource=source, EvidenceVersion=version });
            state=state with { SocialHistory=[..state.SocialHistory,..receipts] };
        }
        // A report has a named recipient followed by possible eavesdroppers.
        // Only the intended listener belongs in the speaker's estimate.
        if (account.Basis == "reported" && target is { } partnerId && addressed.Contains(partnerId))
        {
            var heard = new MentalEstimate(partnerId, account.Topic, account.Text) { Aspect="heard" };
            state = state with { SocialHistory=[..state.SocialHistory,SocialDynamics.Infer(scene,state,account.SpeakerId,heard)] };
        }
        return state with { CharacterMemories = memories };
    }

    // Legacy observations and reports could put an internal rule ID in the
    // display field. Keep those usable for story logic without naming the cause.
    internal static bool PublicTopic(BookEdition book, CharacterMemory memory) =>
        !string.IsNullOrWhiteSpace(memory.Topic) &&
        (memory.EventId != null || !book.EventsById.TryGetValue(memory.Topic,out var rule) || rule.Topic != null);

    internal static bool Reportable(BookEdition book, Reading state, CharacterMemory memory) =>
        memory.Revision <= state.Revision && !memory.Confidential && memory.Change == null && PublicTopic(book,memory) &&
        !CorrectionHistory.Superseded(state,memory) &&
        (CharacterRecall.IsAccount(memory) || memory.Kind == "event-observation") &&
        ReadingConcepts.Remembered(state,memory);

    internal static IEnumerable<CharacterMemory> Recent(BookEdition book, Reading state, string viewer) =>
        state.CharacterMemories.AsEnumerable().Reverse()
            .Where(m=>m.CharacterId == viewer && Reportable(book,state,m))
            .DistinctBy(m=>m.Topic).Take(16);

    internal static string Report(BookEdition book, CharacterMemory memory) =>
        memory.ReportedBy is null ? memory.Item :
        (StoryEnvironment.French(book) ? "On m’a dit ceci. " : "I was told this. ") + memory.Item;

    internal static IEnumerable<StoryAction> Reports(BookEdition book, Scene scene, Reading state)
    {
        if (scene.People.Count == 0) yield break;
        var exchange = CharacterDialogue.Partners(scene).Take(8).ToArray();
        if (exchange.Length == 0) yield break;
        var viewer = scene.ViewpointId;
        var relevant = Recent(book,state,viewer).ToArray();
        var preferred = relevant.Select(m => KnowledgeHistory.Preferred(state,viewer,m.Topic!))
            .OfType<CharacterMemory>().Where(m => Reportable(book,state,m)).ToArray();
        var french = StoryEnvironment.French(book);
        foreach (var other in exchange)
        {
            if (CharacterReality.Masked(scene,state,other.Id) ||
                !CharacterDialogue.TryLanguage(scene,viewer,other.Id,out var language)) continue;
            if (CharacterDialogue.CanConvey(scene,other.Id,viewer))
                foreach (var question in SocialDynamics.Questions(book,scene,state,other,language,relevant))
                    yield return question;
            foreach (var account in preferred)
            {
                if (!KnowledgeHistory.Current(state, account) || account.ReportedBy == other.Id ||
                    book.FormatVersion >= BookEdition.SocietyFormat && !SocialRelay.CanForward(account,other.Id) ||
                    account.AddressedTo?.Contains(other.Id) == true) continue;
                var delivered = state.SocialHistory.FindLast(s=>s.ActorId == viewer && s.SubjectId == other.Id &&
                    s.Estimate is { Aspect:"heard",AboutId:null } heard && heard.Topic == account.Topic);
                if (delivered != null && delivered.Revision >= account.Revision &&
                    StatementMeaning.Equivalent(delivered.Estimate!.Text, account.Item, account.PaidDaysPerWeek))
                    continue;
                var correction=CorrectionHistory.RecipientsToUpdate(state,viewer,account).Contains(other.Id);
                var report = correction ? (french ? "Rectification. " : "Correction. ") + account.Item : Report(book,account);
                var label = french ? $"Parler à {other.Name} de {account.Topic}" : $"Tell {other.Name} about {account.Topic}";
                if (correction) label=french ? $"Rectifier {account.Topic} auprès de {other.Name}" :
                    $"Correct the report to {other.Name} about {account.Topic}";
                if (!PassageSafety.Allows(book,scene,state,report) || !PassageSafety.Allows(book,scene,state,label) ||
                    StoryEngine.NamesPreparedAction(book,state,label)) continue;
                var line = $"“{report}”";
                yield return new StoryAction
                {
                    Id = $"report-{other.Id}-tell-{account.Revision}-{account.Topic}", Label = label,
                    Aliases = correction ? [$"Correct {other.Name} about {account.Topic}",$"Tell {other.Name} about {account.Topic}",
                        $"Pass the correction to {other.Name}"] : french ? [$"Tell {other.Name} about {account.Topic}"] : [],
                    Passage = line, Speech = [new(0,line.Length,viewer)], CharacterReaction = true,
                    Account = new(viewer,account.Topic!,account.Item,"reported")
                    {
                        Language = language, Origin = account,
                        HeardBy = [other.Id, ..scene.People.Where(p => WorldRules.Listens(scene,p) && p.Id != other.Id && p.Id != viewer &&
                            CharacterDialogue.Understands(scene,p.Id,language)).Select(p => p.Id)]
                    }
                };
            }
        }
    }

    private static string? Name(Scene scene, string id) =>
        id == scene.ViewpointId ? scene.ViewpointName : scene.People.Find(p => p.Id == id)?.Name;
}
