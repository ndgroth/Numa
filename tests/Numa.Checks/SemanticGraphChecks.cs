using System.Text.Json;
using Numa.Core;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SemanticGraphChecks
{
    internal static async Task RunAsync()
    {
        foreach(bool fr in new[]{false,true})
        foreach(bool east in new[]{false,true})
        {
            var edition=AutonomousStory.Edition(fr);
            var book=edition.Book;
            var run=PreviewNavigation.Open(edition,StoryEngine.Start(book));
            var opening=SemanticWorld.For(book,run.State);
            Check.That(opening.Relations.All(e=>e.Relation!="routes"),
                "unread markers and destinations remain absent");
            foreach(var id in new[]{"chart",east?"yellow":"blue","quay","stamp"})
                run=await PreviewNavigation.AdvanceAsync(edition,run,id,null,()=>null);
            var state=JsonSerializer.Deserialize<Reading>(JsonSerializer.SerializeToUtf8Bytes(run.State))!;
            var graph=SemanticWorld.For(book,state);
            var allowed=StoryEngine.Available(book,state);
            var input=(fr,east) switch
            {
                (false,true)=>"Hand the parcel to the boat marked yellow for delivery to the mill.",
                (false,false)=>"Hand the parcel to the boat matching its blue label for delivery to the lighthouse.",
                (true,true)=>"Déposer le colis sur le bateau correspondant à l’étiquette jaune.",
                _=>"Remettre le colis au bateau correspondant à l’étiquette bleue."
            };
            var expected=allowed.Single(a=>a.Id==(east?"tow":"ship")).Label;
            var option=graph.Suggest(allowed,input);
            Check.That(option!=null && option.Options.SequenceEqual([expected]) &&
                graph.Context(input).Any(s=>s.Contains("via")) && state.Revision==4,
                $"link the demonstrated sign to the only eligible route ({fr}, {east}): "+string.Join(" / ",graph.Context("",12)));
            try
            {
                await PreviewNavigation.AdvanceAsync(edition,run,null,input,()=>null);
                throw new InvalidDataException("A linked description bypassed confirmation.");
            }
            catch(ClarificationNeeded q)
            {
                Check.That(q.Options.SequenceEqual([expected]),"the ordinary reader receives only the verified route");
                var end=await PreviewNavigation.AdvanceAsync(edition,run,null,q.Options[0],()=>null);
                Check.That(end.State.SceneId==(east?"mill":"light") && run.State.Revision==4,
                    "the chosen route executes after a separate submission");
            }
            var wrongInput=fr ? "Remettre la valise au bateau correspondant à l’étiquette bleue." :
                "Send the parcel to the lighthouse via the yellow label.";
            Check.That(graph.Suggest(allowed,wrongInput)==null &&
                graph.Suggest(allowed,input.Replace(fr?"le colis":"the parcel",fr?"le colis numéro 2":"parcel number 2"))==null &&
                graph.Suggest(allowed,fr?"Ne pas déposer le colis à l’étiquette jaune":"Do not send the parcel to the mill")==null &&
                graph.Suggest(allowed.Where(a=>a.Label!=expected).ToArray(),input)==null,
                "neither an inconsistent, negative nor unavailable route gets an offer");
        }
        await VerifyVocabulary();
        Console.WriteLine("Passed bilingual semantic routes, lexicon, evidence locators, roles, uncertainty and fork isolation.");
    }

    private static async Task VerifyVocabulary()
    {
        const string text="The crescent opens the sieve. In Orin, veka means the brass token. The brass token is called a moon disc. The gate requires a prism. Reina, the night porter, waits outside.";
        const string other="“Cair means a pearl”. Veka no longer means the brass token. Sora means a bell. Sora means a star. “Rin means a visitor.” Perhaps the badge opens the vault.";
        var model=new BookEdition
        {
            Id="tides",Edition="1.0",FormatVersion=12,Title="Window",Description="A cabin.",Author="Test",
            Cover="cover.png",StartScene="room",IncidentalPolicy=new(),NarrativeStyle=new(){Tense="Present",Perspective="First person",Tone="Quiet"},
            Facts=[new(){Id="trust",Kind="event",Label="The harbour is closed.",ReaderVisible=true},
                new(){Id="private",Kind="event",Label="The ledger is red."}],
            Scenes=[new(){Id="room",Title="Cabin",Location="Cabin",ViewpointName="Alix",Passage=text,
                People=[new(){Id="reina",Name="Reina"}],
                Actions=[new(){Id="inspect",Label="Examine the moon disc",Passage="Brun means the frost gate."},
                    new(){Id="follow",Label="Follow Reina",Passage="I follow Reina."},
                    new(){Id="open",Label="Open the sieve",Passage="The sieve opens."},
                    new(){Id="go",Label="Leave the room",Passage="I leave.",To="out"},
                    new(){Id="switch",Label="Follow Oren",Passage="The day has begun.",To="boat"}]},
                new(){Id="out",Title="Outside",Location="Road",Passage=other,ViewpointName="Alix",Ending=true},
                new(){Id="boat",Title="Deck",Location="Deck",ViewpointId="oren",ViewpointName="Oren",Passage="It is noon.",Ending=true}]
        };
        var pack=StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(model,JsonSerializerOptions.Web),"""{"entries":[]}"""u8.ToArray());
        var book=pack.Book;
        var state=StoryEngine.Start(book);
        var graph=SemanticWorld.For(book,state);
        Check.That(graph.Confidence("veka","means")==KnowledgeConfidence.Inferred &&
            graph.Confidence("veka","term in")==KnowledgeConfidence.Inferred &&
            graph.Confidence("Sora","means")==KnowledgeConfidence.Unknown &&
            graph.Relations.Single(e=>e.Relation=="requires").Object=="prism",
            "lexical meanings and constraints derive from this passage");
        Check.That(graph.Suggest(StoryEngine.Available(book,state),"Use the crescent")?.Options.Single()=="Open the sieve" &&
            graph.Suggest(StoryEngine.Available(book,state),"Use a second crescent")==null,
            "a tool can identify only its supported target and never take an action");
        Check.That(graph.Suggest(StoryEngine.Available(book,state),"Inspect the veka")?.Options.Single()=="Examine the moon disc",
            "a two-hop local name can suggest an eligible label");
        Check.That(graph.Suggest(StoryEngine.Available(book,state),"Follow the night porter")?.Options.Single()=="Follow Reina" &&
            graph.Confidence("Brun","means")==KnowledgeConfidence.Unknown &&
            SemanticWorld.For(book,StoryEngine.Apply(book,state,"inspect")).Confidence("Brun","means")==KnowledgeConfidence.Inferred,
            "a known role is a possible reference, and a choice-only definition waits for the actual turn");
        Check.That(SemanticWorld.For(book,state,"The gate requires a prism.").Confidence("veka","means")==KnowledgeConfidence.Unknown,
            "a partial view narrows the available source");
        var changed=StoryEngine.Apply(book,state,"go");
        var disputed=SemanticWorld.For(book,changed);
        Check.That(disputed.Confidence("veka","means")==KnowledgeConfidence.Unknown &&
            disputed.Confidence("Sora","means")==KnowledgeConfidence.Disputed &&
            disputed.Confidence("Rin","means")==KnowledgeConfidence.Unknown &&
            disputed.Confidence("Cair","means")==KnowledgeConfidence.Unknown &&
            disputed.Confidence("badge","opens")==KnowledgeConfidence.Unknown,
            "a quoted or speculative statement cannot settle a disputed definition");
        var separate=StoryEngine.Apply(book,state,"switch");
        Check.That(SemanticWorld.For(book,separate).Confidence("veka","means")==KnowledgeConfidence.Unknown &&
            graph.Confidence("Sora","means")==KnowledgeConfidence.Unknown,
            "a perspective switch or another branch cannot inherit an unread definition");
        var known=changed with {
            Facts=["trust","private"],
            PersonalItems=[new(Guid.NewGuid(),"amber", "protagonist","room"),new(Guid.NewGuid(),"hidden object","oren","room")],
            CharacterMemories=[
                new("protagonist","ren","account-heard","A gate is closed.","room",1){Topic="gate"},
                new("protagonist","mar","account-heard","A gate is open.","room",1){Topic="gate"},
                new("protagonist","mar","account-heard","The tide has fallen.","room",1){Topic="tide"},
                new("protagonist","mar","unfamiliar-speech","A hidden translation.","room",1),
                new("oren","ren","account-heard","Another secret.","room",1){Topic="tide"}],
            CharacterBeliefs=[new("protagonist","ren","doubt",1,"I doubt the report."),
                new("oren","ren","approval",1,"Private approval.")]
        };
        var active=SemanticWorld.For(book,known);
        var json=JsonSerializer.Serialize(active.Relations).ToLowerInvariant();
        Check.That(active.Relations.Count(r=>r.Relation=="account" && r.Confidence==KnowledgeConfidence.Disputed)==2 &&
            active.Relations.Any(r=>r.Relation=="account" && r.Confidence==KnowledgeConfidence.Reported) &&
            active.Relations.Any(r=>r.Relation=="believes" && r.Confidence==KnowledgeConfidence.Believed) &&
            active.Relations.Any(r=>r.Object=="The harbour is closed." && r.Confidence==KnowledgeConfidence.Established) &&
            active.Relations.Any(r=>r.Object=="amber" && r.Relation=="carries") &&
            !new[]{"ledger","hidden","private","secret"}.Any(json.Contains),
            "accounts, beliefs, facts, custody and incomprehensible language remain distinct");
        var temp=Directory.CreateTempSubdirectory("semantic-locators-");
        try
        {
            var path=Path.Combine(temp.FullName,"semantics.json");
            var count=await SemanticIndex.WriteAsync(pack,path);
            var raw=await File.ReadAllTextAsync(path);
            var report=JsonSerializer.Deserialize<JsonElement>(raw);
            Check.That(count==11 && report.GetProperty("references").EnumerateArray().All(r=>
            {
                var scene=book.FindScene(r.GetProperty("scene").GetString()!)!;
                var source=r.GetProperty("choiceIndex") is { ValueKind:JsonValueKind.Number } n ?
                    scene.Actions[n.GetInt32()].Passage : scene.Passage;
                var slice=source.Substring(r.GetProperty("start").GetInt32(),r.GetProperty("length").GetInt32());
                return Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(slice)))==
                    r.GetProperty("sha256").GetString();
            }) &&
                !raw.Contains("veka") && !raw.Contains("Sora") && !raw.Contains("prism"),
                "the private index stores bounded locations and hashes without copying the prose");
            await Check.ThrowsAsync<IOException>(()=>SemanticIndex.WriteAsync(pack,path),"evidence reports cannot overwrite a prior run");
        }
        finally {temp.Delete(true);}
    }
}
