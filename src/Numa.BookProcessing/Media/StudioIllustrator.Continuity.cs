using System.Security.Cryptography;
using System.Text;
using Numa.Core;
using Numa.Web.Services;

namespace Numa.BookStudio;

public sealed partial class StudioIllustrator
{
    // Private authoring data. The subject is a stable cast, item or place ID.
    private sealed record VisualState(string Kind,string Subject,int FromChapter,int ToChapter,string Brief,
        List<StudioEvidence> Evidence,string? Reference=null,string? ReferenceSha256=null);

    private static bool Restricted(Scene scene) =>
        scene.HistoryScope != null || scene.World?.Reality?.Identities is { Count:>0 } ||
        !WorldRules.CanSense(scene,scene.ViewpointId,"sight");

    private static bool Depicts(Scene scene,string actor) =>
        scene.ViewpointId == actor || scene.People.Any(p=>p.Id==actor);

    private static bool Applies(VisualState state,Scene scene) =>
        state.FromChapter<=scene.Chapter && scene.Chapter<=state.ToChapter &&
        state.Kind switch
        {
            "place" => state.Subject == (scene.PlaceId ?? scene.Location),
            "prop" => scene.InitialPlacements.Any(p=>p.Id==state.Subject) ||
                scene.Possessions.Any(p=>p.Id==state.Subject && scene.Passage.Contains(p.Name,StringComparison.OrdinalIgnoreCase)),
            _ => Depicts(scene,state.Subject)
        };

