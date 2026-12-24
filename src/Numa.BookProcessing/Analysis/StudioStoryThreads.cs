using System.Text.Json;
using System.Text.RegularExpressions;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed record ThreadBeat(int Chapter,string Description,StudioEvidence Evidence);
public sealed record ThreadConnection(string FromParagraphId,string ToParagraphId,PreparedTurn Opening,PreparedTurn Followup)
{
    public string? Participant { get; init; }
    public string? FromQuote { get; init; }
    public string? ToQuote { get; init; }
    public CitedHandoff? OpeningHandoff { get; init; }
    public CitedHandoff? FollowupHandoff { get; init; }
    public PreparedExploration? Alternative { get; init; }
}
public sealed record ManuscriptThread(string Id,string Kind,string Title,List<ThreadBeat> Beats)
{
    public ThreadConnection? Connection { get; init; }
}

public static class StudioStoryThreads
{
    private sealed record SourceMoment(int Chapter,int Order,string Id,string Text);
    private sealed record Report(List<ManuscriptThread> Threads);

    // The title describes the complete development and can spoil its outcome. Scene
    // writers receive only what the cited moment already establishes.
    public static string[] At(IEnumerable<ManuscriptThread>? threads,int chapter,IEnumerable<StudioEvidence>? evidence=null)
    {
        var excerpts=evidence?.ToLookup(e=>e.ParagraphId,e=>e.Quote,StringComparer.Ordinal);
        return (threads ?? []).SelectMany(t=>t.Beats.Where(b=>b.Chapter==chapter && (excerpts==null ||
                excerpts[b.Evidence.ParagraphId].Any(q=>q.Contains(b.Evidence.Quote,StringComparison.Ordinal))))
            .Select(b=>$"{t.Kind}: {b.Description}")).Distinct(StringComparer.Ordinal).Take(12).ToArray();
    }

    public static List<string> Problems(List<ManuscriptThread>? threads,ImportedBook source)
    {
        if (threads is null || threads.Count>64) return ["Supply up to 64 source-supported story threads or an empty list."];
        if (threads.Count==0) return [];
        var moments=Index(source);
        var ids=new HashSet<string>(StringComparer.Ordinal);
        var problems=new List<string>();
        foreach (var thread in threads)
        {
            var problem=Problem(thread,moments,ids,minimum:2);
            if (problem!=null) problems.Add(problem);
        }
        return problems;
    }

    public static async Task<List<ManuscriptThread>> AnalyzeAsync(ImportedBook source,IStoryProvider provider,string cacheDirectory,
        IProgress<StudioProgress>? progress=null,CancellationToken token=default,bool requireCompletedAnalysis=false,
        string? baselineSourceHash = null)
    {
        token.ThrowIfCancellationRequested();
        var all=Index(source);
        if (all.Count==0) return [];
        var known=new Dictionary<string,ManuscriptThread>(StringComparer.Ordinal);
        var calls=new StudioModelCalls(provider,Directory.CreateDirectory(cacheDirectory).FullName);
        var batches=source.Chapters.Chunk(6).ToArray();
        var incomplete=0;
        for (var index=0;index<batches.Length;index++)
        {
            token.ThrowIfCancellationRequested();
            var window=batches[index].SelectMany(c=>Excerpts(c,all)).ToArray();
            var supplied=window.ToLookup(p=>p.Id,p=>p.Text,StringComparer.Ordinal);
            var passages=window.Select(p=>new{p.Chapter,p.Id,p.Text}).ToArray();
            var prior=known.Values.OrderByDescending(t=>t.Beats[^1].Chapter).Take(24)
                .Select(t=>new{t.Id,t.Kind,t.Title,first=t.Beats[0].Evidence,start=t.Beats[0].Description,
                    last=t.Beats[^1].Evidence,latest=t.Beats[^1].Description}).ToArray();
            var sha256 = baselineSourceHash ?? source.Sha256;
            object input=new {passages,prior};
            // A non-Latin script can take six bytes per character in the provider JSON.
            while (prior.Length>0 && JsonSerializer.SerializeToUtf8Bytes(input,JsonSerializerOptions.Web).Length>84*1024)
            {
                prior=prior[..^1];
                input=new {passages,prior};
            }
            var legacy = new { Sha256 = sha256, passages, prior };
            var prompt = Prompt;
            // Existing analyses must still compile offline without a second paid request.
            if (!calls.HasCheckpoint("story threads", StoryTask.Reasoning, Prompt, input))
            {
                if (calls.HasCheckpoint("story threads", StoryTask.Reasoning, OriginalPrompt, legacy))
                    input = legacy;
                if (calls.HasCheckpoint("story threads", StoryTask.Reasoning, OriginalPrompt, input))
                    prompt = OriginalPrompt;
            }
            progress?.Report(new("Tracing story threads",index,batches.Length,"Reading changes across the source passages."));
            if (!provider.Enabled && !calls.HasCheckpoint("story threads",StoryTask.Reasoning,prompt,input))
            {
                incomplete++;
                continue;
            }
            try
            {
                Dictionary<string,ManuscriptThread>? revised=null;
                await calls.ReadAsync<Report>("story threads",StoryTask.Reasoning,prompt,input,report=>
                    revised=Merge(known,report,all,supplied),token);
                known=revised!;
            }
            catch (Exception ex) when (ex is InvalidDataException or HttpRequestException or TimeoutException ||
                ex is OperationCanceledException && !token.IsCancellationRequested)
            {
                // Unconfirmed or unavailable interpretations do not block the rest of the book.
                // ReadAsync checkpoints successful, validated batches only.
                incomplete++;
            }
        }
        var threads=known.Values.Where(t=>t.Beats.Count>=2).ToList();
        var detail=$"{threads.Count} source-supported threads.";
        if (incomplete>0) detail+=$" {incomplete} passage groups have no verified analysis yet.";
        progress?.Report(new("Story threads traced",batches.Length,batches.Length,detail));
        if (requireCompletedAnalysis && incomplete > 0)
            throw new InvalidDataException($"Story thread analysis is incomplete for {incomplete} passage group(s). Retry to resume from the verified groups.");
        return threads;
    }

