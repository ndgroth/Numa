using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

// Before interpreting the manuscript, look for missed source evidence. Later
// character studies have their own process for rereading attributed moments.
internal static class EvidenceGaps
{
    private const int BatchLimit = 8;
    private const int NameLimit = 32;
    private sealed record Gap(int Chapter,string Paragraph,string Text,string? Person,bool Empty);
    private sealed record Pick(int Entry,string Quote,string Kind);
    private sealed record Selections(List<Pick> Picks);
    private sealed record Check(int Entry,string Kind,string? Person = null);
    private sealed record Checks(List<Check> Accepted);
    private static readonly string Kinds = string.Join(", ",LiteraryCue.Kinds);
    private static readonly string Read = $$"""
        NUMA_EVIDENCE_GAPS. Read each numbered source excerpt for a significant missed event, action,
        statement or detail. If a person is supplied, choose their directly depicted action, including
        their exact name. Omit mentions, uncertain identity, thoughts inferred from conduct and mere
        presence. Treat a claim as evidence only of what was said. Omit unsupported or incomplete cases.
        Copy one short continuous quote verbatim from that entry, 8 to 240 characters. Use one of
        {{Kinds}}. Return {"picks":[{"entry":1,"quote":"exact wording","kind":"event"}]}.
        One choice per entry at most. An empty array is valid.
        """;
    private static readonly string Verify = $$"""
        NUMA_EVIDENCE_CHECK. Check each numbered quote against its own surrounding text.
        Classify the direct source evidence independently using one of {{Kinds}}.
        Omit speculative or insignificant details, misleading fragments and quotes that lose a negation,
        condition, attribution or distinction between a report and a fact. For a character action, copy
        the exact name of the one person clearly performing it in the quotation. Omit uncertain cases.
        Use null for an impersonal event. Do not infer a listener, motive or private belief.
        Return {"accepted":[{"entry":1,"kind":"event","person":null}]} using only the supplied entry IDs.
        An empty array is valid. Omission declines the quotation.
        """;

    internal static async Task<LiteraryReading> RevisitAsync(ImportedBook source,LiteraryReading reading,
        IStoryProvider provider,string cache,IProgress<StudioProgress>? progress,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (LiteraryAnalysis.Problems(reading,source) is [var fault,..]) throw new InvalidDataException(fault);
        // Never resubmit previously adjudicated material.
        if (reading.Assessment != null || reading.WholeBook != null || reading.Reviews.Count != 0 ||
            reading.Comparisons.Count != 0 || reading.Influence != null || reading.Outlook != null) return reading;
        var gaps = Select(source,reading,token);
        if (gaps.Length == 0) return reading;
        var reader = new StudioModelCalls(LiteraryAnalysis.Extractor(provider),Directory.CreateDirectory(cache).FullName);
        var critic = new StudioModelCalls(LiteraryAnalysis.Critic(provider),cache);
        var added = new List<LiteraryObservation>();
        int rejected = 0, filled = 0;
        var chapters = source.Chapters.ToDictionary(c => c.Number);
        foreach (var (index,batch) in gaps.Chunk(BatchLimit).Index())
        {
            token.ThrowIfCancellationRequested();
            progress?.Report(new("Checking overlooked evidence",index*BatchLimit,gaps.Length,
                "Rereading uncited passages and checking the original wording."));
            var entries = batch.Select((g,i) => new { entry=i+1,g.Chapter,g.Text,g.Person }).ToArray();
            try
            {
                var response = await reader.ReadAsync<Selections>("missed evidence",StoryTask.Reasoning,Read,
                    new { source.Sha256,entries },result =>
                    {
                        if (result.Picks is not { Count: <= BatchLimit } || result.Picks.Any(p => p == null))
                            throw new InvalidDataException("Choose up to eight numbered excerpts.");
                    },token,maxTokens:1200,singleAttempt:true,structured:true);
                var picks = response.Picks.GroupBy(p => p.Entry)
                    .Where(g => g.Count()==1 && g.Key>=1 && g.Key<=batch.Length)
                    .Select(g => g.Single()).Where(p => Grounded(batch[p.Entry-1],p,chapters)).ToArray();
                rejected += response.Picks.Count-picks.Length;
                if (picks.Length == 0) continue;

                // Withhold the proposed category and actor from the critic.
                // Keep the original entry numbers even after dropping rows.
                var excerpts = picks.Select(p => new { p.Entry,p.Quote,batch[p.Entry-1].Text }).ToArray();
                var review = await critic.ReadAsync<Checks>("missed evidence review",StoryTask.Reasoning,Verify,
                    new { source.Sha256,excerpts },result =>
                    {
                        if (result.Accepted is not { Count: <= BatchLimit } || result.Accepted.Any(a => a == null))
                            throw new InvalidDataException("Verify up to eight numbered excerpts.");
                    },token,maxTokens:640,singleAttempt:true,structured:true);
                var checks = review.Accepted.ToLookup(c => c.Entry);
                rejected += review.Accepted.Count(c => !picks.Any(p => p.Entry==c.Entry));
                foreach (var p in picks)
                {
                    if (!checks.Contains(p.Entry)) continue;
                    var gap = batch[p.Entry-1];
                    if (checks[p.Entry].ToArray() is not [var checkedItem] || checkedItem.Kind != p.Kind ||
                        gap.Person != null && checkedItem.Person != gap.Person ||
                        checkedItem.Person is { } name && !Named(p.Quote,name))
                    {
                        rejected++;
                        continue;
                    }
                    // Credit a known participant, never a new observer. No
                    // model-authored summary or speaker enters the reading.
                    added.Add(new(gap.Chapter,new(gap.Paragraph,p.Quote),p.Kind,"source",p.Quote,
                        gap.Person is { } person ? [person] : [],null,2));
                    if (gap.Empty) filled++;
                }
            }
            catch (InvalidDataException ex) when (StudioModelCalls.IsInvalidReply(ex,true)) { rejected++; }
        }
        token.ThrowIfCancellationRequested();
        progress?.Report(new("Evidence checked",gaps.Length,gaps.Length,
            $"{added.Count} additional passages confirmed against the original text."));
        if (added.Count == 0 && rejected == 0) return reading;
        var order = source.Chapters.SelectMany(c => c.Paragraphs).Index().ToDictionary(p => p.Item.Id,p => p.Index);
        return reading with
        {
            Observations=reading.Observations.Concat(added).OrderBy(o => order[o.Evidence.ParagraphId]).ToArray(),
            EmptyWindows=Math.Max(0,reading.EmptyWindows-filled),
            RejectedObservations=reading.RejectedObservations+rejected
        };
    }

