using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Numa.BookStudio;
using Numa.Web.Services;

namespace Numa.Checks;

internal static class ThemeStudyChecks
{
    private const string First="The repeated request may reflect a lasting disagreement.";
    private const string Second="The immediate circumstances could explain the different answers.";
    private const string Private="Private editorial instructions for the cast.";

    // Read the original in memory. This diagnostic never creates a project,
    // submits passages, writes an edition or prints private manuscript text.
    internal static async Task InspectAsync(string manuscript)
    {
        var source=await ManuscriptImporter.ImportAsync(Path.GetFullPath(manuscript),default,false);
        var areas=LiterarySpecialists.ThemeAreas;
        var targets=LiterarySpecialists.ThemeTargets(source,[],areas.Select(a=>a.Id).ToArray(),default);
        var index=new SceneEvidenceIndex(source);
        Check.That(targets.All(t=>t.EarlierChapter<t.Chapter &&
            index.Locate(t.Pair.Earlier,t.EarlierChapter,out _,out _) &&
            index.Locate(t.Pair.Later,t.Chapter,out _,out _)),
            "each candidate must cite its own section of the selected manuscript");
        Console.WriteLine($"Searched {source.Chapters.Count} sections. Candidate pairs only. No model or interpretation. " +
            $"Additional pairs from question terms {targets.Count(t=>t.Pair.QuestionMatch)}/{targets.Count}.");
        foreach (var area in areas)
        {
            var matches=targets.Where(t=>t.Area==area.Id).ToArray();
            Check.That(matches.Length<=LiterarySpecialists.PairsPerTheme,"bounded targeted comparisons");
            Console.WriteLine($"{area.Label} · "+string.Join(", ",matches.Select(t=>$"{t.EarlierChapter}–{t.Chapter}")
                .DefaultIfEmpty("No pair")));
        }
    }

