using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static partial class AdaptiveRoutingChecks
{
    internal static async Task DemandRepliesAsync()
    {
        const string direct="Return the quorin now.";
        const string reported="I tell Echo to return the quorin now.";
        const string gesture="A sleeve brushed the counter.";
        const string secret="The captain owns the sealed chart.";
        const string original="No. I won’t.";
        const string alternate="I won't do that.";
        const string select="""{"choice":2}""";
        const string accept="""{"approved":true}""";
        string[] lines=[original,alternate];
        var template=CommunicationChecks.Book();
        var dock=template.Scenes[0];
        var rule=new ExchangeRule("echo",dock.Passage,"demand","expression",original,alternate,gesture,
            "I said no.","I heard you.","Then leave it there.","It makes no difference.","No, that’s enough.")
            { Expression=direct, AllowWording=true };
        var book=new BookEdition
        {
            Id=template.Id, Edition=template.Edition, FormatVersion=BookEdition.ExchangeFormat,
            Title=template.Title, Author=template.Author, Description=template.Description, Cover=template.Cover,
            StartScene=dock.Id, Characters=template.Characters, NarrativeStyle=template.NarrativeStyle,
            IncidentalPolicy=template.IncidentalPolicy,
            Scenes=[
                new() { Id=dock.Id,Title=dock.Title,Location=dock.Location,ViewpointName=dock.ViewpointName,
                    Passage=dock.Passage,People=[dock.People[0]],Exchanges=[rule],Actions=dock.Actions },
                ..template.Scenes.Skip(1)]
        };
        book.Facts.Add(new() { Id="private-test",Kind="event",Label=secret,KnownTo=["watch"] });
        var start=StoryEngine.Start(book);
        var edition=new PublishedBook(book,new(),"landing",new Dictionary<string,string>());
        var scene=book.FindScene(start.SceneId)!;
        var partner=scene.At(start).People.Single(p=>p.Id=="echo");

        Reading Exchange(bool report)
        {
            var spoken=CharacterDialogue.Speak(book,start,partner.Id,report ? reported : direct,null,reported:report).State;
            var memories=spoken.CharacterMemories.ToList();
            memories.Add(new(partner.Id,scene.ViewpointId,"emotional-encounter","Private cause outside the conversation.",
                scene.Id,spoken.Revision) { Confidential=true });
            Check.That(SocialInteractions.ExchangeLines(book,scene,spoken,partner).SequenceEqual(lines) &&
                SocialDynamics.Transcript(spoken)?.Detail==gesture+"\n\n“"+original+"”",
                "an authored private opening offers two same-decision lines after the gesture");
            return spoken with { CharacterMemories=memories };
        }

        using var transport=new Transport();
        using var http=new HttpClient(transport);
        var config=Config();
        var models=new TestTaskSettings(new Dictionary<StoryTask,ModelTaskSettings>
        {
            [StoryTask.Prose]=new(Main,"low",null) { AdultModel="example/fiction" },
            [StoryTask.Reasoning]=new("example/review","low",null) { AdultModel="example/review-other" }
        });
        var writer=new StoryWriter(new OpenRouterClient(http,config,models,NullLogger<OpenRouterClient>.Instance));
        var state=Exchange(false);
        var unchanged=JsonSerializer.Serialize(state);
        void Answer(string selection,string review=accept)
        {
            transport.Sent.Clear();
            transport.Respond=(n,_)=>Task.FromResult(Reply(n==1 ? selection : review,id:"used-"+n));
        }
        Task<string?> Choose(Reading? current=null,string words=direct,IReadOnlyList<string>? options=null) =>
            writer.SelectDemandReplyAsync(edition,current ?? state,partner,words,options ?? lines);
        static JsonElement Input(JsonElement call) =>
            JsonSerializer.Deserialize<JsonElement>(call.GetProperty("messages")[1].GetProperty("content").GetString()!);
        static string Directions(JsonElement call) => call.GetProperty("messages")[0].GetProperty("content").GetString()!;

        Answer(select);
        Check.That(await Choose()==alternate && transport.Sent.Count==2 && JsonSerializer.Serialize(state)==unchanged,
            "a wording selection cannot mutate the committed exchange or its receipts");
        var first=transport.Sent[0];
        var second=transport.Sent[1];
        var ask=Input(first);
        var review=Input(second);
        Check.That(first.GetProperty("model").GetString()==Main && second.GetProperty("model").GetString()=="example/review" &&
            first.GetProperty("max_tokens").GetInt32()<=120 && second.GetProperty("max_tokens").GetInt32()<=100 &&
            first.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("properties")
                .GetProperty("choice").GetProperty("enum").GetArrayLength()==2 &&
            second.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema").GetProperty("properties")
                .GetProperty("approved").GetProperty("type").GetString()=="boolean",
            "selection and independent review have different tasks, bounded tokens and exact schemas");
        Check.That(ask.GetProperty("context").GetProperty("heardRequest").GetString()==direct &&
            !ask.GetProperty("context").GetProperty("reportedSpeech").GetBoolean() &&
            ask.GetProperty("replyChoices").GetArrayLength()==2 && review.GetProperty("referenceReply").GetString()==original &&
            review.GetProperty("selectedReply").GetString()==alternate && !review.TryGetProperty("replyChoices",out _) &&
            !new[]{ask,review}.Any(input=>new[]{gesture,secret,"expression","decline","demand",rule.Insist,
                "Private cause",scene.Passage,scene.ViewpointId,partner.Id}.Any(value=>input.GetRawText().Contains(value))),
            "the model sees the actual heard words without a gesture, hidden state, actor ID, rule or prior memories");
        var save=PreviewNavigation.Open(edition,start);
        Answer(select);
        var local=await ReaderActions.SpeakAsync(edition,save,partner.Id,direct,()=>null);
        var spoken=await ReaderActions.SpeakAsync(edition,save,partner.Id,direct,()=>writer);
        var loaded=JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(spoken.State))!;
        var transcript=SocialDynamics.Transcript(loaded);
        Check.That(transport.Sent.Count==2 && local.State.Turns.Single().Passage==loaded.Turns.Single().Passage &&
            transcript?.Detail==gesture+"\n\n“"+alternate+"”" && transcript.Speech is [var quoted] &&
            quoted.Start==gesture.Length+2 && quoted.Length==alternate.Length+2 &&
            transcript.Exchange==SocialDynamics.Transcript(local.State)?.Exchange &&
            transcript.Attitude==SocialDynamics.Transcript(local.State)?.Attitude &&
            loaded.CharacterMemories.Count(m=>m.Item==alternate)==2 && !loaded.CharacterMemories.Any(m=>m.Item==original),
            "reader speech and reload retain the same gesture, choice, attitude and single turn with exact new speaker receipts");
        var indirect=Exchange(true);
        Answer(select);
        Check.That(await Choose(indirect,reported)==alternate && transport.Sent.Count==2 &&
            transport.Sent.All(c=>Input(c).GetProperty("context").GetProperty("reportedSpeech").GetBoolean() &&
                Input(c).GetProperty("context").GetProperty("heardRequest").GetString()==reported &&
                c.GetProperty("messages")[0].GetProperty("content").GetString()!.Contains("account of the speaker")),
            "a reported instruction stays an account of the request without invented words or actions");
        foreach (var invalid in new[]{ "not json","{}", """{"reply":"Yes."}""", """{"choice":"2"}""",
            """{"choice":0}""","""{"choice":1}""","""{"choice":4}""","""{"choice":2,"choice":3}""",
            """{"choice":2,"reply":"I agree."}""", """{"choice":2,"action":"open the door"}""" })
        {
            Answer(invalid);
            Check.That(await Choose()==null && transport.Sent.Count==1,
                "a malformed or unchanged selection uses the original immediately, even when retries are configured");
        }
        foreach(var invalid in new[]{ "not json","{}", """{"approved":false}""", """{"approved":"true"}""",
            """{"approved":true,"text":"She opened the gate."}""","""{"approved":true,"approved":true}""" })
        {
            Answer(select,invalid);
            Check.That(await Choose()==null && transport.Sent.Count==2,"no offered line survives an invalid independent review");
        }
        foreach (int failed in new[]{1,2})
        {
            transport.Sent.Clear();
            transport.Respond=(i,_)=>Task.FromResult(i==failed ? new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content=JsonContent.Create(new{choices=new[]{new{finish_reason="content_filter",message=new{content=""}}}})
            } : Reply(i==1 ? select : accept));
            Check.That(await Choose()==null && transport.Sent.Count==failed,
                "no adult-fiction or technical fallback can replay a rejected selection or review");
            transport.Sent.Clear();
            transport.Respond=(i,_)=>Task.FromResult(i==failed ? new HttpResponseMessage(HttpStatusCode.PaymentRequired)
            {
                Content=JsonContent.Create(new{error=new{message="You can only afford 64 tokens."}})
            } : Reply(select));
            Check.That(await Choose()==null && transport.Sent.Count==failed,
                "a payment refusal cannot schedule a second attempt with fewer tokens");
        }
        Answer(select);
        var missed=state with { CharacterMemories=state.CharacterMemories.Where(m=>m.CharacterId!=partner.Id ||
            m.Kind!="heard-from").ToList() };
        var mislabeled=state with { Turns=[state.Turns[0] with { ReportedSpeech=true }] };
        var swapped=state with { SocialHistory=[state.SocialHistory[0] with
            { Speech=[state.SocialHistory[0].Speech![0] with { CharacterId="watch" }] }] };
        var different=state with { SocialHistory=[state.SocialHistory[0] with
            { Exchange=state.SocialHistory[0].Exchange! with { Decision="acknowledge" } }] };
        Check.That(await Choose(missed)==null && await Choose(mislabeled)==null && await Choose(swapped)==null &&
            await Choose(different)==null && await Choose(words:"An invented line.")==null &&
            await Choose(options:[original,secret])==null && await Choose(options:[alternate,original])==null &&
            await Choose(options:[original])==null && await Choose(options:[original,original])==null &&
            await Choose(options:[original,"“Yes.”"])==null && await Choose(options:[original,"Yes."])==null &&
            transport.Sent.Count==0,
            "a missed or changed request, wrong attribution, hidden text or ineligible selection is rejected before dispatch");

        var credits=new Credits();
        var access=new AiCreditAccess(credits);
        var metered=new StoryWriter(new OpenRouterClient(http,config,models,NullLogger<OpenRouterClient>.Instance,
            creditAccess:access,creditStore:credits));
        Task<string?> Paid()=>metered.SelectDemandReplyAsync(edition,state,partner,direct,lines);
        Check.That(await Paid()==null && transport.Sent.Count==0 && credits.Holds.Count==0,
            "without an approved operation neither provider task can run");
        var operation=Guid.NewGuid();
        using (access.Authorize("owner",operation,10))
            Check.That(await Paid()==alternate && transport.Sent.Count==2 && credits.Holds.Count==2 &&
                credits.Settled.Count==2 && credits.Holds.All(h=>h.Operation==operation && h.Maximum==10),
                "the ordinary turn grant covers both requests and settlements");
        Check.That(JsonSerializer.Serialize(state)==unchanged,"failed service attempts leave the local reading untouched");
        Console.WriteLine("Passed bounded demand wording, strict reply selection, independent review, privacy and spending authorization.");

        const string instruction="I tell Echo to undress for me.";
        const string refusal="No. I won't take orders from you.";
        const string question="Why on earth would you ask me that?";
        static string Draft(string line)=>JsonSerializer.Serialize(new{reply=line});
        var dynamicSave=save with {Generation=new(GenerationMode.FullyDynamic,1,100)};
        var runner=new ReaderTurn(()=>writer,(b,r,_)=>Task.FromResult(MenuComposer.Local(b,r)),(_,_,_)=>null);
        Task<SavedRun> Advance(SavedRun from,string input=instruction,string? target=null,
            GenerationMode? mode=GenerationMode.FullyDynamic,PublishedBook? publication=null)=>
            runner.AdvanceAsync(publication ?? edition,from,new(Guid.NewGuid(),from.State.Revision,null,false,target,null),input,mode);
        Answer(Draft(refusal));
        var offline=await Advance(save,mode:null);
        var fallback=SocialDynamics.Transcript(offline.State)!;
        Check.That(fallback.Exchange is { Rule:0,Decision:"decline" } && !fallback.GeneratedWording &&
            transport.Sent.Count==0,"a private unmatched order has a complete local decision without a writing grant");
        var dynamicRun=await Advance(dynamicSave);
        var restored=JsonSerializer.Deserialize<SavedRun>(JsonSerializer.SerializeToUtf8Bytes(dynamicRun))!;
        var heard=SocialDynamics.Transcript(restored.State)!;
        var moment=restored.Moments[^1];
        Check.That(transport.Sent.Count==2 && heard.GeneratedWording && heard.Detail=="“"+refusal+"”" &&
            heard.Exchange==fallback.Exchange && heard.Exchange!.Verified(book,restored.State,heard) &&
            heard.Attitude==fallback.Attitude && heard.Response==fallback.Response &&
            restored.State.Turns is [{ReportedSpeech:true,Participation:null,Passage:instruction}] &&
            restored.State.CharacterMemories.Count(m=>m.Item==refusal && !m.ReportedSpeech)==2 &&
            restored.State.CharacterMemories.Count(m=>m.Item==instruction && m.ReportedSpeech)==2 &&
            moment.Source=="ai" && moment.GeneratedSpeech is [var heardSpan] && heardSpan.CharacterId==partner.Id &&
            moment.Text.Substring(heardSpan.Start,heardSpan.Length)==heard.Detail &&
            StoryEngine.Available(book,restored.State).Select(a=>a.Id).SequenceEqual(
                StoryEngine.Available(book,offline.State).Select(a=>a.Id)),
            "a newly composed refusal changes only attributed words, with the original consequence and follow-ups after reload");
        var draftCall=transport.Sent[0];
        var draftInput=Input(draftCall);
        Check.That(draftCall.GetProperty("response_format").GetProperty("json_schema").GetProperty("schema")
                .GetProperty("properties").GetProperty("reply").GetProperty("type").GetString()=="string" &&
            draftCall.GetProperty("max_tokens").GetInt32()<=120 &&
            draftInput.GetProperty("referenceReply").GetString()==fallback.Detail![1..^1] &&
            !draftInput.TryGetProperty("replyChoices",out _) && draftInput.EnumerateObject().Count()==2 &&
            draftInput.GetProperty("context").GetProperty("heardRequest").GetString()==instruction &&
            draftInput.GetProperty("context").GetProperty("reportedSpeech").GetBoolean() &&
            Input(transport.Sent[1]).GetProperty("selectedReply").GetString()==refusal &&
            transport.Sent[1].GetProperty("model").GetString()=="example/review" &&
            transport.Sent.All(c=>!new[]{secret,gesture,scene.Passage,scene.ViewpointId,original,alternate,"intimacy","decline"}
                .Any(value=>Input(c).GetRawText().Contains(value))),
            "composition has a strict single-field schema, no private context, and an independent reviewer");
        var plainReview = transport.Sent[1];
        var patience = new ProfilePoint(partner.Id, null, "patience", scene.Chapter, 0, 94, true, secret);
        SavedRun Tune(params ProfilePoint[] edits) => dynamicSave with
        {
            State = dynamicSave.State with { ProfileEdits = edits }
        };
        Answer(Draft(refusal));
        var measured = await Advance(Tune(patience));
        var refusalPrompt = Directions(transport.Sent[0]);
        Check.That(transport.Sent.Count == 2 && SocialDynamics.Transcript(measured.State) is
                { GeneratedWording: true, Exchange.Decision: "decline", Speech: [var delivered] } &&
            delivered.CharacterId == partner.Id && refusalPrompt.Contains("Begin with exactly No.") &&
            refusalPrompt.Contains("steady rhythm") && !refusalPrompt.Contains("subordinate clause") &&
            !refusalPrompt.Contains("Ask one direct question") &&
            JsonElement.DeepEquals(Input(transport.Sent[0]), draftInput) &&
            JsonElement.DeepEquals(Input(transport.Sent[1]), Input(plainReview)) &&
            Directions(transport.Sent[1]) == Directions(plainReview),
            "Measured wording stays inside a refusal. Only the drafting directions change, with identical evidence and review.");
        Answer(Draft(refusal));
        await Advance(Tune(patience with { ActorId = scene.ViewpointId, TargetId = partner.Id },
            patience with { TargetId = "watch" }));
        Check.That(transport.Sent.Count == 2 && Directions(transport.Sent[0]) == Directions(draftCall),
            "Reversing the speaker and listener or choosing another recipient cannot change the listener's phrasing.");
        Answer(Draft(refusal));
        var insist=await Advance(restored,"I insist.",partner.Id);
        Check.That(transport.Sent.Count==0 && SocialDynamics.Transcript(insist.State) is
            { GeneratedWording:false,Exchange:{Stage:"insist",Previous:1,Decision:"decline"} } &&
            ReaderLibrary.ForkSnapshot(insist,1).State.CharacterMemories.Count(m=>m.Item==refusal)==2 &&
            !ReaderLibrary.ForkSnapshot(insist,0).State.CharacterMemories.Any(m=>m.Item==refusal),
            "insistence stays local and earlier forks do not acquire a later generated reply");
        Answer(Draft(question));
        var clarified=await Advance(dynamicSave,"You must return the quorin.",partner.Id);
        Check.That(transport.Sent.Count==2 && SocialDynamics.Transcript(clarified.State) is
            { GeneratedWording:true,Exchange.Decision:"clarify" } clarification &&
            clarification.Detail=="“"+question+"”" && !Input(transport.Sent[0]).GetProperty("context")
                .GetProperty("reportedSpeech").GetBoolean(),
            "direct conversation can ask a fresh question without granting or carrying out an order");
        var plainQuestion = transport.Sent.ToArray();
        var conflicting = Tune(patience with { Trait = "grief" }, patience with { Trait = "hope" });
        Answer(Draft(question));
        var contrasted = await Advance(conflicting, "You must return the quorin.", partner.Id);
        var questionPrompt = Directions(transport.Sent[0]);
        Check.That(transport.Sent.Count == 2 && SocialDynamics.Transcript(contrasted.State) is
                { GeneratedWording: true, Exchange.Decision: "clarify" } &&
            questionPrompt.Contains("Ask one direct question") && questionPrompt.Contains("single clause") &&
            questionPrompt.Contains("final words emphatic") && !questionPrompt.Contains("Begin with exactly No.") &&
            !questionPrompt.Contains("subordinate clause") && !questionPrompt.Contains("Follow the longer phrase") &&
            JsonElement.DeepEquals(Input(transport.Sent[0]), Input(plainQuestion[0])) &&
            JsonElement.DeepEquals(Input(transport.Sent[1]), Input(plainQuestion[1])) &&
            Directions(transport.Sent[1]) == Directions(plainQuestion[1]) &&
            transport.Sent.All(c => !new[] { secret, "grief", "hope", "94%", scene.ViewpointId, partner.Id }
                .Any(value => Input(c).GetRawText().Contains(value) || Directions(c).Contains(value))),
            "Mixed feelings change stress within a single question. No private identities, scores or reasons enter either request.");
        Answer(Draft("Why would Echo ask me that?"));
        var wrongSpeaker = await Advance(conflicting, "You must return the quorin.", partner.Id);
        Check.That(transport.Sent.Count == 1 && SocialDynamics.Transcript(wrongSpeaker.State) is
                { GeneratedWording: false, Exchange.Decision: "clarify" },
            "A listener cannot replace the speaker with their own name, even in a styled draft.");
        const string query="Why are you asking about the quorin?";
        const string demand="You must take the quorin.";
        var crossing=StoryEngine.Apply(book,start,"later");
        var noRules=ReaderTurn.Open(edition,crossing,MenuComposer.Local(edition,crossing)) with
            {Generation=dynamicSave.Generation};
        Answer(Draft(query));
        var fresh=await Advance(noRules,demand,partner.Id);
        Check.That(transport.Sent.Count==2 && book.FindScene(crossing.SceneId)!.Exchanges==null &&
            SocialDynamics.Transcript(fresh.State) is {GeneratedWording:true,Exchange.Rule:0} expression &&
            expression.Detail=="“"+query+"”","an unscripted question can refer to an unfamiliar object in the heard request");
        foreach (var invention in new[]{ "Why are you asking about the missing chart?",
            "Why did you say I consent?", "How do you know the captain?" })
        {
            Answer(Draft(invention));
            var guarded=await Advance(noRules,demand,partner.Id);
            Check.That(transport.Sent.Count==1 && SocialDynamics.Transcript(guarded.State) is {GeneratedWording:false},
                "a question cannot introduce an unearned detail or suggest agreement even with an approving reviewer");
        }
        Answer(Draft("How is that supposed to convince me?"));
        var challenged=await Advance(noRules,"I dare you to take the quorin.",partner.Id);
        Check.That(transport.Sent.Count==2 && SocialDynamics.Transcript(challenged.State) is
            { GeneratedWording:true,Exchange.Decision:"challenge" },"a provocation can receive a new challenge");
        foreach (var invalid in new[]{ Draft("Yes."),Draft("No. I won't refuse."),Draft("No. I agree."),
            Draft("No. I won't. She left."),Draft("No. You can have it."),Draft(question),Draft(secret),
            Draft("“"+refusal+"”"),Draft(refusal+"\n"),Draft("No. I won't take orders from you if you pay."),
            """{"reply":"No. I won't.","reply":"No. I refuse."}""",
            """{"reply":"No. I refuse.","action":"leave"}""", """{"reply":"\uD800"}""",select })
        {
            Answer(invalid);
            var rejected=await Advance(dynamicSave);
            Check.That(transport.Sent.Count==1 && JsonSerializer.Serialize(rejected.State)==JsonSerializer.Serialize(offline.State),
                "an invalid composition never reaches review and leaves the original reading intact");
        }
        foreach (var verdict in new[]{"""{"approved":false}""","""{"approved":true,"note":"new words"}""","not json"})
        {
            Answer(Draft(refusal),verdict);
            var rejected=await Advance(dynamicSave);
            Check.That(transport.Sent.Count==2 && JsonSerializer.Serialize(rejected.State)==JsonSerializer.Serialize(offline.State),
                "failed independent review preserves the original response with no second writing attempt");
        }
        transport.Sent.Clear();
        transport.Respond=(_,_)=>Task.FromResult(new HttpResponseMessage(HttpStatusCode.PaymentRequired)
        {
            Content=JsonContent.Create(new{error=new{message="You can only afford 64 tokens."}})
        });
        var declined=await Advance(dynamicSave);
        Check.That(transport.Sent.Count==1 && !SocialDynamics.Transcript(declined.State)!.GeneratedWording,
            "a wording refusal cannot authorize a cheaper retry or a second model");
        Answer(Draft(refusal));
        await Advance(dynamicSave,mode:GenerationMode.Hybrid);
        await Advance(save);
        await Advance(dynamicSave with {Generation=new(GenerationMode.FullyDynamic,0,100)});
        var open=new PublishedBook(template,new(),"open",new Dictionary<string,string>());
        var crowd=ReaderTurn.Open(open,StoryEngine.Start(template),[]) with {Generation=dynamicSave.Generation};
        await Advance(crowd,"Undress for me.",partner.Id,publication:open);
        var hidden=ExchangeBehaviourChecks.Edition();
        var protectedBook=new PublishedBook(hidden,new(),"protected",new Dictionary<string,string>());
        var discreet=ReaderTurn.Open(protectedBook,StoryEngine.Start(hidden,"start"),[]) with {Generation=dynamicSave.Generation};
        await Advance(discreet,"You must return the quorin.","warden",publication:protectedBook);
        Check.That(transport.Sent.Count==0,"a missing automatic grant, invalid limits, company or protected identity all stay local");
        Answer(select);
        var scripted=await Advance(dynamicSave,direct,partner.Id);
        Check.That(transport.Sent.Count==2 && Input(transport.Sent[0]).TryGetProperty("replyChoices",out _) &&
            SocialDynamics.Transcript(scripted.State) is {GeneratedWording:false,Exchange.Rule:1},
            "fully dynamic reading cannot expand an author's closed selection into free composition");
        Answer(Draft(refusal));
        var stale=offline.State with {CharacterMemories=offline.State.CharacterMemories.SkipLast(1).ToList()};
        var broken=offline.State with {SocialHistory=[fallback with {Exchange=fallback.Exchange! with {Decision="challenge"}}]};
        await writer.ComposeDemandReplyAsync(edition,dynamicSave,stale,partner.Id);
        await writer.ComposeDemandReplyAsync(edition,dynamicSave,broken,partner.Id);
        await writer.ComposeDemandReplyAsync(edition,dynamicSave,restored.State,partner.Id);
        await metered.ComposeDemandReplyAsync(edition,dynamicSave,offline.State,partner.Id);
        Check.That(transport.Sent.Count==0,"missing receipts, a changed decision, repeat review and missing credit authorization fail closed");
        using (access.Authorize("owner",Guid.NewGuid(),10))
            Check.That(SocialDynamics.Transcript(await metered.ComposeDemandReplyAsync(edition,dynamicSave,offline.State,partner.Id))
                is {GeneratedWording:true} && transport.Sent.Count==2 && credits.Settled.Count==4,
                "both composition tasks use the ordinary operation grant and credit settlements");
        Console.WriteLine("Passed unscripted dialogue composition, private review, stable boundaries, provenance, reload and local fallback.");
    }
}