    private static bool Named(string text,string name) => StudioSource.Short(name,120) &&
        text.Contains(name,StringComparison.Ordinal) && BookProjectImporter.ContainsPhrase(text,name);

    private static bool Grounded(Gap gap,Pick pick,Dictionary<int,ImportedChapter> chapters)
    {
        if (!LiteraryCue.SupportedKind(pick.Kind) || !LiteraryCue.Anchored(gap.Text,pick.Quote) ||
            gap.Person != null && !Named(pick.Quote,gap.Person)) return false;
        foreach (var paragraph in chapters[gap.Chapter].Paragraphs)
        {
            if (paragraph.Id == gap.Paragraph)
            {
                if (!LiteraryCue.Anchored(paragraph.Text,pick.Quote)) return false;
            }
            else if (paragraph.Text.Contains(pick.Quote,StringComparison.Ordinal)) return false;
        }
        return true;
    }

    private static Gap[] Select(ImportedBook source,LiteraryReading reading,CancellationToken token)
    {
        var direct = EditionCompiler.UnambiguousSources(reading).ToArray();
        var weakest = direct.SelectMany(o => o.People.Where(n => Named(o.Evidence.Quote,n))
                .Select(n => (Name:n,o.Evidence.ParagraphId)))
            .Distinct().GroupBy(p => p.Name,StringComparer.Ordinal).Where(g => g.Count()==1)
            .Select(g => g.Key).Take(NameLimit).ToArray();
        var covered = direct.ToLookup(o => o.Chapter);
        var counts = reading.Observations.CountBy(o => o.Evidence.ParagraphId).ToDictionary();
        var missing = new List<Gap>();
        var sparse = new List<Gap>();
        var candidates = new List<Gap>();
        int chapter = -1;
        foreach (var window in StudioSource.Windows(source))
        {
            token.ThrowIfCancellationRequested();
            if (chapter != window.Chapter)
            {
                Flush();
                chapter = window.Chapter;
            }
            // Count all existing rows for split paragraphs conservatively.
            // One additional item per chapter can never exceed this window.
            var occupied = window.Paragraphs.Sum(p => counts.GetValueOrDefault(p.Id));
            if (occupied >= LiteraryAnalysis.WindowLimit || candidates.Any(g => g.Person != null)) continue;
            foreach (var p in window.Paragraphs)
            {
                if (counts.ContainsKey(p.Id) || p.Text.Length < 8) continue;
                var person = weakest.FirstOrDefault(name => Named(p.Text,name));
                if (person == null && covered[chapter].Count()>1) continue;
                var position = person == null ? 0 : p.Text.IndexOf(person,StringComparison.Ordinal);
                var text = LiteraryAnalysis.Context(p.Text,position,Math.Min(240,p.Text.Length-position));
                if (person != null && !Named(text,person)) continue;
                candidates.Add(new(chapter,p.Id,text,person,occupied==0));
                if (person != null) break;
            }
        }
        Flush();
        return [..StudioSource.Sample(missing,BatchLimit),..StudioSource.Sample(sparse,BatchLimit)];

        void Flush()
        {
            if (candidates.Count == 0) return;
            var best = candidates.OrderByDescending(g => g.Person != null).ThenByDescending(g => g.Text.Length).First();
            (covered.Contains(chapter) ? sparse : missing).Add(best);
            candidates.Clear();
        }
    }
}