    internal static async Task RunAsync()
    {
        var root=Directory.CreateTempSubdirectory("numa-theme-study-");
        try
        {
            await using var host=new StudioReviewHost(root);
            var studio=host.Workspace;
            var passages=new[]
            {
                "Inez asked Vero for permission to challenge the order from the superior officer",
                "Inez asked Vero whether the cruel mock trial would prolong the audience's distress",
                "Inez asked Vero whether the adult lovers felt desire or affection for each other",
                "Inez asked Vero if the agreed limit on adult power exchange left her in control",
                "Inez asked Vero whether the ritual touch of the flag reflected fascination or habit",
                "Inez asked Vero whether the leather heels or the latex boots altered her gait",
                "Inez asked Vero how pride and envy had led to regret",
                "Inez asked Vero about the fear she remembered and the routine she had learned",
                "Inez asked Vero about the familiar sound of footsteps and the echo of the bell",
                "Inez asked Vero whether a broken promise had changed trust after a refusal"
            };
            string Chapter(int i)
            {
                var line=passages[(i-1)%10];
                line=i<=10 ? line+" in spring." : i<=20 ? line.Replace("Inez asked Vero","Vero asked Inez")+" in summer." :
                    line+" in winter.";
                return $"# Chapter {i}\n\n{line}";
            }
            await using var manuscript=new MemoryStream(Encoding.UTF8.GetBytes(string.Join("\n\n",
                Enumerable.Range(1,30).Select(Chapter))));
            var project=await studio.ImportAsync(new FormFile(manuscript,0,manuscript.Length,"file","bells.md"),default);
            var id=project.Id;
            var source=studio.Source(id);
            var author=new Reader();
            var critic=new Reader(critic:true);
            var models=new EditorialModels(author,critic);
            var cast=await ManuscriptCast.ReadAsync(source,null,author,root.CreateSubdirectory("cast").FullName,readLiterature:true);
            var draft=FullBookCompiler.CreateDraft(source,new("The bells","Studio","",[]),analysis:cast)
                with {Literary=cast.Literary};
            Check.That(source.Chapters.Count==30 && draft.Literary?.Observations.Count==30 &&
                draft.Literary.Observations.Select(o=>o.Observer).Distinct().Count()==2,
                "the ordinary Markdown and literary import retains both observers");
            var topics=LiterarySpecialists.ThemeAreas.Select(a=>a.Id).ToArray();
            Check.That(topics.Length==10 && project.ThemeSelection==null &&
                (await studio.PrepareThemeStudyAsync(project with {PendingCompleteBook=true},draft,source,models,null,default))
                    .ThemeStudy==null && author.Proposals==0,"the extra study requires an explicit selection");
            Task Save(params string[] selection) => studio.SaveSetupAsync(id,"The bells","Writer","bells","1.0","","",
                themeDisciplines:selection);
            await Check.ThrowsAsync<InvalidDataException>(()=>Save("unknown"),"unknown disciplines cannot start paid reads");
            await Save(topics.Reverse().ToArray());
            project=studio.Project(id);
            Check.That(project.ThemeDisciplines.SequenceEqual(topics) &&
                (await studio.PrepareThemeStudyAsync(project with {PendingCompleteBook=false},draft,source,models,null,default))
                    .ThemeStudy==null && author.Proposals==0,"the settings round trip and partial imports do no extra work");
            var setup=WebUtility.HtmlDecode(await host.GetAsync($"/manuscripts/{id}"));
            Check.That(LiterarySpecialists.ThemeAreas.All(t=>setup.Contains(t.Label)) &&
                setup.Contains("name=\"themeDisciplines\""),"all ten optional disciplines appear in Studio");
            var pending=project with {PendingCompleteBook=true};
            var imported=await studio.PrepareThemeStudyAsync(pending,draft,source,models,null,default);
            var study=imported.ThemeStudy!;
            Check.That(study is {Version:5,Readings:30,Assignments.Count:30,Findings.Count:30} &&
                author.Proposals==30 && critic.Votes==30 && study.Disciplines!.SequenceEqual(topics) &&
                topics.All(id=>study.Assignments.Count(a=>a.Area==id)==3) &&
                topics.Index().All(t=>study.Assignments.Any(a=>a.Area==t.Item &&
                    (a.EarlierChapter-1)%10==t.Index && (a.Chapter-1)%10==t.Index)) &&
                study.Assignments.Any(a=>a.Chapter-a.EarlierChapter>=20) &&
                study.Assignments.Any(a=>a.Pair?.CrossCheck is {} extra && extra.Chapter>a.Chapter) &&
                study.Assignments.Any(a=>a.Pair is {EarlierObserver:"Inez",LaterObserver:"Vero"}) &&
                study.Findings.All(f=>f is {SourceOnly:true,CanGuidePlay:false,Tendency:null}) &&
                study.Findings.Any(f=>f.Decision=="supported") &&
                study.Findings.Any(f=>f is { Area:"authority",Decision:"supported",Assessment.Proposal.Position:"counters" }) &&
                study.Findings.Any(f=>f is { Area:"vice",Decision:"ambiguous",Disputed:false }) &&
                study.Findings.Any(f=>f is { Area:"adaptation",Decision:"ambiguous",Disputed:true }) &&
                study.Findings.Any(f=>f is {Area:"cruelty",Decision:"ambiguous",Resolution:"unresolved"}) &&
                study.Findings.Any(f=>f is {Area:"intimacy",Decision:"withheld"}) &&
                LiterarySpecialists.ThemesValid(imported,source),
                "bounded targeted readings compare distant chapters, changes of observer and distinct independent judgements");
            var roles=draft.Scenes.Select(s=>s.Viewpoint).Distinct().ToArray();
            var book=EditionCompiler.Rehearse(imported,source,roles).Book;
            var compiled=JsonSerializer.Serialize(book);
            Check.That(!compiled.Contains(First) &&
                compiled==JsonSerializer.Serialize(EditionCompiler.Rehearse(draft,source,roles).Book),
                "private comparisons cannot alter the published story or its behaviour");
            var replay=await studio.PrepareThemeStudyAsync(pending,draft,source,StudioModelCalls.CacheOnly,null,default);
            Check.That(replay.ThemeStudy?.Fingerprint==study.Fingerprint,"a cold draft reuses cached comparisons and independent votes");
            var stale=source with {Chapters=source.Chapters.Select(c=>c with { Paragraphs=c.Paragraphs.Select(p=>p with
                { Text="The audience had already left." }).ToArray() }).ToArray()};
            var forged=imported with { ThemeStudy=study with {Findings=study.Findings.Select(f=>f with
                {Interpretation=Private}).ToArray()} };
            Check.That(!LiterarySpecialists.ThemesValid(imported,stale) && !LiterarySpecialists.ThemesValid(forged,source),
                "source and evidence integrity checks reject stale and modified interpretations");
            var saved=project with { Draft="study" };
            async Task Store(StudioDraft copy) => await File.WriteAllBytesAsync(studio.DraftPath(saved),
                JsonSerializer.SerializeToUtf8Bytes(copy,StudioWorkspace.Json));
            await File.WriteAllBytesAsync(Path.Combine(studio.Folder(id),"project.json"),
                JsonSerializer.SerializeToUtf8Bytes(saved,StudioWorkspace.Json));
            await Store(imported);
            async Task<string> View() => WebUtility.HtmlDecode(await host.GetAsync(
                $"/manuscripts/{id}/review?tab=editorial&editorialView=cruelty"));
            var page=await View();
            var finding=study.Findings.First(f=>f.Area=="cruelty");
            Check.That(page.Contains("Theme readings") && page.Contains("Ambiguous reading") && page.Contains(First) &&
                page.Contains("Question tested") && page.Contains("Independent assessment") && page.Contains("Related encounter") &&
                page.Contains(Second) && page.Contains(finding.Earlier.Quote) && page.Contains(finding.Later.Quote) &&
                page.Contains("Earlier observer") && page.Contains("Later observer") && page.Contains("tab=themes") &&
                !page.Contains("Possible response") && !page.Contains(study.Fingerprint),
                "the specialist filter shows supporting passages, perspectives and a private route to editorial review");
            var linked=WebUtility.HtmlDecode(await host.GetAsync($"/manuscripts/{id}/review?tab=themes"));
            Check.That(linked.Contains("AI comparisons reviewed") && linked.Contains(First) && linked.Contains(Second),
                "the themes and relationships workspace receives both private interpretations");
            await Store(forged);
            page=await View();
            Check.That(page.Contains("hidden a theme review") && !page.Contains(Private),"a stale review stays hidden in Studio");
            await Save("embodiment");
            var narrow=await studio.PrepareThemeStudyAsync(studio.Project(id) with {PendingCompleteBook=true},
                imported,source,models,null,default);
            Check.That(narrow.ThemeStudy is { Readings:3,Disciplines:["embodiment"] } &&
                author.Proposals==30 && critic.Votes==30,"changing the selection retains only matching cached reviews");
            await RejectionsAsync(root,source,draft);
            await CheckEvidenceAsync(imported,source);
            Console.WriteLine("Passed 10 optional theme specialists on a 30-section import, independent review, privacy, replay and Studio filters.");
        }
        finally {root.Delete(true);}
    }

