using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class SituationTimelineChecks
{
    internal static async Task RunAsync()
    {
        const string first = "The tide had turned.";
        const string encounter = "Nell watched the silent spindle.";
        const string last = "The village charter expired.";
        const string later = "Nell watched the humming spindle.";
        const string changed = "Nell looked at the spindle.";
        const string intervention = "The spindle was now turning backwards.";
        var source = new ImportedBook("estuary.pdf","estuary",2,[
            new(1,"The channel",[new("tide",1,1,first),new("wheel",1,1,encounter),new("charter",1,1,last)]),
            new(2,"The mill",[new("mill",2,2,later)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The estuary","Author","",["Nell"]));
        var owner = draft.Cast.Single(c => c.Name == "Nell").Id;
        var narrator = FullBookCompiler.BaselineId;
        draft = draft with { Scenes = draft.Scenes.Select(s =>
        {
            if (s.Viewpoint == narrator && s.Chapter == 1) return s with
            {
                SituationEvidence=[
                    new("water","Tide","river rhythm",new("tide",first),Stage:"turned"),
                    new("authority","Village charter","custom",new("charter",last),Stage:"expired")]
            };
            if (s.Viewpoint != owner) return s;
            if (s.Chapter == 1) return s with
            {
                InterventionAfter="tide",
                Choices=[new SceneChoice("Reverse the spindle",intervention,"",null,null,"","") { Local=true },..s.Choices],
                SituationEvidence=[new("spindle","Spindle","motion",new("wheel",encounter),Stage:"silent",
                    Updates:[new(0,intervention,Stage:"turning backwards")])]
            };
            return s with { SituationEvidence=[new("spindle","Spindle","motion",new("mill",later),
                Stage:"humming",Wording:new(later,changed))] };
        }).ToList() };
        var root = Directory.CreateTempSubdirectory("numa-situation-timeline-");
        try
        {
            EditionCompiler.Write(root.FullName,"estuary","1.0","The estuary","Author",draft,source,[owner]);
            var book = new BookCatalog(root.FullName).Current("estuary");
            var start = PreviewNavigation.Open(book,book.StartReading("as-source-narrator"));
            var original = book.Scene(start.State.SceneId);
            Check.That(start.State.SituationHistory.Count == 0 && original.SourceSituations.Count == 3,
                "observations bind to the source timeline without seeding unread outcomes");
            var cut = original.Interventions.Single();
            var role = await PreviewNavigation.AdvanceAsync(book,start,cut.ActionId,null,()=>null,intervention:cut.Offset);
            var history = role.State.SituationHistory;
            Check.That(history.Count == 2 && history.Count(r => r.Cause == SituationCause.Source) == 1 &&
                history.All(r => r.Evidence != "charter") && Situations.Visible(book.Book,book.Scene(role.State.SceneId),role.State)
                    .SequenceEqual(["Spindle — silent"]), "only evidence through the cut and this actor's encounter is committed");
            var diverted = await PreviewNavigation.AdvanceAsync(book,role,null,"Reverse the spindle",()=>null);
            var join = book.Scene(role.State.SceneId).Actions.Single(a => a.Id.StartsWith("rejoin-",StringComparison.Ordinal)).Label;
            var returned = await PreviewNavigation.AdvanceAsync(book,diverted,null,join,()=>null);
            var plain = await PreviewNavigation.AdvanceAsync(book,role,null,join,()=>null);
            Check.That(plain.Moments[^1].Text.EndsWith(later,StringComparison.Ordinal) &&
                returned.Moments[^1].Text.EndsWith(changed,StringComparison.Ordinal) &&
                !returned.Moments[^1].Text.Contains("humming"),"a source transition respects the branch's intervening change");
            var saved = JsonSerializer.Deserialize<SavedRun>(JsonSerializer.Serialize(returned))!;
            var next = book.Scene(saved.State.SceneId);
            Check.That(PassageLayout.Current(book.Book,saved).Any(b => b.Text.Contains(changed)) &&
                next.Passage == later && saved.State.SituationHistory.All(r => r.Evidence != "charter"),
                "adapted wording survives reload and the earlier skipped evidence stays private");
            var onward = StoryEngine.Available(book.Book,start.State).First(a => a.To == next.Id);
            var complete = StoryEngine.Apply(book.Book,start.State,onward.Id);
            Check.That(complete.SituationHistory.Count == 3 &&
                Situations.Visible(book.Book,next,complete).Order().SequenceEqual(new[] { "Tide — turned","Village charter — expired" }.Order()),
                "the complete route commits each observation once and respects distinct observers");
            var finished = StoryEngine.Apply(book.Book,complete,StoryEngine.Available(book.Book,complete)
                .First(a => a.To is not null && book.Scene(a.To).Ending && book.Scene(a.To).ViewpointId == narrator).Id);
            Check.That(finished.SituationHistory.Count == 4 && finished.SituationHistory[^1].Evidence == "mill",
                "an undiverged reading follows the next verified state through the end of the source");
        }
        finally { root.Delete(true); }
    }
}
