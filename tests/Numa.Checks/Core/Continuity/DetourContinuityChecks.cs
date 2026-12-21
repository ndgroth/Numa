using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class DetourContinuityChecks
{
    internal static async Task RunAsync()
    {
        var temp = Directory.CreateTempSubdirectory("numa-held-prop-");
        try { await CheckAsync(temp.FullName); }
        finally { temp.Delete(recursive: true); }
    }

    private static async Task CheckAsync(string directory)
    {
        const string source = "Ada held the cardboard label by its good corner. The crease through the blue four caught under her thumb but would not flatten.";
        var book = VoiceReadingChecks.Build(directory,source,"The narrator’s account").Current("station-at-dawn");
        var state = book.StartReading(null);
        var secret = new PersonalItem(Guid.NewGuid(),"sealed account slip","engineer-chen",state.SceneId);
        var ruler = new PersonalItem(Guid.NewGuid(),"ruler",null,state.SceneId) { Placement = new("scene:flight-deck","console","on") };
        var hidden = new PersonalItem(Guid.NewGuid(),"buried receipt",null,state.SceneId) { Placement = new("scene:flight-deck","console","in") };
        var start = PreviewNavigation.Open(book, state with { PersonalItems = [secret, ruler, hidden] });
        using var provider = new ProviderStub();
        using var http = new HttpClient(provider);
        var (writer, _) = ProviderStub.Services(http,true);
        const string bad = "Ada set the label down on the desk, print side up.";
        const string good = "The rain paused, then resumed at the far end of the roof.";
        const string request = "Stand still and listen for rain";
        static string Reply(string passage, string outcome = "The downpipe rattled.", string[]? changes = null) =>
            JsonSerializer.Serialize(new { accepted = true, title = "Listen here", location = "Under the roof", passage, objectChanges = changes ?? [],
                choices = new[]{ new { label="Listen for the next drop",outcome },new{label="Wait for the quiet",outcome="The patter stops."} } });
        var reviews = 0;
        var verdict = """{"opening":true,"choices":[true,true]}""";
        Func<string,JsonElement,string> propose = (instruction,input) =>
        {
            var frame = input.GetProperty("physical");
            Check.That(input.GetProperty("location").ValueKind == JsonValueKind.Null &&
                frame.GetProperty("sourceHoldings").EnumerateArray().Any(x => x.GetString()!.Contains("cardboard label")) &&
                frame.GetProperty("visiblePlacements").GetRawText().Contains("ruler") &&
                !input.GetRawText().Contains(secret.Name) && !input.GetRawText().Contains(hidden.Name),
                "the prose call receives source custody and only observable placements");
            return instruction.Contains("earlier draft", StringComparison.Ordinal) ? Reply(good) : Reply(bad);
        };
        provider.Reply = (instruction,input) =>
        {
            if (!input.TryGetProperty("context", out _)) return propose(instruction,input);
            Check.That(provider.LastModel=="test/reasoning" && !input.GetRawText().Contains(secret.Name) &&
                !input.GetRawText().Contains(hidden.Name), "independent review receives only observable context");
            reviews++;
            return verdict;
        };
        int Drafts() => provider.Calls - reviews;
        var run = await PreviewNavigation.AdvanceAsync(book,start,null,request,()=>writer);
        Check.That(Drafts() == 2 && reviews == 1 && run.Moments[^1].Text == good && run.State.Revision == 1 &&
            run.State.PersonalItems.SequenceEqual(start.State.PersonalItems), "a spurious transfer of Ada's manuscript-only label is replaced before the turn is saved");
        propose = (_,_) => Reply(good, "The label remained on the desk.");
        await Check.ThrowsAsync<InvalidOperationException>(() => PreviewNavigation.AdvanceAsync(book,start,null,request,()=>writer),
            "an unsupported new position in a follow-up is declined when one repair also fails");
        Check.That(Drafts() == 4 && reviews == 1 && start.State.Revision == 0, "continuity repair is bounded and an unsuccessful proposal commits no turn");
        propose = (_,_) => Reply("“Did you put the label on the desk?”");
        await PreviewNavigation.AdvanceAsync(book,start,null,"Ask a question about the label",()=>writer);
        Check.That(Drafts() == 5 && reviews == 2, "a character can ask a question about a possible placement without a rewrite");

        propose = (_,input) => Reply(input.GetProperty("request").ValueKind == JsonValueKind.Null ? "The first drain falls silent." : good);
        run = await PreviewNavigation.AdvanceAsync(book,run,"detour-0",null,()=>writer);
        run = await PreviewNavigation.AdvanceAsync(book,run,"detour-0",null,()=>writer);
        var viaButton = await PreviewNavigation.AdvanceAsync(book,run,"studio-return-to-story",null,
            ()=>throw new InvalidOperationException("Returning by button should reuse the edition."));
        Check.That(viaButton.Moments[^1].OfferedDetour==null && viaButton.Moments[^1].Detour==null &&
            Drafts()==5 && reviews==2,"returning by button never makes an implicit follow-up request");
        run = await PreviewNavigation.AdvanceAsync(book,run,null,"return",()=>writer);
        Check.That(Drafts() == 6 && reviews == 3 && run.Moments[^1].OfferedDetour?.Passage == "The first drain falls silent." &&
            run.Moments[^1].Menu!.Any(c => c.Id == ReaderDetours.FollowDetour), "return from two genuinely new turns can earn a contextual offer in a profiled book");
        var frDir = Directory.CreateDirectory(Path.Combine(directory,"fr")).FullName;
        var french = VoiceReadingChecks.Build(frDir,"Ada tenait une étiquette cartonnée du bout des doigts.").Current("station-at-dawn");
        var frenchStart = PreviewNavigation.Open(french,french.StartReading(null));
        propose = (prompt,_) => Reply(prompt.Contains("earlier draft") ? "Elle entendit la pluie." : "Ada posa l’étiquette sur le bureau.");
        var frenchRun = await PreviewNavigation.AdvanceAsync(french,frenchStart,null,"Écouter la pluie",()=>writer);
        Check.That(frenchRun.Moments[^1].Text == "Elle entendit la pluie." && Drafts() == 8,
            "a misplaced source-held object is detected with French source and prose");
        propose = (prompt,_) => prompt.Contains("omitted a usable", StringComparison.Ordinal) ? Reply(good) : Reply(good).Replace(",\"objectChanges\":[]", "");
        var repaired = await writer.ImagineDetourAsync(book,start,request);
        Check.That(repaired?.Passage == good && Drafts() == 10, "one targeted repair fixes a missing continuity declaration");
        propose = (prompt,_) => prompt.Contains("metadata for the location", StringComparison.Ordinal) ? Reply(good) :
            Reply(good).Replace("Under the roof","The narrator's account");
        repaired = await writer.ImagineDetourAsync(book,start,request);
        Check.That(repaired?.Location == "Under the roof" && Drafts() == 12, "a narrative placeholder is corrected before a physical place is saved");
        propose = (_,_) => """{"accepted":false}""";
        Check.That(await writer.ImagineDetourAsync(book,start,request) is null && Drafts() == 13 && reviews == 6,
            "a genuine decline never triggers a repair");

        propose = (_,_) => Reply(good, "The door swung inward. She stepped into the passage.");
        verdict = """{"opening":true,"choices":[false,true]}""";
        var filtered = await PreviewNavigation.AdvanceAsync(book,start,null,request,()=>writer);
        Check.That(filtered.Moments[^1].Detour?.Choices.Single().Label=="Wait for the quiet",
            "an unreported physical change is removed from the stored choices while its safe sibling remains");
        var played = await PreviewNavigation.AdvanceAsync(book,filtered,"detour-0",null,()=>null);
        Check.That(played.Moments[^1].Text == "The patter stops." &&
            played.State.CharacterMemories.All(m=>!m.Item.Contains("door swung")),
            "the filtered index records only the reviewed outcome in memory");
        verdict = """{"opening":false,"choices":[true,true]}""";
        Check.That(await writer.ImagineDetourAsync(book,start,request) is null && Drafts()==16 && reviews==9,
            "a rejected opening is never offered, including after one failed rewrite");
        verdict = """{"opening":true,"choices":[true]}""";
        Check.That(await writer.ImagineDetourAsync(book,start,request) is null && Drafts()==17 && reviews==10,
            "a partial review approves nothing and does not trigger a rewrite");
    }
}
