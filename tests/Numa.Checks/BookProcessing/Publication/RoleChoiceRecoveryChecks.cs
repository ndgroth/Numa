using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class RoleChoiceRecoveryChecks
{
    internal static async Task RunAsync()
    {
        const string passage="Ada looked at the enamel clock above the bench. One of the numerals was chipped.";
        var source = new ImportedBook("workroom.pdf","test",1,[new(1,"The workroom",[new("opening",1,1,passage)])],[]);
        var draft = FullBookCompiler.CreateDraft(source,new("The workroom","Author","1911",["Ada"])) with {Voice=null};
        var original=draft.Scenes.Single(s=>s.Viewpoint!=FullBookCompiler.BaselineId);
        var folder=Directory.CreateTempSubdirectory("numa-reviewed-choices-");
        try
        {
            var reviewer=new Reviewer();
            var prepared=await FullRoleEnrichment.EnrichAsync(draft,reviewer,folder.FullName,maxAttempts:1);
            var scene=prepared.Scenes.Single(s=>s.Viewpoint==original.Viewpoint);
            var kept=scene.Choices.Single(c=>c.RecoveredFromReview);
            Check.That(reviewer.Calls==3 && !scene.RoleEnriched && scene.Passage==original.Passage &&
                scene.Evidence.SequenceEqual(original.Evidence) && scene.Choices.Take(original.Choices.Count).SequenceEqual(original.Choices) &&
                kept == new SceneChoice("Listen for the tick","The beat was small and even.","",null,null,"","")
                    { RecoveredFromReview = true, ChoiceEvidence = original.Evidence[0] },
                "recovery links the approved label and outcome to the original passage and preserves every forward action");
            var offline=await FullRoleEnrichment.EnrichAsync(draft,reviewer,folder.FullName);
            Check.That(reviewer.Calls==3 && offline.Scenes.Single(s=>s.Viewpoint==original.Viewpoint).Choices.SequenceEqual(scene.Choices),
                "a reviewed subset is a reusable successful checkpoint");
            var directory=Path.Combine(folder.FullName,"edition");
            EditionCompiler.Write(directory,"workroom","1.0","Workroom","Author",prepared,source,[scene.Viewpoint]);
            var edition=StoryPackage.Load(directory);
            var run=edition.StartReading("as-"+scene.Viewpoint);
            var action=StoryEngine.Available(edition.Book,run).Single(a=>a.Label==kept.Label);
            var next=StoryEngine.Apply(edition.Book,run,action.Id);
            Check.That(next.CharacterMemories.Count==run.CharacterMemories.Count && next.PersonalItems.SequenceEqual(run.PersonalItems) &&
                edition.Book.Scenes.Single(s=>s.Id==run.SceneId).Actions.All(a=>a.Label!="Put the clock in my pocket"),
                "approved alternatives cannot bring back a rejected transfer, false discovery or private memory");
            var invalid=await FullRoleEnrichment.EnrichAsync(draft,new Reviewer(invalidIds:true),Path.Combine(folder.FullName,"bad"),maxAttempts:1);
            Check.That(invalid.Scenes.Single(s=>s.Viewpoint==original.Viewpoint)==original,
                "a malformed partial approval leaves the source scene intact");
        }
        finally { folder.Delete(true); }
    }

    private sealed class Reviewer(bool invalidIds=false):IStoryProvider
    {
        public bool Enabled=>true;
        public int Calls;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            Calls++;
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            var scene=data.GetProperty("scenes")[0];
            if (task==StoryTask.Prose)
                return Reply(new { scenes=new[]{new {id=scene.GetProperty("id").GetInt32(),title="A secret fortune",passage="Ada knew of a fortune.",trait="",anchor="focus",
                    choices=new[]{new{label="Listen for the tick",outcome="The beat was small and even.",knowledge="Ada knows of a fortune."},
                        new{label="Put the clock in my pocket",outcome="Ada pocketed the clock.",knowledge=""}}}} });
            if (!prompt.Contains("NUMA_ROLE_CHOICE_REVIEW",StringComparison.Ordinal))
                return Reply(new {approved=Array.Empty<int>(),issues=new[]{new{id=scene.GetProperty("id").GetInt32(),problem="The fortune has no support."}}});
            Check.That(scene.GetProperty("opening").GetString()!.Contains("clock") && !scene.TryGetProperty("earlierDraft",out _) &&
                !scene.GetProperty("choices")[0].TryGetProperty("knowledge",out _),
                "the independent reviewer sees the original opening and exactly the proposed text to retain");
            var approved=scene.GetProperty("choices")[0].GetProperty("id").GetString()!;
            return Reply(new { approved=invalidIds ? new[]{approved,"unoffered"} : [approved] });
        }
        private static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(JsonSerializer.SerializeToElement(value));
    }
}
