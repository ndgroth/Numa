using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static class CharacterIntelligenceChecks
{
    private const string Question = "What did you see?";
    private const string Private = "PRIVATE source reasoning";
    private const string Token = "linnet permit";

    internal static async Task RunAsync()
    {
        await ConversationAsync();
        await WithholdingAsync();
        Estimates();
        Initiative();
        await ImportAsync();
        Console.WriteLine("Passed observer-specific estimates, hidden aims, adaptive questions, withdrawal, recall and approved import.");
    }

    private static BookEdition Edition(ResponsePolicy? policy = null, bool company = false, int version = BookEdition.SimulationFormat,
        bool scripted = false, bool boundary = false)
    {
        static ScenePerson Participant(string id, string name) => new()
        {
            Id=id, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=true, SubjectName="Rae"
        };
        return new()
        {
            FormatVersion=version, Id="cold-water", Title="Cold water", Author="Writer", Edition="1.0", Cover="cover.jpg",
            Description="A question at the river.",
            StartScene="bank", NarrativeStyle=new() { Tense="Present", Perspective="Third", Tone="Direct" }, IncidentalPolicy=new(),
            Situations=company ? [new("water","rae",Token) { InitialValue=1, KnownTo=["rae","cal","lou"] }] : [],
            Scenes=[
                new()
                {
                    Id="bank", Location="The river", Title="Riverbank", ViewpointId="rae", ViewpointName="Rae",
                    Passage="Rae stood by Cal." + (company ? " Lou was standing beside them." : ""),
                    ResponsePolicies=policy == null ? null : [policy],
                    People=company ? [Participant("cal","Cal"),Participant("lou","Lou")] : [Participant("cal","Cal")],
                    Actions=[new() { Id="continue", Label="Find the mill", Passage="The mill came into view.", To="mill" }],
                    World=scripted || boundary ? new()
                    {
                        Social=scripted ? new() { Conversations=[new("local",Token,[new("cal","rae","say","The permit expired last week.")])
                            { WhenAddressed=true }] } : null,
                        Reality=boundary ? new() { Dispositions=[new("oath","cal","boundary","Cal considers it.",Private)
                            { Initial=2 }] } : null
                    } : null
                },
                new()
                {
                    Id="mill", Location="The mill", Title="The mill", ViewpointId="rae", ViewpointName="Rae",
                    Passage="The mill stood still.", Ending=true
                }
            ]
        };
    }

    private static StoryAction Opening(BookEdition book, Reading state) =>
        StoryEngine.Available(book,state).Single(a => a.Interaction?.Target == "cal");

    private static Reading Ask(BookEdition book, Reading state, string words = Question) =>
        CharacterDialogue.Speak(book,state,"cal",words,null).State;

    private static SocialChange? Last(Reading state) => SocialDynamics.Transcript(state);

    private static Reading Reload(Reading state) =>
        JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(state))!;

    private static async Task ConversationAsync()
    {
        var probe=Edition(new("cal","rae","probe"));
        var kind=Edition(new("cal","rae","support"));
        var origin=StoryEngine.Start(probe);
        var other=StoryEngine.Start(kind);
        var a=Opening(probe,origin);
        var b=Opening(kind,other);
        Check.That(a.Label == b.Label && a.Passage == b.Passage, "a hidden goal cannot steer the initiating menu");
        var selected=StoryEngine.Apply(probe,origin,a.Id);
        var typed=Ask(probe,origin,a.Interaction!.Words);
        Check.That(Last(typed) is { DeliberateReply:true, Response:"clarifying" } && Last(selected)!.Detail==Last(typed)!.Detail &&
            Last(StoryEngine.Apply(kind,other,b.Id))?.Response=="inviting" &&
            selected.Facts.SequenceEqual(origin.Facts) && selected.SituationHistory.SequenceEqual(origin.SituationHistory),
            "goals alter only the response after an eligible utterance, equally from either entry");
        var published=new PublishedBook(probe,new(),"river",new Dictionary<string,string>());
        var opened=ReaderTurn.Open(published,origin,MenuComposer.Local(published,origin));
        var direct=await ReaderActions.SpeakAsync(published,opened,"cal",Question,() =>
            throw new InvalidOperationException("Private intent cannot be overridden by a provider."));
        Check.That(Last(direct.State)?.DeliberateReply==true && !Last(direct.State)!.Detail!.Contains(Private),
            "the normal reader retains the private decision locally");
        Check.Throws<InvalidOperationException>(()=>CharacterDialogue.WithReply(probe,direct,"cal","Yes."),
            "a resolved decision is final");

        var ordinary=Edition();
        var start=StoryEngine.Start(ordinary);
        var first=Ask(ordinary,start);
        var second=Ask(ordinary,Reload(first));
        var third=Ask(ordinary,Reload(second));
        var fourth=Ask(ordinary,Reload(third));
        Check.That(Last(first)==null && Last(second)?.Response=="clarifying" && Last(third)?.Response=="refused" &&
            Last(fourth) is { Response:"silent", Speech:null } && !fourth.CharacterMemories.Any(m=>m.Revision==4 && m.CharacterId=="cal" && m.Kind=="said-to") &&
            CharacterDeliberation.Withdrawn(ordinary,Reload(fourth),"cal","rae") &&
            !CharacterDeliberation.Withdrawn(ordinary,fourth with { Minute=fourth.Minute+1440 },"cal","rae") &&
            Last(Ask(ordinary,first,"What is the orchard called?"))==null && start.CharacterMemories.Count==0,
            "repeated pressure has a threshold, a different line and a skipped attempt have independent histories");
        var cooled=Ask(ordinary,first with { Minute=first.Minute+1440 });
        var diluted=Ask(ordinary,first with { Minute=first.Minute+8*1440 });
        var salient=Ask(ordinary,first with { Minute=first.Minute+1440,
            CharacterMemories=[..first.CharacterMemories,
                new("cal","rae","emotional-encounter",Private,first.SceneId,first.Revision){ Emotion="fear" }] });
        Check.That(Last(cooled)?.Detail?.Contains("jog my memory")==true && Last(diluted)==null &&
            Last(salient)?.Detail==Last(second)?.Detail && first.CharacterMemories.Single(m=>m.CharacterId=="cal").Item == Question,
            "familiarity fades earlier than emotional recall without rewriting the event");
        var previous=Edition(version:28);
        Check.That(Last(Ask(previous,Ask(previous,StoryEngine.Start(previous))))==null &&
            Last(Ask(probe,origin with { Directives=[new(0,"rae","freedom","faithful")] }))==null,
            "legacy editions and faithful mode retain their own responses");
        var scripted=Edition(new("cal","rae","distance"),scripted:true);
        Check.That(Last(Ask(scripted,StoryEngine.Start(scripted),$"May I see the {Token}?"))?.Detail?.Contains("expired last week")==true,
            "authored dialogue overrides an optional tendency");
        var firm=Edition(new("cal","rae","support"),boundary:true);
        Check.That(Last(Ask(firm,StoryEngine.Start(firm))) is { Response:"silent" },
            "an established boundary outranks an encouraging intent");
        foreach (var invalid in new[]{Edition(new("cal","rae","probe"),version:28),Edition(new("cal","cal","probe")),
            Edition(new("cal","rae","untrusted")),Edition(new("nobody","rae","probe")),
            Edition(new("cal","rae","probe"){PressureLimit=0})})
            Check.Throws<BookValidationException>(()=>invalid.Validate(),"validate response policies once on load");
    }

    private static async Task WithholdingAsync()
    {
        const string secret = "the east annex";
        const string question = "What can you tell me about the linnet permit?";
        static StoryAction Go(string id,string label,string to) =>
            new() { Id=id, Label=label, To=to, Passage="The river ran quietly." };
        static Scene Encounter(string id,int chapter,string text,string peer,string name,string? kind,List<StoryAction> actions) =>
            new()
            {
                Id=id, Chapter=chapter, Location="The river", Title="At the bend", Passage=text,
                ViewpointId=peer=="cal" ? "rae" : "cal", ViewpointName=peer=="cal" ? "Rae" : "Cal",
                People=[new() { Id=peer, Name=name, CanConverse=true, HearsSpeech=true, ObservesActions=true }],
                Perspectives=kind == null ? [] : [new(Token,kind,text,peer)], Actions=actions
            };
        var book = new BookEdition
        {
            FormatVersion=BookEdition.PerspectiveFormat, Id="river-bend", Title="River bend", Author="Writer",
            Edition="1.0", Cover="cover.jpg", Description="Two encounters by the river.", StartScene="path",
            NarrativeStyle=new() { Tense="Present", Perspective="Third", Tone="Direct" }, IncidentalPolicy=new(),
            Characters=[new() { Id="cal", Name="Cal" }, new() { Id="rae", Name="Rae" }, new() { Id="lou", Name="Lou" }],
            Scenes=[
                Encounter("path",1,"Cal reached the path beside Rae.","rae","Rae",null,
                    [Go("wait","Wait beside Rae","pool"),Go("walk","Visit Lou","bridge")]),
                Encounter("pool",2,$"Cal kept the linnet permit for {secret} hidden from Rae.","rae","Rae","withholds",
                    [Go("leave","Walk to the bend","bend"),Go("open","Open the envelope","envelope")]),
                Encounter("bridge",2,$"Cal kept the linnet permit for {secret} hidden from Lou.","lou","Lou","withholds",
                    [Go("return","Return to the bend","bend")]),
                Encounter("envelope",3,"Cal told Rae about the linnet permit.","rae","Rae","tells",
                    [Go("join","Join the others","bend")]),
                Encounter("bend",4,"Cal stood beside Rae.","rae","Rae",null,
                    [Go("switch-role-rae","Follow Rae","bank")]),
                Encounter("bank",4,"Rae looked at Cal.","cal","Cal",null,[Go("end","Leave the bank","mill")]),
                new() { Id="mill", Chapter=5, Title="Mill", Location="The mill", ViewpointId="rae", ViewpointName="Rae",
                    Passage="The mill stood still.", Ending=true }
            ]
        };
        var published = new PublishedBook(book,new(),"bend",new Dictionary<string,string>());
        var opening = PreviewNavigation.Open(published,StoryEngine.Start(book));
        async Task<SavedRun> AsRae(params string[] path)
        {
            var run = opening;
            foreach (var action in path)
                run = await PreviewNavigation.AdvanceAsync(published,run,action,null,() => null);
            var follow = SourceReading.SectionViewpoints(book,published.Scene(run.State.SceneId)).Single();
            return await PreviewNavigation.AdvanceAsync(published,run,follow.Action.Id,null,() => null);
        }

        var hidden = await AsRae("wait","leave");
        var heard = Reload(hidden.State);
        var direct = await ReaderActions.SpeakAsync(published,hidden with { State=heard },"cal",question,
            () => throw new InvalidOperationException("The private decision should be resolved locally."));
        Check.That(Last(direct.State) is { ActorId:"cal", DeliberateReply:true, Response:"deferred" } &&
            !JsonSerializer.Serialize(direct.State).Contains(secret,StringComparison.Ordinal) &&
            PerspectiveTimeline.For(published,hidden).Count == 0,
            "Cal can defer a question after switching to Rae without disclosing his earlier private evidence");
        var unseen = heard with { Turns=heard.Turns.Select(t => t with { ObservedPerspectives=0 }).ToList() };
        Check.That(Last(Ask(book,unseen,question)) == null && Last(Ask(book,heard,"What about the mill?")) == null &&
            Last(Ask(book,(await AsRae("walk","return")).State,question)) == null &&
            Last(Ask(book,(await AsRae("wait","open","join")).State,question)) == null,
            "a confirmed, still-current omission must match the subject and the person asking");
    }

    private static void Estimates()
    {
        var book=Edition();
        var start=StoryEngine.Start(book);
        var words=$"Why the {Token}?";
        var guess=new MentalEstimate("rae",Token,Private){Aspect="belief",AboutId="cal"};
        var aware=new SocialChange(0,"bank",Token,"cal","rae","estimate"){Estimate=guess, Minute=start.Minute};
        var own=start with { SocialHistory=[aware] };
        var answer=Ask(book,own,words);
        Check.That(Last(answer)?.Detail?.Contains("already know")==true && !Last(answer)!.Detail!.Contains(Private) &&
            answer.CharacterMemories.All(m=>!m.Item.Contains(Private)) && answer.Facts.SequenceEqual(start.Facts) &&
            Last(Ask(book,start with { SocialHistory=[aware with { ActorId="lou" }] },words))==null &&
            Last(Ask(book,start with { SocialHistory=[aware with { Minute=start.Minute+100 }] },words))==null &&
            Last(Ask(book,own,Question))==null, "a second-order estimate stays personal, time-bounded and topic specific");
        var notRecognized=own with { ExperienceHistory=[new(0,start.Minute,"bank","cal","mistake","identity","uncertain","a visitor")
            { SubjectId="rae" }] };
        Check.That(Last(Ask(book,notRecognized,words))==null,"an uncertain identity cannot reactivate a named history");
        var informed=start with { CharacterMemories=[new("rae","rae","account-observed","The fee is six.",
            start.SceneId,0) { Topic=Token }] };
        var option=StoryEngine.Available(book,informed).Single(a=>a.Account?.QuestionForm!=null);
        var asked=Reload(StoryEngine.Apply(book,informed,option.Id));
        var receipt=asked.SocialHistory.Single(c=>c.QuestionEstimateUntil!=null);
        Check.That(receipt.ActorId=="cal" && receipt.Estimate is { SubjectId:"rae", AboutId:"cal", Aspect:"suspicion" } hunch &&
            SocialDynamics.Expects(asked,"cal",hunch) && !SocialDynamics.Expects(asked,"rae",hunch) &&
            !SocialDynamics.Expects(asked with { Minute=asked.Minute+1440 },"cal",hunch) &&
            !asked.CharacterMemories.Any(m=>m.CharacterId=="cal" && m.Item=="The fee is six.") &&
            Last(Ask(book,asked,words))?.Detail?.Contains("already know")==true,
            "an actual question can seed a temporary second-order suspicion, never the reader’s private answer");
    }

    private static void Initiative()
    {
        var group=Edition(new("lou","cal","probe"),company:true);
        var start=StoryEngine.Start(group);
        var listen=StoryEngine.Available(group,start).Single(a=>a.Listening != null);
        var heard=StoryEngine.Apply(group,start,listen.Id);
        var privateGroup=Edition(new("lou","cal","protect"),company:true);
        var shielded=StoryEngine.Start(privateGroup);
        var other=StoryEngine.Available(privateGroup,shielded).Single(a=>a.Listening!=null);
        Check.That(listen.Label==other.Label && Last(heard)?.Speech?.First().CharacterId=="lou" &&
            Last(StoryEngine.Apply(privateGroup,shielded,other.Id))?.Speech is [{CharacterId:"cal"}],
            "non-viewpoint characters choose whether to initiate and respond under observation");
    }

    private static async Task ImportAsync()
    {
        const string quote="Rae asked Cal to wait while Cal checked the papers.";
        var source=new ImportedBook("river","river",1,[new(1,"The river",[new("mark",1,1,quote)])],[]);
        var draft=FullBookCompiler.CreateDraft(source,new("The river","Author","1804",["Rae","Cal"]));
        var rae=draft.Cast.Single(c=>c.Name=="Rae").Id;
        var cal=draft.Cast.Single(c=>c.Name=="Cal").Id;
        var evidence=new StudioEvidence("mark",quote);
        var route=draft.Scenes.First(s=>s.Viewpoint==rae);
        var participant=new SceneParticipant(cal,true,null,[evidence]) { CanConverse=true, HearsSpeech=true };
        draft=draft with
        {
            Literary=new(1,source.Sha256,1,1,quote.Length,
                [new(1,evidence,"relationship","source","A request for verification.",["Rae","Cal"],"Cal",3)]),
            Scenes=draft.Scenes.Select(s=>s != route ? s : s with { Present=[cal], Participants=[participant], Evidence=[evidence] }).ToList(),
            Cast=draft.Cast.Select(c=>c with { PrivateProfile=Private }).ToList()
        };
        var temp=Directory.CreateTempSubdirectory("numa-intentions-");
        try
        {
            var studied=await FullCastProfiles.EnrichAsync(draft,new Reviewer(rae,cal),temp.FullName,source:source);
            var results=CharacterStudies.Policies(studied.Scenes.Single(s=>s.Viewpoint==rae),studied.Cast.ToDictionary(c=>c.Id));
            Check.That(results is [{ ActorId:var speaker,TowardId:var recipient,Aim:"verify" }] && speaker==cal && recipient==rae,
                "only a locally cited directed intention passes to the exchange");
            var directory=Path.Combine(temp.FullName,"edition");
            EditionCompiler.Write(directory,"river","1.0","The river","Author",studied,source,[rae,cal]);
            var package=StoryPackage.Load(directory);
            var state=package.StartReading("as-"+rae);
            Check.That(package.Book.FormatVersion==BookEdition.LiteraryFormat && package.Book.Scenes.Any(s=>s.LiteraryCues.Count>0) &&
                Last(AskNamed(package.Book,state,cal))?.Detail?.Contains("basing")==true &&
                !File.ReadAllText(Path.Combine(directory,"book.json")).Contains(Private),
                "reviewed evidence changes a real compiled response without publishing the private finding");
        }
        finally { temp.Delete(true); }

        static Reading AskNamed(BookEdition book,Reading state,string name)=>CharacterDialogue.Speak(book,state,name,Question,null).State;
    }

    private sealed class Reviewer(string rae,string cal) : IStoryProvider
    {
        public bool Enabled => true;
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken token=default)
        {
            if (instruction.Contains("NUMA_CHARACTER_STUDIES"))
                return Reply(new { findings=new object[]
                {
                    new { actor=cal,source=1,aspect="intention",toward=rae,basis="source",statement=Private,aim="verify" },
                    new { actor=cal,source=1,aspect="attitude",toward=rae,basis="source",statement=Private,aim="distance" }
                } });
            if (instruction.Contains("NUMA_CHARACTER_EVIDENCE_REVIEW")) return Reply(new { accepted=new[]{1}, uncertain=new[]{2} });
            throw new InvalidOperationException("Unexpected model request.");
        }
        private static Task<JsonElement?> Reply(object value) =>
            Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
    }
}
