using Numa.Core;

namespace Numa.BookStudio.Pages;

internal static class VoiceEdit
{
    internal static bool Affects(StudioDraft draft,AdaptedScene scene)=>draft.ConversationVoices?.Any(p=>
        p.Voice.ViewpointId==scene.Viewpoint && p.Voice.FirstChapter<=scene.Chapter &&
        p.Voice.LastChapter>=scene.Chapter && scene.Present.Contains(p.Voice.ActorId))==true;

    internal static bool Editing(IFormCollection form)=>form.Keys.Any(k=>k.StartsWith("voicePeriod.",StringComparison.Ordinal)
        && k.EndsWith(".mode",StringComparison.Ordinal) && !string.IsNullOrEmpty(form[k]));

    internal static StudioDraft Apply(StudioDraft draft,int index,IFormCollection form)
    {
        if (!Editing(form)) return draft;
        var scene=draft.Scenes[index];
        var entries=draft.ConversationVoices?.ToList() ?? [];
        int changed=0;
        foreach (var actor in ExchangeEdit.Partners(draft,scene).Take(16))
        {
            string Field(string key)=>form["voicePeriod."+actor.Id+"."+key].ToString().Trim();
            string? Option(string key)=>Field(key) is {Length:>0} text ? text : null;
            string[] Lines(string key)=>Field(key).Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            var mode=Field("mode");
            if (mode=="") continue;
            var prior=entries.SingleOrDefault(x=>x.Order==scene.Order && x.Voice.ViewpointId==scene.Viewpoint &&
                x.Voice.ActorId==actor.Id);
            if (prior!=null) entries.Remove(prior);
            changed++;
            if (mode=="withdraw" && prior!=null) continue;
            if (mode!="approve" || Field("reviewed")!="yes" || !int.TryParse(Field("last"),out int last) ||
                Option("minutes")!=null && !int.TryParse(Field("minutes"),out _))
                throw new InvalidDataException("Review the listener, period, public lines and possible later intervention.");
            var voice=new ConversationVoice(actor.Id,scene.Viewpoint,scene.Chapter,last,"",Field("cue"),Field("aim"),
                Field("rebuke"),Field("deflect"),Field("warning"),Field("gesture"),Field("recall"),Field("repair"),
                Field("address"),Lines("withheld"))
            {
                PrivateReminder=Field("private")=="yes",
                RetentionMinutes=int.TryParse(Field("minutes"),out int minutes) ? minutes : null,
                ListenerName=Option("listener"),ListenerWithheld=Lines("listenerWithheld")
            };
            entries.Add(ReviewedVoice.Bind(draft,scene.Order,voice));
        }
        if (changed==0) throw new InvalidDataException("Choose a cited speaking partner to review.");
        return draft with {ConversationVoices=entries.Count==0 ? null : entries};
    }
}