    private static async Task RejectionsAsync(DirectoryInfo root,ImportedBook source,StudioDraft draft)
    {
        var noMatch=ManuscriptImporter.ImportMarkdown(Encoding.UTF8.GetBytes(
            "# Chapter 1\n\nThe leather map case was empty.\n\n# Chapter 2\n\nThe leather map case held a chart."),
            "chart.md",default);
        var targets=LiterarySpecialists.ThemeTargets(noMatch,[],["embodiment","fetishism","dominance"],default);
        Check.That(targets is [{Area:"embodiment"}],"material alone nominates no fetish or power dynamic");
        var correction=ManuscriptImporter.ImportMarkdown(Encoding.UTF8.GetBytes(
            "# Chapter 1\n\nJanine ordered a newspaper removed.\n\n# Chapter 2\n\nJanine lost her case in court."),
            "injunction.md",default);
        Check.That(LiterarySpecialists.ThemeTargets(correction,[],["authority","fetishism"],default) is
            [{Area:"authority",Pair.QuestionMatch:true}],
            "a word form in the editorial question leads to a later correction without assigning every topic to a name");
        var unrelated=ManuscriptImporter.ImportMarkdown(Encoding.UTF8.GetBytes(
            "# Chapter 1\n\nJanine checked a chart.\n\n# Chapter 2\n\nJanine shut the window."),
            "rain.md",default);
        Check.That(LiterarySpecialists.ThemeTargets(unrelated,[],["authority","dominance","embodiment"],default).Count==0,
            "a recurring actor alone is insufficient to suggest a comparison");
        var notes=noMatch.Chapters.Select(c=>new LiteraryObservation(c.Number,new(c.Paragraphs.Single().Id,
            c.Paragraphs.Single().Text),"object","source","A routine navigational tool.",[],null,2)).ToArray();
        var plain=noMatch with { Chapters=noMatch.Chapters.Select(c=>c with { Paragraphs=c.Paragraphs.Select(p=>
            p with {Text=p.Text.Replace("leather","silrath")}).ToArray() }).ToArray() };
        var associated=notes.Select(o=>o with {Evidence=o.Evidence with {Quote=o.Evidence.Quote.Replace("leather","silrath")}}).ToArray();
        Check.That(LiterarySpecialists.ThemeTargets(plain,associated,["embodiment"],default) is
            [{Pair.Earlier.Quote:var cue}] && cue.Contains("silrath"),
            "a book's unfamiliar repeated material can nominate an object through its cited observations");
        foreach (var mode in new[]{"invented","tendency","duplicate","decline","uncited","fabricated-subject"})
        {
            var reviewer=new Reader(critic:true);
            var result=await LiterarySpecialists.PrepareThemesAsync(draft,source,
                new EditorialModels(new Reader(mode:mode),reviewer),root.CreateSubdirectory(mode).FullName,null,default,
                ["boundaries"]);
            Check.That(result.ThemeStudy is {Readings:3,Findings.Count:0} && reviewer.Votes==0 &&
                LiterarySpecialists.ThemesValid(result,source),
                $"unsupported theme proposals cannot advance to a judgement or behaviour ({mode})");
        }
    }