    private static Dictionary<string,SourceMoment> Index(ImportedBook source) =>
        source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(c.Number,p))).Select((v,i)=>
            new SourceMoment(v.Number,i,v.p.Id,v.p.Text)).ToDictionary(s=>s.Id,StringComparer.Ordinal);

    internal static Func<ManuscriptThread, string?> ValidateAgainst(ImportedBook source)
    {
        var index = Index(source);
        return thread => Problem(thread, index, new(StringComparer.Ordinal), minimum: 2);
    }

    private static IEnumerable<SourceMoment> Excerpts(ImportedChapter chapter,IReadOnlyDictionary<string,SourceMoment> all) =>
        Samples(chapter).Select(s => all[s.Id] with { Text=s.Text });

    internal static IEnumerable<SourceSlice> Samples(ImportedChapter chapter)
    {
        var paragraphs=StudioSource.Sample(chapter.Paragraphs,4);
        for (var i=0;i<paragraphs.Length;i++)
        {
            var moment=paragraphs[i];
            var text=moment.Text;
            if(text.Length<=380) { yield return new(moment.Id,text); continue; }
            // First, interior and final paragraphs can be quite long in imported PDFs.
            var slots = paragraphs.Length==1 ? Math.Min(4,(text.Length+379)/380) : paragraphs.Length;
            var first = paragraphs.Length==1 ? 0 : i;
            var last = paragraphs.Length==1 ? slots-1 : i;
            for(var slot=first;slot<=last;slot++)
            {
                var start=(int)((long)(text.Length-380)*slot/Math.Max(1,slots-1));
                if (start>0 && char.IsLowSurrogate(text[start])) start--;
                var end=start+380;
                if (char.IsHighSurrogate(text[end-1])) end--;
                yield return new(moment.Id,text[start..end]);
            }
        }
    }

    private static Dictionary<string,ManuscriptThread> Merge(Dictionary<string,ManuscriptThread> known,Report report,
        Dictionary<string,SourceMoment> all,ILookup<string,string> supplied)
    {
        var result=new Dictionary<string,ManuscriptThread>(known,StringComparer.Ordinal);
        var ids=new HashSet<string>(StringComparer.Ordinal);
        if (report.Threads is null || report.Threads.Count>6) throw new InvalidDataException("Supply at most six developments in this batch.");
        foreach (var update in report.Threads)
        {
            var problem=Problem(update,all,ids,minimum:1,checkConnection:false);
            if (problem!=null) throw new InvalidDataException(problem);
            if (update.Beats.Any(b=>!supplied[b.Evidence.ParagraphId].Any(p=>p.Contains(b.Evidence.Quote,StringComparison.Ordinal))))
                throw new InvalidDataException("A new stage must cite words in a supplied excerpt.");
            known.TryGetValue(update.Id,out var prior);
            var link=MergeConnection(prior?.Connection,update.Connection);
            var merged=update with {Kind=prior?.Kind ?? update.Kind, Title=prior?.Title ?? update.Title,
                Beats=[..prior?.Beats ?? [],..update.Beats],Connection=link};
            var complete=Problem(merged,all,new(StringComparer.Ordinal),minimum:1);
            // A generated alternative is optional. Recheck the entire primary
            // connection independently before accepting a reduced proposal.
            if (complete!=null && link?.Alternative!=null && prior?.Connection?.Alternative==null)
            {
                merged=merged with {Connection=link with {Alternative=null}};
                complete=Problem(merged,all,new(StringComparer.Ordinal),minimum:1);
            }
            if (complete!=null) throw new InvalidDataException(complete);
            if (prior!=null || result.Count<64) result[merged.Id]=merged;
        }
        return result;
    }

    internal static ThreadConnection? MergeConnection(ThreadConnection? prior,ThreadConnection? proposal)
    {
        if (prior==null) return proposal;
        if (prior.Alternative!=null || proposal?.Alternative==null ||
            prior.FromParagraphId!=proposal.FromParagraphId || prior.ToParagraphId!=proposal.ToParagraphId ||
            prior.FromQuote!=proposal.FromQuote || prior.ToQuote!=proposal.ToQuote ||
            prior.Participant!=proposal.Participant) return prior;
        return prior with {Alternative=proposal.Alternative};
    }

    private static bool DistinctTurns(params PreparedTurn[] turns)
    {
        var commands=new List<string>();
        var outcomes=new HashSet<string>(StringComparer.Ordinal);
        foreach (var turn in turns)
        {
            var outcome=StudioSource.Key(turn.Passage);
            if (outcome.Length==0 || !outcomes.Add(outcome)) return false;
            var names=turn.Aliases.Append(turn.Label).ToArray();
            if (names.Any(name=>StudioSource.Key(name).Length==0 ||
                commands.Any(previous=>StudioSource.Key(previous)==StudioSource.Key(name) ||
                    ReaderIntentions.EquivalentCommands(previous,name) ||
                    ReaderIntentions.EquivalentCommands(name,previous)))) return false;
            commands.AddRange(names);
        }
        return true;
    }

    private static string? Problem(ManuscriptThread? thread,IReadOnlyDictionary<string,SourceMoment> moments,
        HashSet<string> ids,int minimum,bool checkConnection=true)
    {
        if (thread is null || !StudioSource.Short(thread.Id,80) || !Regex.IsMatch(thread.Id,@"^[a-z0-9][a-z0-9-]*$") ||
            !ids.Add(thread.Id) || !StudioSource.Short(thread.Kind,80) || !StudioSource.Short(thread.Title,160))
            return "A thread needs a distinct short lowercase identifier, kind and title.";
        if (thread.Beats is null || thread.Beats.Count<minimum || thread.Beats.Count>512)
            return $"Thread {thread.Id} needs {minimum}–512 distinct source stages.";
        var last=-1;
        var previousEnd=0;
        string? previousQuote=null;
        var summaries=new HashSet<string>(StringComparer.Ordinal);
        foreach (var beat in thread.Beats)
        {
            if (beat?.Evidence?.ParagraphId is not {Length:>0} id || !moments.TryGetValue(id,out var moment) ||
                beat.Chapter!=moment.Chapter || moment.Order<last || !StudioSource.Short(beat.Evidence.Quote,240) ||
                !StudioSource.Short(beat.Description,320) ||
                !summaries.Add(StudioSource.Key(beat.Description)))
                return $"Thread {thread.Id} needs distinct chronological stages and an exact quotation from each specified paragraph.";
            var quote=beat.Evidence.Quote;
            var start=moment.Text.IndexOf(quote,StringComparison.Ordinal);
            if(start<0 || moment.Order==last && (start<previousEnd ||
                moment.Text.LastIndexOf(quote,StringComparison.Ordinal)!=start ||
                moment.Text.LastIndexOf(previousQuote!,StringComparison.Ordinal)!=previousEnd-previousQuote!.Length))
                return $"Thread {thread.Id} needs distinct, unambiguous quotations in source order for stages in the same paragraph.";
            last=moment.Order;
            previousEnd=start+quote.Length;
            previousQuote=quote;
        }
        if (checkConnection && thread.Connection is { } connection)
        {
            if (ConnectionBounds(thread) is null || !new PreparedExploration(connection.Opening,connection.Followup).IsValid ||
                connection.Participant is not null && !StudioSource.Short(connection.Participant,120))
                return $"Thread {thread.Id} needs two cited endpoints in order and distinct local choices for its optional connection.";
            if (connection.Alternative is { } other
                ? !other.IsValid || !DistinctTurns(connection.Opening,connection.Followup,other.Opening,other.Followup)
                : !DistinctTurns(connection.Opening,connection.Followup))
                return $"Thread {thread.Id} needs distinct commands and outcomes on each side of its decision.";
        }
        return null;
    }

    public static (int From,int To)? ConnectionBounds(ManuscriptThread thread)
    {
        if (thread.Connection is not {} connection) return null;
        int Find(string id,string? quote)
        {
            var indexes=Enumerable.Range(0,thread.Beats.Count).Where(i=>
                thread.Beats[i].Evidence.ParagraphId==id && (quote==null || thread.Beats[i].Evidence.Quote==quote)).Take(2).ToArray();
            return indexes.Length==1 ? indexes[0] : -1;
        }
        var from=Find(connection.FromParagraphId,connection.FromQuote);
        var to=Find(connection.ToParagraphId,connection.ToQuote);
        return from>=0 && to>from ? (from,to) : null;
    }

    private const string Prompt = OriginalPrompt + "\n" + """
        For an English source, when the same participant could make a different choice at the first
        cited moment and use it at the second, optionally include "alternative" inside "connection".
        It contains "opening" and "followup" with the same label, aliases and passage fields.
        Give each side a distinct immediate observation and a different later action that depends
        on that observation. Keep both grounded in those same excerpts. The alternative must not
        transfer items, change the route, disclose hidden knowledge or require the other choice.
        Omit it when the evidence supports only one path.
        """;

    private const string OriginalPrompt="""
        STUDIO_STORY_THREADS. Read the supplied passages in source order. Identify developments whose state,
        use, stakes or meaning actually changes across the book. Choose a short, descriptive kind freely.
        For example, an invention can change how people work, a custom can stop being observed, a political
        arrangement can change who may enter a place, or conflicting testimony can change the evidence.
        A thread can be personal, collective, material, environmental, or another kind altogether.
        There is no required type or count. An isolated object, repeated word or mood alone is insufficient.
        If there is no supported development, return {"threads":[]}. Do not force an arc or impose a three-act structure.
        Use the current paragraphs for new beats. Reuse an existing prior id for a continuation. A single initial
        stage of a clearly developing situation may be proposed; a lone stage will not appear in the edition.
        In each beat state only what its passage makes apparent then, without hindsight, unspoken motives or later facts.
        Give each beat a paragraph ID and a short verbatim quote. A single paragraph can establish two successive
        changes; cite distinct, non-overlapping phrases in their actual order. Output descriptions, types,
        titles and story prose in the source language. Use lowercase ASCII slug IDs. Limit to six threads per batch.
        Where the source permits an optional act at an early stage and a concrete, earned followup at a later one,
        add a connection with the paragraph IDs of those beats. If a paragraph has multiple stages, include
        fromQuote or toQuote (both when the paragraph is shared) exactly matching the intended beat quotes.
        Supply the participant's source name only when
        the SAME identifiable person could perform both actions there. Each label names a choice, its aliases
        are 1–3 natural reader prompts, and its passage gives a short, immediate outcome in the local voice.
        Preserve agency, chronology, viewpoint and the book's forward path. No new possessions, secrets or
        off-screen changes. Avoid operational directions for harm. Omit the connection if unsupported.
        Return {"threads":[{"id":"...","kind":"...","title":"...","beats":[{"chapter":1,"description":"...",
        "evidence":{"paragraphId":"...","quote":"..."}}],"connection":{"fromParagraphId":"...","toParagraphId":"...",
        "participant":"...","opening":{"label":"...","aliases":["..."],"passage":"..."},
        "followup":{"label":"...","aliases":["..."],"passage":"..."}}}]}.
        """;
}
