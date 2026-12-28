using Microsoft.AspNetCore.Http;
using Numa.Core;

namespace Numa.BookStudio.Pages;

// Edit one binding at a time. Quoted text and participant IDs are rechecked
// against the edited outcome and passage, including on an ordinary text save.
internal static class HearingEdit
{
    internal static AdaptedScene Apply(AdaptedScene scene,IReadOnlyList<CastProfile> cast,IFormCollection form)
    {
        string? Value(string name)=>form["hearing."+name].ToString().Trim() is { Length:>0 } value ? value : null;
        string Required(string name)=>Value(name) ?? throw new InvalidDataException("Supply the "+name+" for this hearing rule.");
        var choices=scene.Choices.ToList();
        if (Value("mode") is {} mode)
        {
            if (!int.TryParse(Required("choice"),out int index) || index<0 || index>=choices.Count)
                throw new InvalidDataException("Choose an existing action in this scene.");
            var choice=choices[index];
            var lines=choice.Hearing?.Lines.ToList() ?? [];
            var sight=choice.Hearing?.Sight;
            ActionListener Person() => new(Required("person"),Required("evidence"))
            {
                Fragment=Value("fragment"),ListenAfter=Value("listenAfter")
            };
            if (mode=="sight")
            {
                sight=Value("sight");
            }
            else if (mode=="clear") { lines.Clear(); sight=null; }
            else
            {
                var quote=Required("quotation");
                int at=lines.FindIndex(l=>l.Quote==quote);
                if (mode=="line")
                {
                    var line=new ActionLine(Required("speaker"),quote,Person())
                    {
                        Topic=Value("topic"),Delivery=Value("delivery"),Language=Value("language"),
                        Overhearers=at<0 ? [] : lines[at].Overhearers
                    };
                    if (at<0) lines.Add(line);
                    else lines[at]=line;
                    sight=Value("sight") ?? sight;
                }
                else if (mode is "gate" or "ungate")
                {
                    var topic=Required("topic");
                    if (!SpeechAttribution.IsQuotedLine(quote))
                        throw new InvalidDataException("Use a complete quotation, including the quotation marks.");
                    var condition=new KnowledgeRequirement(topic,"current",quote[1..^1].Trim());
                    if (mode=="gate" && (choice.KnowledgeRequires!=null || !choices.Any(c=>c!=choice &&
                        (c.Local || c.OptionalInteraction) && c.Hearing?.Lines.Any(l=>l.Topic==topic &&
                            l.Quote==quote && l.SpeakerId!=scene.Viewpoint)==true)) ||
                        mode=="ungate" && choice.KnowledgeRequires!=condition)
                        throw new InvalidDataException("Match the report from another local outcome and preserve any existing knowledge condition.");
                    choice=choice with { KnowledgeRequires=mode=="gate" ? condition : null };
                }
                else if (at<0) throw new InvalidDataException("Select a line by copying its exact quotation.");
                else if (mode=="remove")
                {
                    lines.RemoveAt(at);
                    if (lines.Count==0) sight=null;
                }
                else if (mode is "other" or "exclude")
                {
                    var person=Required("person");
                    var others=lines[at].Overhearers.Where(l=>l.PersonId!=person).ToList();
                    if (mode=="other") others.Add(Person());
                    else if (others.Count==lines[at].Overhearers.Count)
                        throw new InvalidDataException("Choose an overhearer of the selected line.");
                    lines[at]=lines[at] with { Overhearers=others };
                }
                else throw new InvalidDataException("Select an available hearing edit.");
            }
            choices[index]=choice with { Hearing=lines.Count==0 && sight==null ? null : new(lines) { Sight=sight } };
        }
        if (!choices.Any(c=>c.Hearing!=null) && Value("mode")==null) return scene;
        var speakers=cast.Where(p=>p.Id==scene.Viewpoint || scene.Present.Contains(p.Id))
            .Select(p=>new SpeakerCandidate(p.Id,p.Name,p.Aliases)).ToArray();
        foreach (var choice in choices)
            if (choice.Hearing?.Problem(scene.Viewpoint,choice.Label,scene.Passage,choice.Outcome,speakers,
                scene.World?.Reality?.Rule) is {} problem) throw new InvalidDataException(problem);
        return scene with { Choices=choices };
    }
}