    private static async Task CheckEvidenceAsync(StudioDraft draft,ImportedBook source)
    {
        var study=draft.ThemeStudy!;
        var damaged=study with {Fingerprint="",Assignments=study.Assignments!.Select(a=>
            a.Pair?.CrossCheck is {} related ? a with {Pair=a.Pair with {CrossCheck=related with
                {Evidence=related.Evidence with {Quote="A later account from a different source."}}}} : a).ToArray()};
        Check.That(!LiterarySpecialists.ThemesValid(draft with {ThemeStudy=damaged with
                {Fingerprint=ManuscriptCast.Hash(damaged)}},source),"a mismatched third passage invalidates the dependent review");
        bool Valid(int version,Func<SpecialistFinding,SpecialistFinding> edit)
        {
            var changed=study with {Version=version,Findings=study.Findings.Select(edit).ToArray(),Fingerprint="",
                Assignments=version>=5 ? study.Assignments : study.Assignments!.Select(a=>a with
                    {Pair=a.Pair! with {CrossCheck=null}}).ToArray()};
            return LiterarySpecialists.ThemesValid(draft with {ThemeStudy=changed with
                {Fingerprint=ManuscriptCast.Hash(changed)}},source);
        }
        Check.That(Valid(3,f=>f with {Assessment=null}) &&
            Valid(4,f=>f with {Assessment=new(f.Assessment!.Proposal with {EarlierCue=null,Basis=null},
                f.Assessment.Review with {EarlierCue=null,Basis=null})}) &&
            !Valid(5,f=>f with {Assessment=null}) &&
            !Valid(5,f=>f with {Assessment=f.Assessment! with {Review=f.Assessment.Review with {EarlierCue="This never happened"}}}) &&
            !Valid(5,f=>f.Decision=="supported" ? f with {Assessment=f.Assessment! with
                {Proposal=f.Assessment.Proposal with {Subject="Vero"}}} : f),
            "older studies remain readable, while fabricated cues, mismatched subjects and absent votes cannot earn support");
        foreach (var example in await EditorialTrial.ThemeExamplesAsync())
        {
            var targets=LiterarySpecialists.ThemeTargets(example.Source,[],[example.Area],default);
            Check.That(targets is [var pair] && pair.Pair.Earlier.Quote.Contains(example.Subject) &&
                pair.Pair.Later.Quote.Contains(example.Subject),
                $"a proposed {example.Area} {example.Label} reference is retrievable with a common subject");
        }
    }

