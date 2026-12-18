using System.Text.Json;
using Numa.BookStudio;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class VoiceAnalysisChecks
{
    internal static async Task RunAsync()
    {
        var source = new ImportedBook("Crossing.pdf",new string('a',64),36,
            Enumerable.Range(1,36).Select(ch => new ImportedChapter(ch,$"Section {ch}",[new($"p{ch}",ch,ch,
                $"The walker saw Cordelia at the water's edge in section {ch}. There was time enough to wait. “Will you stay?”")])).ToArray(),[]);
        var temp = Directory.CreateTempSubdirectory("numa-voice-check-");
        try
        {
            var provider = new VoiceProvider();
            var analysis = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,provider,temp.FullName);
            Check.That(analysis.Analysis.Method=="OpenRouter" && analysis.Voice.IsValid && provider.Calls==2 && provider.Sections.Count<=12 &&
                provider.Sections.First()==1 && provider.Sections.Last()==36 && provider.Sections.Any(n => n is >=15 and <=22),
                "dedicated analysis and review use bounded, chronologically distributed excerpts");
            Check.That(analysis.Analysis.Evidence.All(e => source.Chapters.Single(c => c.Number==e.Chapter).Paragraphs.Any(p=>
                p.Id==e.Source.ParagraphId && p.Text.Contains(e.Source.Quote))) && analysis.Analysis.Evidence.Select(e=>e.Chapter).Distinct().Count()>=3,
                "private voice evidence resolves to verbatim source at introduction, middle and ending");
            var resumed = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,provider,temp.FullName);
            Check.That(provider.Calls==2 && resumed.Voice.Rhythm==analysis.Voice.Rhythm,"reopening a reviewed manuscript reuses both analysis checkpoints");
            var disabled = new VoiceProvider(enabled:false);
            var cached = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,disabled,temp.FullName);
            Check.That(cached.Analysis.Method=="OpenRouter" && disabled.Calls==0,"reviewed voice remains usable offline");
            var repacked = source with { Sha256=new string('b',64) };
            var reused = await ManuscriptVoiceAnalysis.AnalyzeAsync(repacked,provider,temp.FullName);
            Check.That(provider.Calls==2 && reused.Analysis.Method=="OpenRouter" &&
                reused.Analysis.SourceSha256==repacked.Sha256 && reused.Analysis.Evidence.SequenceEqual(analysis.Analysis.Evidence),
                "identical sampled wording reuses both checkpoints and issues a receipt for the current source");
            var first = source.Chapters[0];
            var paragraph = first.Paragraphs.Single();
            var revision = paragraph with { Text=paragraph.Text.Replace("walker","ferryman",StringComparison.Ordinal) };
            var edited = source with { Sha256=new string('c',64),
                Chapters=[first with { Paragraphs=[revision] },..source.Chapters.Skip(1)] };
            var changed = await ManuscriptVoiceAnalysis.AnalyzeAsync(edited,provider,temp.FullName);
            Check.That(provider.Calls==4 && changed.Analysis.Method=="OpenRouter" &&
                changed.Analysis.SourceSha256==edited.Sha256 &&
                changed.Analysis.Evidence.Any(e=>e.Source.ParagraphId==revision.Id && e.Source.Quote.Contains("ferryman")),
                "editing a sampled paragraph requires fresh analysis and disclosure review with the revised citation");

            var rejected = new VoiceProvider(leak:true);
            var fallback = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,rejected,Path.Combine(temp.FullName,"bad"));
            Check.That(fallback.Analysis.Method=="Local measurements" && fallback.Voice.IsValid && rejected.Calls==2,
                "a source name in public guidance triggers repair and a publishable offline fallback");
            var invalid = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,new VoiceProvider(badCitation:true),Path.Combine(temp.FullName,"invented"));
            Check.That(invalid.Analysis.Method=="Local measurements","an unknown span cannot substantiate the profile");
            var rejectedDirectory = Path.Combine(temp.FullName,"plot");
            var plot = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,new VoiceProvider(failReview:true),rejectedDirectory);
            Check.That(plot.Analysis.Method=="Local measurements","a failed independent disclosure review keeps the proposed wording private");
            var repairedProvider = new VoiceProvider();
            var repaired = await ManuscriptVoiceAnalysis.AnalyzeAsync(source,repairedProvider,rejectedDirectory);
            Check.That(repaired.Analysis.Method=="OpenRouter" && repairedProvider.Calls==2,
                "restarting after rejected voice proposals generates and reviews a fresh profile");
            var only = StudioSections.Select(source,"18");
            var request = new StudioRequest("Crossing","Author","A riverside town",[]) { Voice=analysis.Voice };
            var draft = FullBookCompiler.CreateDraft(only,request) with { VoiceAnalysis=analysis.Analysis };
            var folder = Path.Combine(temp.FullName,"compiled");
            EditionCompiler.Write(folder,"crossing","1.0","Crossing","Author",draft,only,[FullBookCompiler.BaselineId]);
            var book = StoryPackage.Load(folder).Book;
            var publicStyle = JsonSerializer.Serialize(book.NarrativeStyle);
            Check.That(book.NarrativeStyle?.Voice?.Diction==analysis.Voice.Diction && book.NarrativeStyle.GiveTemplate==analysis.Voice.GiveTemplate &&
                !publicStyle.Contains("Cordelia") && !publicStyle.Contains("ParagraphId") &&
                File.ReadAllText(Path.Combine(folder,"authoring","adaptation.json")).Contains("Cordelia"),
                "a partial adaptation reuses the whole-book voice and keeps the evidence inside the editorial dossier");
        }
        finally { temp.Delete(true); }
        Console.WriteLine("Passed manuscript voice sampling, evidence, disclosure review, cache reuse, offline fallback and packaging.");
    }

    internal static JsonElement Answer(string instruction,object input,bool leak=false,bool badCitation=false,bool failReview=false)
    {
        if (instruction.Contains("STUDIO_VOICE_REVIEW",StringComparison.Ordinal))
            return JsonSerializer.SerializeToElement(new {techniqueOnly=!failReview,grounded=true,receiptsMatch=true});
        var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
        var refs = data.GetProperty("paragraphs").EnumerateArray().Select(p=>p.GetProperty("spans")[0].GetProperty("ref").GetString()).ToArray();
        string[] aspects=["stance","rhythm","diction","dialogue","imagery"];
        return JsonSerializer.SerializeToElement(new { profile=new {
            language="English", narrativeStance="Keep the viewpoint near its immediate perceptions.", rhythm="Balance clipped exchanges with longer reflective cadences.",
            diction=leak ? "Describe Cordelia throughout." : "Use plain verbs against more elaborate description.",
            dialogue="Make the pauses in an exchange audible through short turns.", imagery="Let attention settle on an outward detail.",
            guidance=new[]{"Keep changes in register audible between spoken and reported language."},
            giveTemplate="{item} passed to {recipient}."
        },evidence=aspects.Select((aspect,i)=>new{aspect,@ref=badCitation ? "invented" : refs[(refs.Length-1)*i/(aspects.Length-1)]})});
    }

    private sealed class VoiceProvider(bool enabled=true,bool leak=false,bool badCitation=false,bool failReview=false):IStoryProvider
    {
        public bool Enabled=>enabled;
        public int Calls {get;private set;}
        public List<int> Sections {get;private set;}=[];
        public Task<JsonElement?> AskAsync(StoryTask task,string instruction,object input,int maxTokens,CancellationToken cancellationToken=default)
        {
            Check.That(enabled && task==StoryTask.VoiceAnalysis,"voice work uses its dedicated model task and only runs online when enabled");
            Calls++;
            if (!instruction.Contains("STUDIO_VOICE_REVIEW",StringComparison.Ordinal))
                Sections=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web).GetProperty("paragraphs").EnumerateArray()
                    .Select(p=>p.GetProperty("section").GetInt32()).ToList();
            return Task.FromResult<JsonElement?>(Answer(instruction,input,leak,badCitation,failReview));
        }
    }
}