    private static void CheckStates(ArtRegister register,ImportedBook source,BookEdition book,string root,
        Func<List<StudioEvidence>?,bool> cited)
    {
        var dates = source.Chapters.SelectMany(c=>c.Paragraphs.Select(p=>(p.Id,c.Number))).ToDictionary(t=>t.Id,t=>t.Number);
        var end = source.Chapters.Max(c=>c.Number);
        var cast = book.Characters.Select(c=>c.Id).ToHashSet(StringComparer.Ordinal);
        var references = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (register.Stages.Any(stage=>stage==null || !cited(stage.Evidence) ||
            stage.Evidence.Any(e=>dates[e.ParagraphId]>stage.FromChapter)))
            throw new InvalidDataException("A stage cannot rely on details from a future chapter.");
        foreach (var actor in register.Characters)
        {
            if (actor == null || !StudioSource.Short(actor.Name,120) || !cited(actor.Evidence))
                throw new InvalidDataException("A cast look needs an identified character and cited evidence.");
            var matches = book.Characters.Where(c=>c.Aliases.Append(c.Name).Any(name=>StudioSource.Key(name)==StudioSource.Key(actor.Name))).ToArray();
            if (matches.Length != 1) throw new InvalidDataException($"Ambiguous or missing cast identity for {actor.Name}.");
            var introduction = book.Scenes.Where(s=>!s.Ending && Depicts(s,matches[0].Id)).Select(s=>s.Chapter).DefaultIfEmpty(0).Min();
            if (actor.Evidence.Any(e=>dates[e.ParagraphId]>introduction))
                throw new InvalidDataException($"The opening portrait of {actor.Name} cannot use a later appearance.");
        }
        foreach (var state in register.States)
        {
            if (state is null || state.Kind is not ("identity" or "appearance" or "wardrobe" or "place" or "prop") ||
                !StudioSource.Short(state.Subject,180) || !StudioSource.Short(state.Brief,600) ||
                state.FromChapter<1 || state.ToChapter<state.FromChapter || state.ToChapter>end ||
                !cited(state.Evidence) || state.Evidence.Any(e=>dates[e.ParagraphId]>state.FromChapter) ||
                state.Kind is not ("prop" or "place") && !cast.Contains(state.Subject) ||
                !book.Scenes.Any(s=>!s.Ending && Applies(state,s)))
                throw new InvalidDataException("A visual state needs a present subject, valid chapter range and evidence available by its first chapter.");
            if (state.Kind=="identity" && book.Scenes.Any(s=>!s.Ending && Depicts(s,state.Subject) && !Applies(state,s)))
                throw new InvalidDataException($"The identity of {state.Subject} must cover its appearances. Use an appearance change for a later stage.");
            if (state.Reference is null && state.ReferenceSha256 is null) continue;
            if (state.Kind!="identity" || state.Reference is not { Length: >0 and <=160 } name ||
                state.ReferenceSha256 is not { Length:64 } hash || !hash.All(char.IsAsciiHexDigit) ||
                !references.Add(hash) || Path.GetFileName(name)!=name || name.IndexOfAny(['/', '\\', ':'])>=0 ||
                Path.GetExtension(name).ToLowerInvariant() is not (".jpg" or ".jpeg"))
                throw new InvalidDataException("An approved identity needs its own named JPEG and SHA-256.");
            var file = ReferencePath(root,state);
            var bytes = File.ReadAllBytes(file);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(hash,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The approved reference for {state.Subject} has changed.");
            try { OpenRouterImages.ValidateReference(bytes); }
            catch (FormatException error) { throw new InvalidDataException($"Expected an approved JPEG for {state.Subject}.",error); }
        }
        foreach (var group in register.States.GroupBy(s=>(s.Kind,s.Subject)))
        {
            var through=0;
            foreach (var state in group.OrderBy(s=>s.FromChapter))
            {
                if (state.FromChapter<=through) throw new InvalidDataException($"Overlapping {state.Kind} states for {state.Subject}.");
                through=state.ToChapter;
            }
        }
    }

    private static string ReferencePath(string root,VisualState state)
    {
        var folder = new DirectoryInfo(Path.Combine(root,"approved-art"));
        var file = new FileInfo(Path.Combine(folder.FullName,state.Reference!));
        if (!folder.Exists || folder.Attributes.HasFlag(FileAttributes.ReparsePoint) || !file.Exists ||
            file.Attributes.HasFlag(FileAttributes.ReparsePoint) || file.Length is <12 or >12*1024*1024)
            throw new InvalidDataException($"Missing or invalid identity reference for {state.Subject}.");
        return file.FullName;
    }

    private static string SettingGroup(Scene scene,IReadOnlyList<VisualState> states)
    {
        var key = SettingKey(scene);
        if (Restricted(scene)) return key + "|unoccupied";
        // Never reuse an earlier room after its layout or a visible prop changed.
        foreach (var state in states.Where(s=>s.Kind is "prop" or "place" && Applies(s,scene)))
            key += "|" + state.Kind + ":" + state.Subject + ":" + state.FromChapter;
        return key;
    }

    private static Sheet[] PrepareSheets(BookEdition book,List<Sheet> sheets,IReadOnlyList<VisualState> states)
    {
        var result = new List<Sheet>();
        Slot Annotate(Slot slot,string kind)
        {
            if (kind=="cover") return slot;
            if (kind=="portrait")
            {
                var identity = states.Where(s=>s.Kind=="identity" && s.Subject==slot.Id).ToArray();
                return slot with { States=identity,References=identity.Any(i=>i.Reference!=null) ? [slot.Id] : [] };
            }
            if (slot.SceneId is null || book.FindScene(slot.SceneId) is not { } scene || Restricted(scene)) return slot;
            var active = states.Where(s=>Applies(s,scene) &&
                (s.Kind is "prop" or "place" || slot.References.Contains(s.Subject))).ToArray();
            if (slot.SharedSetting!=null) return slot with { States=active };
            var notes = new List<string>();
            var visible = OpeningText(scene,scene.Passage.Length);
            foreach (var detail in scene.CharacterDetails ?? [])
                if (detail.Start <= visible.Length-detail.Length && slot.References.Contains(detail.CharacterId) && notes.Count<6)
                    notes.Add(visible.Substring(detail.Start,Math.Min(240,detail.Length)));
            foreach (var item in scene.InitialPlacements.Take(6))
                notes.Add($"{item.Name} on {item.Surface}.");
            foreach (var item in scene.Possessions.Where(p=>slot.References.Contains(p.HolderId) &&
                visible.Contains(p.Name,StringComparison.OrdinalIgnoreCase)).Take(6))
                notes.Add($"{book.Characters.First(c=>c.Id==item.HolderId).Name} carries {item.Name}.");
            var note = notes.Count==0 ? "" : " Visible details at this point in the reading. " + string.Join(" ",notes);
            return slot with { States=active,Subject=slot.Subject+note };
        }
        foreach (var sheet in sheets)
        {
            if (sheet.Kind=="cover") { result.Add(sheet); continue; }
            var group = new List<Slot>();
            foreach (var item in sheet.Slots)
            {
                var slot = Annotate(item,sheet.Kind);
                // Split before a fifth reference or a conflicting dated look.
                // Dropping references from the end of a sheet loses identity.
                if (group.Count>0 && (group.Append(slot).SelectMany(s=>s.References).Distinct().Count()>4 ||
                    group.Any(s=>Conflicts(s,slot))))
                {
                    AddSheets(result,sheet.Kind,[..group]);
                    group.Clear();
                }
                group.Add(slot);
            }
            if (group.Count>0) AddSheets(result,sheet.Kind,[..group]);
        }
        return [..result];

        static bool Conflicts(Slot a,Slot b) =>
            a.States.Except(b.States).Any(s=>b.References.Contains(s.Subject) || b.States.Any(t=>t.Subject==s.Subject)) ||
            b.States.Except(a.States).Any(s=>a.References.Contains(s.Subject) || a.States.Any(t=>t.Subject==s.Subject));
    }

    private static void DescribeStates(StringBuilder text,BookEdition book,Slot slot)
    {
        if (slot.States.Length==0) return;
        text.AppendLine("For this cell preserve stable identity, proportions of recurring objects and the established room layout. Apply only the current physical and clothing changes below.");
        foreach (var state in slot.States)
        {
            var subject = state.Kind is "prop" or "place" ? state.Subject :
                book.Characters.First(c=>c.Id==state.Subject).Name;
            text.AppendLine($"{subject} ({state.Kind}). {state.Brief}");
        }
    }
}
