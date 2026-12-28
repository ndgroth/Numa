using Numa.BookStudio;
using System.Text;
using System.Text.Json;

namespace Numa.Checks;

internal static partial class PerspectiveEvaluation
{
    internal static async Task RunAsync()
    {
        const string privateNote = "Private interpretation of the witness.";
        const string topic = "copper key";
        const string prose = """
            # The lock

            ## Chapter 1: Arrival

            Nela recognized the copper key.

            Nela told Ivo about the copper key while Kai watched.

            Ivo heard Nela mention the copper key.

            Kai wanted the copper key.

            Nela suspected the copper key had been copied.

            Kai recognized the copper key beside the brass ring.

            Kai believed the copper key belonged to him.

            ## Chapter 2: Morning

            Sumi decided to return the copper key.

            Kai waited by the door.

            Kai waited by the door.
            """;
        var source = ManuscriptImporter.ImportMarkdown(Encoding.UTF8.GetBytes(prose),"lock.md",default);
        var lines = source.Chapters[0].Paragraphs;
        StudioEvidence Cite(int i) => new(lines[i].Id,lines[i].Text);
        var windows = StudioSource.Windows(source).Count();
        string[] observers = ["Nela","Nela","Kai","Kai","Nela","Kai","Kai"];
        var reading = new LiteraryReading(1,source.Sha256,windows,windows,
            source.Chapters.SelectMany(c => c.Paragraphs).Sum(p => (long)p.Text.Length),
            observers.Select((name,i) => new LiteraryObservation(1,Cite(i),"revelation","source",
                privateNote,["Nela","Ivo","Kai"],name,3)).ToArray());
        CharacterFinding Finding(int i,string aspect,string kind,string? toward=null,string subject=topic) =>
            new(1,aspect,"source",privateNote,toward,true,Cite(i),null)
                { Perspective=new(kind,subject,lines[i].Text) };
        CharacterStudy Study(params CharacterFinding[] rows) =>
            new(CharacterStudies.PerspectiveVersion,lines.Count,lines.Count,rows);
        var draft = new StudioDraft(new("Now","Room",[],[],[]),[
            new("n","Nela",["Nell"],"","",privateNote,[])
            {
                Study=Study(Finding(0,"knowledge","knows"),Finding(1,"disclosure","tells","k"),
                    Finding(4,"belief","believes"))
            },
            new("i","Ivo",["the visitor"],"","",privateNote,[]),
            new("k","Kai",["the visitor"],"","",privateNote,[])
            {
                Study=Study(Finding(2,"disclosure","heard","n"),Finding(5,"knowledge","knows",subject:"brass ring"),
                    Finding(6,"belief","believes"))
            }
        ],[]) { Literary=reading };
        var first = new Expectation(1,lines[0].Text,"Nell","knows",topic,true);
        var key = new Key(1,source.Sha256.ToLowerInvariant(),[
            first,
            new(1,lines[1].Text,"Nela","tells",topic,true,"Ivo"),
            new(1,lines[1].Text,"Nela","tells",topic,false,"Kai"),
            new(1,lines[2].Text,"Ivo","heard",topic,true,"Nela"),
            new(1,lines[3].Text,"Kai","intends",topic,true),
            new(1,lines[4].Text,"Nela","suspects",topic,true),
            new(1,lines[5].Text,"Kai","knows",topic,true),
            new(2,source.Chapters[1].Paragraphs[0].Text,"Sumi","intends",topic,true),
            new(1,lines[0].Text,"Nela","believes",topic,false)
        ]);
        var result = Score(source,draft,key);
        Check.That(result.Rows.SequenceEqual([Outcome.Found,Outcome.WrongCounterpart,Outcome.FalsePositive,
            Outcome.WrongObserver,Outcome.MissingStudy,Outcome.DifferentKind,Outcome.DifferentTopic,
            Outcome.MissingCitation,Outcome.Rejected]) && result.Unlabelled == 4,
            "an editor key distinguishes wrong speaker, wrong counterpart, unreviewed claims and missed evidence");
        var summary = result.Summary();
        Check.That(summary.Contains("1/7") && summary.Contains("1/2") &&
            !new[] { privateNote,topic,"Kai","Nela","Sumi" }.Any(summary.Contains),
            "the score reports counts and row numbers without manuscript or editorial text");
        var noControl = Score(source,draft,key with { Expectations=[first] });
        var unidentified = reading with
        {
            Observations=reading.Observations.Select((o,i) => i == 3 ? o with { Observer=null } : o).ToArray()
        };
        Check.That(Score(source,draft with { Literary=unidentified },key).Rows[4] == Outcome.MissingObserver,
            "a quotation found without an identified observer is distinct from an omitted study finding");
        Check.That(noControl.Rows is [Outcome.Found] && noControl.Unlabelled == 5 &&
            !noControl.Summary().Contains("0/0"),"an incomplete key never condemns unlabelled observations");
        void Reject(Key changed) => Check.Throws<InvalidDataException>(() => Score(source,draft,changed),
            "reject an invalid or ambiguous review key");
        Reject(key with { Version=2 });
        Reject(key with { SourceHash=new string('a',64) });
        Reject(key with { Expectations=[first,first with { Observer="Nela",Supported=false }] });
        foreach (var invalid in new[]
        {
            first with { Chapter=2 }, first with { ParagraphId=lines[1].Id }, first with { Quote="Nela stole the copper key." },
            first with { Observer="Nobody" }, first with { Observer="the visitor" },
            first with { Kind="tells" }, first with { Kind="wrong" },
            first with { Kind="heard",Toward="Nela" }, first with { Toward="Ivo" }, first with { Topic="secret" },
            new Expectation(2,"Kai waited by the door.","Kai","intends","door",true)
        }) Reject(key with { Expectations=[invalid] });
        var repeated = source.Chapters[1].Paragraphs[1];
        var cited = new Expectation(2,repeated.Text,"Kai","intends","door",true,ParagraphId:repeated.Id);
        Check.That(Score(source,draft,key with { Expectations=[cited] }).Rows is [Outcome.MissingCitation],
            "an exact paragraph reference can disambiguate repeated words");
        Check.Throws<InvalidDataException>(() => Score(source,draft with
            { Literary=reading with { SourceHash=new string('0',64) } },key),"a stale draft cannot be scored");

        var directory = Directory.CreateTempSubdirectory("numa-perspective-score-");
        try
        {
            var manuscript = Path.Combine(directory.FullName,"lock.md");
            var adaptation = Path.Combine(directory.FullName,"adaptation.json");
            var answerKey = Path.Combine(directory.FullName,"answers.json");
            await File.WriteAllTextAsync(manuscript,prose);
            await File.WriteAllBytesAsync(adaptation,JsonSerializer.SerializeToUtf8Bytes(draft,StudioWorkspace.Json));
            await File.WriteAllBytesAsync(answerKey,JsonSerializer.SerializeToUtf8Bytes(key,JsonSerializerOptions.Web));
            Console.WriteLine("Synthetic scoring fixture with deliberate attribution errors and unsupported findings.");
            await ReportAsync(manuscript,adaptation,answerKey);

            var generated = FullBookCompiler.CreateDraft(source,new("The lock","Writer","",["Nela"]));
            var profiled = generated with
            {
                Literary=reading,
                Cast=generated.Cast.Select(c => c.Name == "Nela"
                    ? c with { Study=Study(Finding(0,"knowledge","knows")) } : c).ToList()
            };
            string edition = Path.Combine(directory.FullName,"edition");
            EditionCompiler.Write(edition,"lock","1.0","The lock","Writer",profiled,source,
                [profiled.Cast.Single(c => c.Name == "Nela").Id]);
            var manifest = Path.Combine(edition,"authoring","adaptation.json");
            var publishedKey = key with { Expectations=[first with { Observer="Nela" }] };
            await File.WriteAllBytesAsync(answerKey,JsonSerializer.SerializeToUtf8Bytes(publishedKey,JsonSerializerOptions.Web));
            Check.That((await EvaluateFileAsync(manuscript,manifest,answerKey)).Rows is [Outcome.Found],
                "the private manifest emitted by the compiler retains a finding with omitted optional fields");
            foreach (var (version,hash) in new[] { (2,source.Sha256),(1,new string('0',64)) })
            {
                await File.WriteAllBytesAsync(adaptation,JsonSerializer.SerializeToUtf8Bytes(
                    new { formatVersion=version,sha256=hash,draft=profiled },JsonSerializerOptions.Web));
                await Check.ThrowsAsync<InvalidDataException>(() => ReportAsync(manuscript,adaptation,answerKey),
                    "the envelope version and hash must match even when the nested study is valid");
            }
            await File.AppendAllTextAsync(manuscript,"\n");
            await Check.ThrowsAsync<InvalidDataException>(() => ReportAsync(manuscript,manifest,answerKey),
                "a changed manuscript requires a new key even when the visible prose stays the same");
        }
        finally { directory.Delete(recursive:true); }
        Console.WriteLine("Passed private perspective scoring, attribution, unsupported controls and source verification.");
    }
}
