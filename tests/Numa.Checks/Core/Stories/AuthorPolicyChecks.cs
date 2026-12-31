using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;

namespace Numa.Checks;

internal static class AuthorPolicyChecks
{
    internal static Task RunAsync()
    {
        var defaults=new AuthorPolicy();
        Check.That(defaults is { PreserveProse:false,AdditionalDialogue:true,AutonomousBehaviour:true,
            NewCharacters:true,HistoricalChanges:true,NewRelationships:true,CentralDeaths:true,
            AlternativeSequences:true,AlternativeEndings:true,Epilogue:false,Reconvergence:true,
            PersonalityChanges:true,ProtectedScenes.Count:0,ProtectedFacts.Count:0,ProtectedCharacters.Count:0 },
            "Optional policy defaults changed.");
        const string words="Iris stood beside the console.";
        var source=new ImportedBook("signal.md",new string('a',64),1,[new(1,"Signal",[new("opening",1,1,words)])],[]);
        var evidence=new StudioEvidence("opening",words);
        var draft=new StudioDraft(new("Autumn","Radio room",["A console."],[],[evidence]),
            [new("iris","Iris",[],"The operator.","","",[evidence])],
            [new(1,1,"iris","Signal","Radio room",words,[],[],[evidence],[],
                [new("Sit down","Iris sat down.","",null,null,"",""),
                 new("Leave the console","Iris left the room.","",null,null,"","")])])
            { Facts=[new() { Id="signal",Kind="event",Label="The signal was sent." }] };
        var old=EditionCompiler.Rehearse(draft,source,["iris"]).Book;
        var site=old.Scenes.First(s=>s.ViewpointId=="iris");
        var policy=new AuthorPolicy { PreserveProse=true,AdditionalDialogue=false,AutonomousBehaviour=false,
            NewCharacters=false,HistoricalChanges=false,NewRelationships=false,CentralDeaths=false,
            AlternativeSequences=false,AlternativeEndings=false,Epilogue=true,Reconvergence=false,
            PersonalityChanges=false,ProtectedCharacters=["iris"],ProtectedScenes=[site.Id],ProtectedFacts=["signal"] };
        var upload=JsonSerializer.Deserialize<StudioDraft>(JsonSerializer.SerializeToUtf8Bytes(
            draft with { AuthorPolicy=policy },JsonSerializerOptions.Web),JsonSerializerOptions.Web)!;
        var published=EditionCompiler.Rehearse(upload,source,["iris"]).Book;
        var regenerated=FullBookCompiler.CreateDraft(source,new("Signal","Writer","Autumn",["Iris"]),upload);
        Check.That(old.AuthorPolicy==null && old.FormatVersion<BookEdition.AuthorPolicyFormat &&
            published.FormatVersion==60 && JsonSerializer.Serialize(published.AuthorPolicy)==JsonSerializer.Serialize(policy) &&
            JsonSerializer.Serialize(regenerated.AuthorPolicy)==JsonSerializer.Serialize(policy) &&
            AuthorialIntegrity.Protected(published,published.FindScene(site.Id)!) &&
            !AuthorialIntegrity.CanRewrite(published,published.FindScene(site.Id)!),
            "A draft, an edition round trip or source regeneration lost the author permissions.");
        foreach (var invalid in new[] { policy with { ProtectedScenes=["missing"] },
            policy with { ProtectedCharacters=["unknown"] },policy with { ProtectedFacts=["unknown"] },
            policy with { ProtectedScenes=[site.Id,site.Id] } })
            Check.Throws<BookValidationException>(()=>EditionCompiler.Rehearse(upload with {AuthorPolicy=invalid},source,["iris"]),
                "Unknown or duplicate policy references reached a published edition.");
        var room=JsonSerializer.SerializeToNode(ProfileMemoryChecks.Room(),JsonSerializerOptions.Web)!;
        BookEdition Load(AuthorPolicy value,int version=BookEdition.AuthorPolicyFormat)
        {
            room["formatVersion"]=version;
            room["authorPolicy"]=JsonSerializer.SerializeToNode(value,JsonSerializerOptions.Web);
            return StoryPackage.Load(JsonSerializer.SerializeToUtf8Bytes(room),"""{"entries":[]}"""u8.ToArray()).Book;
        }
        Check.Throws<BookValidationException>(()=>Load(defaults,59),"An older format ignored the author policy.");
        var quiet=Load(defaults with { AutonomousBehaviour=false, AdditionalDialogue=false, NewCharacters=false })
            .WithProfileBaseline([new("liv","sol","authority",1,0,93)]);
        var free=Load(defaults).WithProfileBaseline([new("liv","sol","authority",1,0,93)]);
        var first=StoryEngine.Start(quiet);
        var scene=quiet.FindScene(first.SceneId)!;
        var waited=StoryEngine.Apply(quiet,first,"b7");
        Check.That(SocialDynamics.Transcript(StoryEngine.Apply(free,StoryEngine.Start(free),"b7"))?.Response=="initiative" &&
            SocialDynamics.Transcript(waited)==null && waited.Revision==1 &&
            StoryEngine.Available(quiet,first).All(a=>a.Interaction==null) &&
            AuthorialIntegrity.CanRewrite(quiet,scene) &&
            !AuthorialIntegrity.CanRewrite(Load(defaults with {ProtectedCharacters=["liv"]}),scene),
            "A generated interjection escaped a restriction or a published action was blocked.");
        Check.Throws<InvalidOperationException>(()=>CharacterDialogue.Speak(quiet,first,"liv","Hello.",null),
            "A typed conversation bypassed the author.");
        Check.Throws<InvalidOperationException>(()=>StoryEngine.RecordDetour(quiet,first,"Outside","A new meeting.",true),
            "An unstructured side route bypassed the author.");
        var person=new WorldDetail("person","Tess","winch","Tess stands nearby.","Remember Tess","Tess was here.");
        Check.Throws<InvalidOperationException>(()=>ReadingWorld.Record(quiet,first,scene,scene.Location,[person]),
            "A local resident was invented against the author's policy.");
        var permitted=Load(defaults with { AlternativeEndings=false });
        var opening=StoryEngine.Start(permitted);
        Check.Throws<InvalidOperationException>(()=>StoryEngine.RecordDetour(permitted,opening,"Set out","Leave today.",true,
            new("Leave today.",false)),"An irreversible route was started without an available ending.");
        Check.That(StoryEngine.ResumeDetour(quiet,first).Branch==null && first.Revision==0,
            "A restricted reading must retain its ordinary return without a new branch.");
        Console.WriteLine("Passed versioned author permissions, references, regeneration, dialogue, autonomy and route protection.");
        return Task.CompletedTask;
    }
}