    private sealed class Reader(bool critic=false,string mode="") : IStoryProvider
    {
        public bool Enabled=>true;
        public int Proposals,Votes;
        public Task<JsonElement?> AskAsync(StoryTask task,string prompt,object input,int maxTokens,CancellationToken token=default)
        {
            static Task<JsonElement?> Reply(object value)=>Task.FromResult<JsonElement?>(
                JsonSerializer.SerializeToElement(value,JsonSerializerOptions.Web));
            var data=JsonSerializer.SerializeToElement(input,JsonSerializerOptions.Web);
            if (prompt.Contains("NUMA_LITERARY_READING_V1"))
            {
                var text=data.GetProperty("paragraphs")[0].GetProperty("text").GetString()!;
                string observer=text.Split(' ')[0];
                return Reply(new { people=Array.Empty<string>(),observations=new[]{new {paragraph=1,
                    quote=text.TrimEnd('.'),kind="relationship",basis="source",summary=Private,
                    people=new[]{"Inez","Vero"},observer,importance=2}} });
            }
            var pair=data;
            var area=pair.GetProperty("area").GetString();
            Check.That(maxTokens<=640 && !data.GetRawText().Contains(Private) && !data.GetRawText().Contains("paragraphId") &&
                prompt.Contains(LiterarySpecialists.ThemeAreas.Single(t=>t.Id==area).Label),
                "each specialist sees the right lens and no private summaries or source identifiers");
            var assessment=new {subject=critic && area=="adaptation" ? "Vero" : "Inez",earlier=1,later=1,basis="direct",answer=area switch
            {
                "cruelty" when critic=>"unknown","intimacy" when critic=>"unrelated",
                "authority"=>"no","vice"=>"unknown",_=>"yes"
            }};
            if (!critic)
            {
                Proposals++;
                if (mode=="decline") assessment=assessment with {answer="unrelated"};
                if (mode=="uncited") assessment=assessment with {earlier=99};
                if (mode=="fabricated-subject") assessment=assessment with {subject="Arden"};
                if (mode=="tendency") return Reply(new {assessment,interpretation=First,alternative=Second,
                    request="none",tendency="distance"});
                return Reply(new {assessment,interpretation=mode=="invented" ? "A debt of 599 coins." : First,
                    alternative=mode=="duplicate" ? First : Second,request="none"});
            }
            Votes++;
            Check.That(!data.TryGetProperty("proposal",out _) && !data.GetRawText().Contains("tendency") &&
                !data.GetRawText().Contains(First) && !data.GetRawText().Contains(Second),
                "the independent reader sees neither proposed explanation, nor any earlier vote or behaviour");
            return Reply(new {assessment,
                reason="The questions recur when the speakers change places."});
        }
    }
}
