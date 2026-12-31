using System.Text;

namespace Numa.BookStudio;

internal sealed partial class AuthoredReview
{
    private sealed record RelationshipFile(int Version,IReadOnlyList<CastRelationship> Records,
        IReadOnlyList<string>? Findings=null,IReadOnlyDictionary<string,ProfileAspect[]>? Psychology=null);
    internal IReadOnlyList<(int Number,string Title)> VerifiedHeadings { get; private set; }=[];

    internal Task<CastIdentityReview?> PublishedIdentitiesAsync(CancellationToken token) =>
        ReadAsync<CastIdentityReview>("authoring/"+CastIdentityReview.FileName,token);

    internal async Task<CastRelationshipReport?> PublishedRelationshipsAsync(string edition,CancellationToken token)
    {
        if (Manifest?.Edition!=edition || archive is not {} files ||
            await ReadAsync<RelationshipFile>("authoring/"+CastRelationshipReport.FileName,token)
                is not {Version:1,Records.Count:<=2048} report) return null;
        var profiles=UniqueProfiles(files);
        static bool ArchivedPath(CastRelationship r,SuppliedCharacter person) =>
            r.SourcePath==person.Profile || r.SourcePath=="cast/"+person.Profile;
        var imported=report.Records.Any(r=>r is {Actor.Length:>0} &&
            profiles.TryGetValue(r.Actor,out var person) && !ArchivedPath(r,person))
            ? await ImportedReferencesAsync(files,token) : null;
        bool Verified(string? path,string? digest) => path!=null && imported!=null &&
            imported.TryGetValue(path,out var source) && source.Path==path &&
            source.Sha256.Equals(digest,StringComparison.OrdinalIgnoreCase);
        var bound=report.Records.Where(r=>r is {SourceSha256.Length:64,Actor.Length:>0,ActorId.Length:>0,
            Subject.Length:>0,Period.Length:>0,Levels.Count:<=64,CitedChapters.Count:<=5000} &&
            r.Levels.Keys.All(k=>k.Length>0) && profiles.TryGetValue(r.Actor,out var person) &&
            (ArchivedPath(r,person) || Verified(r.SourcePath,r.SourceSha256) &&
                (r.RegisterPath==null && r.RegisterSha256==null || Verified(r.RegisterPath,r.RegisterSha256))) &&
            files.Files.GetValueOrDefault(person.Profile)=="cast-"+r.SourceSha256.ToLowerInvariant()+".md").ToArray();
        if (bound.Length!=report.Records.Count)
            Findings.Add("Some relationship records could not be matched to the published profiles.");
        var notes=new Dictionary<string,ProfileAspect[]>(StringComparer.Ordinal);
        foreach (var actor in bound.Select(r=>r.Actor).Distinct())
            if (((profiles[actor].BehaviourProfile is {} profile ? ProfileAspect.Read(profile) : null)
                ?? report.Psychology?.GetValueOrDefault(actor)) is {} aspects) notes[actor]=aspects;
        return new(1,bound,report.Findings ?? []) {Psychology=notes};
    }

