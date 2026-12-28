using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.BookStudio.Pages;
using Numa.Core;
using Numa.Web.Services;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class ParticipationChecks
{
    internal static async Task SceneDirectionAsync()
    {
        AgencyPlaytestChecks.CheckEditorialReplays();
        const string privateNote="The accompanist fears an audit of the ledger.";
        const string summary="Ina and Roy discuss whether to record.";
        var (source,draft)=Fixture();
        var first=draft.Scenes[0];
        var form=new Dictionary<string,Microsoft.Extensions.Primitives.StringValues>
        {
            ["directionEvidence"]="0", ["directionCue"]="the closed booth", ["style.phase"]="anticipation",
            ["style.pace"]="extended", ["style.subtext"]="unresolved", ["brief.Private intention"]=privateNote
        };
        EditorialDirection Read()=>SceneDirectionEdit.Read(first,new FormCollection(form),first.Passage)!;
        var direction=Read();
        form["style.subtext"]=privateNote;
        Check.Throws<InvalidDataException>(()=>Read(),"free text cannot cross the technique boundary");
        form["style.subtext"]="implicit";
        form["directionCue"]="a concealed account";
        Check.Throws<InvalidDataException>(()=>Read(),"reject an unseen cue");
        var advisory=new ContentNotice("A negotiation under pressure",2,1,1)
            {AdultsOnly=true,Violence=1,SexualContent=2,Summary=summary};
        Check.That(!(advisory with {Violence=-1}).Valid && !(advisory with {SexualContent=4}).Valid &&
            !(advisory with {Summary=new string('x',601)}).Valid,"bounded notice settings");
        draft.Scenes[0]=first with {Direction=direction with { Evidence=Log },ContentNotice=advisory};
        Check.That(EditionCompiler.Check(draft,source,["ina"]).Any(p=>p.Contains("scene direction")),"reject a displaced source");
        draft.Scenes[0]=draft.Scenes[0] with {Direction=direction};
        Check.That(EditionCompiler.Check(draft,source,["ina"]).Count==0,"accept source-anchored direction");
        var package=EditionCompiler.Rehearse(draft,source,["ina"]);
        var book=package.Book;
        var state=package.StartReading(book.Scenarios.Single().Id);
        var scene=book.FindScene(state.SceneId)!;
        Check.That(scene.Direction?.Techniques["phase"]=="anticipation" && book.AdultReading &&
            book.FormatVersion==BookEdition.ThematicDevelopmentFormat &&
            !JsonSerializer.Serialize(book).Contains(privateNote) && direction.Notes["Private intention"]==privateNote,
            "only craft guidance and the reader notice are published");
        var context=NarrationPatterns.Context(book,scene,state,scene.Passage,"Roy looked down.","ordinary");
        Check.That(context.Techniques?["subtext"]=="unresolved" &&
            NarrationPatterns.Context(book,scene,state,"A later day.",scene.Passage,"ordinary").Techniques==null,
            "neither an outcome nor a different passage can reveal the brief");
        using var provider=new ProviderStub();
        using var http=new HttpClient(provider);
        var (writer,_)=ProviderStub.Services(http,true);
        var published=new PublishedBook(book,new(),"studio",new Dictionary<string,string>());
        var leave=StoryEngine.Available(book,state).Single(a=>a.Label==Leave);
        var next=StoryEngine.Apply(book,state,leave.Id);
        bool seen=false;
        provider.Reply=(_,data)=>
        {
            var json=data.GetRawText();
            Check.That(!json.Contains(privateNote) && !json.Contains(summary),"narration receives no private brief or alternate text");
            if (data.TryGetProperty("narration",out var plan))
                seen=plan.GetProperty("voice").GetProperty("techniques").GetProperty("phase").GetString()=="anticipation";
            return "{}";
        };
        var failed=await writer.NarrateWithSpeakersAsync(published,state,leave,next,scene.Passage);
        Check.That(seen && failed.Text==null && next.Turns[^1].Passage.Length>0,"invalid generation preserves authored resolution");
        draft.Scenes[0]=draft.Scenes[0] with {Direction=direction with {Style=new(direction.Style.Cue,
            new Dictionary<string,string> {["detail"]="authored only"})}};
        var locked=EditionCompiler.Rehearse(draft,source,["ina"]).Book;
        Check.That(!StoryWriter.CanNarrate(locked,locked.FindScene(scene.Id)!,leave,next.Turns[^1],next,true),
            "dynamic mode cannot override authored detail");
        var exact=new PublishedBook(locked,new(),"studio",new Dictionary<string,string>());
        var save=PreviewNavigation.Open(exact,StoryEngine.Start(locked,locked.Scenarios.Single().Id));
        var calls=provider.Calls;
        Check.That(!StoryWriter.CanDiscover(exact,save) && await writer.DiscoverArrivalAsync(exact,save)==save &&
            await writer.EnvironmentAsync(exact,save,"The lights flicker.")==null &&
            await writer.ExternalEventAsync(exact,save,"An interruption",scene.Passage)==null &&
            await writer.ImagineDetourAsync(exact,save,"I go outside.")==null && provider.Calls==calls,
            "an authored-only scene skips narrative invention in the other writing paths");
        await JournalAsync(book,advisory);
        scene.Perspectives.Add(new("rehearsal","desire-rises",Desire,"roy"));
        Check.That(!PassageSafety.AllowsBrief(book,scene,state,summary),"short readings cannot earn an omitted observation");
        scene.Perspectives.Clear();
        const string discovery="A second recording was made.";
        book.EventRules.Add(new("private",null,"roy",scene.Id,"Prepare the tape.")
            {Discoveries=[new(scene.Id,discovery)]});
        Check.That(!PassageSafety.AllowsBrief(book,scene,state,discovery) &&
            PassageSafety.AllowsBrief(book,scene,state,summary),"an unobserved event is never a substitute for the visible passage");
    }
}