    // Project imports archive the profile under a generated path. The relationship
    // keeps its original path. Resolve that path only against this publication's
    // receipt and still require the same actor's content-addressed archive entry.
    private async Task<Dictionary<string,BookProjectReference>?> ImportedReferencesAsync(CastArchive files,
        CancellationToken token)
    {
        if (Manifest?.Manuscript is not {Path.Length:>0} manuscript ||
            await ReadAsync<BookProjectReceipt>("authoring/"+BookProjectImporter.ReceiptName,token,
                BookProjectImporter.MaximumReferenceBytes) is not
                {Version:1,References.Count:>0 and <=BookProjectImporter.MaximumReferences} receipt ||
            receipt.Manuscript!=manuscript.Path || receipt.CastProfiles!=files.Characters.Length) return null;
        var references=new Dictionary<string,BookProjectReference>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in receipt.References)
        {
            token.ThrowIfCancellationRequested();
            if (source is not {Path.Length:>0,Sha256.Length:64} || !source.Sha256.All(char.IsAsciiHexDigit) ||
                !references.TryAdd(source.Path,source)) return null;
            try { BookProjectFiles.CheckPath(source.Path); }
            catch (InvalidDataException) { return null; }
        }
        return references;
    }

    private Dictionary<string,SuppliedCharacter> UniqueProfiles(CastArchive files) =>
        Profiles.Where(p=>p.Name.Length<=160 && files.Files.ContainsKey(p.Profile))
            .GroupBy(p=>p.Name,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()==1).Select(g=>g.First())
            .GroupBy(p=>p.Profile,StringComparer.Ordinal).Where(g=>g.Count()==1).Select(g=>g.First())
            .ToDictionary(p=>p.Name,StringComparer.Ordinal);

    // Keep this entirely within a read of the published edition. No authoring
    // workspace, rewritten scenes, provider request or saved study is needed.
    internal async Task<CastNetworkReport?> PublishedNetworkAsync(string edition,CancellationToken token)
    {
        VerifiedHeadings=[];
        if (Manifest is not { Manuscript:{} source } manifest || manifest.Edition!=edition ||
            archive is not {Characters.Length:>0} files || await ReadManuscriptAsync(token) is not {} bytes ||
            !ManuscriptMatches) return null;
        var chapters=PublishedChapters(Encoding.UTF8.GetString(bytes),token);
        if (chapters.Count==0)
        {
            Findings.Add("Studio could not match the stored chapter headings to this edition.");
            return null;
        }
        // Only names supplied by a uniquely identified published profile can
        // enter the scan. Use the same ambiguity rules as a manuscript import.
        var supplied=UniqueProfiles(files);
        if (supplied.Count==0) return null;
        VerifiedHeadings=chapters.Select(c=>(c.Number,c.Title)).ToArray();
        var cast=supplied.Values.Select(p=>new CastProfile(p.Profile,p.Name,
            (p.Aliases??[]).Where(s=>s is {Length:>0 and <=160}).Distinct().ToList(),"","","",[])).ToList();
        var index=CastNetwork.Build(new(new("","",[],[],[]),cast,[]){IncludesCompleteSource=true},
            new("manuscript.md",source.Sha256,chapters.Count,chapters,[]),token) with {Gaps=0,Priorities=[]};
        if (await PublishedRelationshipsAsync(edition,token) is not {Records.Count:>0} file) return index;

        var seen=index.People.Select(p=>p.Name).ToHashSet(StringComparer.Ordinal);
        var available=chapters.Select(c=>c.Number).ToHashSet();
        // Validate the direction and the exact profile revision against the
        // published archive. A report remains a private profile reading even
        // when a cited chapter mentions one participant only by a pronoun.
        bool Bound(CastRelationship r) =>
            r is {ActorId.Length:>0,SubjectId.Length:>0,Period.Length:>0,CitedChapters.Count:>0,
                SourceSha256.Length:64,ConflictingRegisterEntry:null} && r.ActorId!=r.SubjectId && r.Actor!=r.Subject &&
            seen.Contains(r.Actor) && seen.Contains(r.Subject);
        var relationships=new CastRelationshipReport(1,file.Records.Where(Bound).ToArray(),[]);
        var links=new Dictionary<(string,string),List<NetworkMoment>>();
        static (string,string) Pair(string left,string right)=>string.CompareOrdinal(left,right)<0
            ? (left,right) : (right,left);
        foreach (var record in relationships.Records)
        {
            token.ThrowIfCancellationRequested();
            var chaptersCited=record.CitedChapters.Where(available.Contains).Distinct().Order()
                .Where(ch=>relationships.RelationshipAt(record.ActorId,record.SubjectId!,ch)==record).ToArray();
            if (chaptersCited.Length==0) continue;
            var key=Pair(record.Actor,record.Subject);
            if (!links.TryGetValue(key,out var moments)) links[key]=moments=[];
            foreach (var chapter in StudioSource.Sample(chaptersCited,2))
                moments.Add(new(chapter,new("",""),"Author profile · "+record.Period,
                    record.Actor,record.Subject,record.MotiveAndLimits));
        }

        // Include chapter-cited relationships even if their paragraph pairs
        // fall outside the bounded sample of co-mentions. Never attribute a
        // quotation to the manuscript on the strength of the profile alone.
        var directed=links.Select(p=>new NetworkPair(p.Key.Item1,p.Key.Item2,
            p.Value.Select(m=>m.Chapter).Distinct().Count(),0,
            StudioSource.Sample(p.Value.OrderBy(m=>m.Chapter).ToArray(),8).ToArray()));
        return index with
        {
            DirectedPairCount=links.Count,
            Pairs=directed.Concat(index.Pairs.Where(p=>!links.ContainsKey(Pair(p.First,p.Second)))).Take(256).ToArray()
        };
    }

    private IReadOnlyList<ImportedChapter> PublishedChapters(string text,CancellationToken token)
    {
        var headings=Headings().Matches(text);
        List<ImportedChapter> chapters=[];
        for (int i=0;i<headings.Count;i++)
        {
            token.ThrowIfCancellationRequested();
            var heading=headings[i];
            var label=heading.Groups["number"].Value;
            var number=Chapters.FirstOrDefault(c=>c.Label==label)?.Chapter ??
                (int.TryParse(label,out int value) ? value : -1);
            if (number<0 || chapters.Count>0 && chapters[^1].Number>=number) return [];
            int end=i+1<headings.Count ? headings[i+1].Index : text.Length;
            using var reader=new StringReader(text[(heading.Index+heading.Length)..end]);
            List<SourceParagraph> paragraphs=[];
            var buffer=new StringBuilder();
            while (reader.ReadLine() is {} line)
            {
                token.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line)) Flush();
                else buffer.AppendLine(line);
            }
            Flush();
            chapters.Add(new(number,heading.Groups["title"].Value.Trim(),paragraphs));
            void Flush()
            {
                if (buffer.Length==0) return;
                paragraphs.Add(new($"chapter-{number}-{paragraphs.Count}",number,number,buffer.ToString().Trim()));
                buffer.Clear();
            }
        }
        return chapters;
    }
}
