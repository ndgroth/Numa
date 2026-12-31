namespace Numa.Core;

// A response belongs to its recipient. An overheard fragment, forecast or
// planned exchange cannot supply either half of a conversation.
internal static class PeerDialogue
{
    internal static bool Available(BookEdition book,Scene site,Reading state,string actor)
    {
        if (!CharacterReality.ActorPresent(site,state,actor) ||
            book.Schedules?.Available(state,actor,site,state.Minute)==false) return false;
        // A second exchange at the same place can follow immediately. The
        // participant cannot also be speaking at a different site that minute.
        foreach (var m in state.CharacterMemories.TakeLast(512))
            if (m.CharacterId==actor && m.Kind is "said-to" or "heard-from" && m.ObservedAt==state.Minute &&
                m.Revision<=state.Revision && m.SceneId!=site.Id && book.FindScene(m.SceneId) is {} prior &&
                (site.PlaceId==null || site.PlaceId!=prior.PlaceId) && site.HistoryScope==prior.HistoryScope &&
                book.ProfileIdentities.At(actor,null,site.Chapter)==book.ProfileIdentities.At(actor,null,prior.Chapter))
                return false;
        return true;
    }

    internal static bool Delivered(Reading state,Scene site,ConversationBeat line,int revision,int minute)
    {
        var delivered=state.CharacterMemories.TakeLast(512).Where(m=>m.SceneId==site.Id && m.Revision==revision &&
            m.ObservedAt==minute && !m.Confidential && !m.ReportedSpeech && m.Item==line.Text);
        var sent=delivered.FirstOrDefault(m=>m.Kind=="said-to" && m.CharacterId==line.SpeakerId && m.SubjectId==line.ToId);
        return sent!=null && delivered.Any(m=>m.Kind=="heard-from" && m.CharacterId==line.ToId &&
            m.SubjectId==line.SpeakerId && m.Language==sent.Language);
    }

    // Only a published exchange with alternative responses permits this
    // adjustment. Repetition can make an invitation less persuasive, never
    // turn a refusal into acceptance or manufacture a new line.
    internal static bool RepeatedPressure(BookEdition book,Scene site,Reading state,ConversationRule current)
    {
        var opening=current.Beats[0];
        var speaker=opening.SpeakerId;
        var listener=opening.ToId;
        if (book.FormatVersion<BookEdition.DeliberationFormat || ReaderIntentions.Freedom(state)!=NarrativeFreedom.Free ||
            book.AuthorPolicy is {PersonalityChanges:false} or {HistoricalChanges:false} ||
            opening.Intent is not ("persuade" or "manipulate") || !AuthorialIntegrity.CanInitiate(book,site,speaker) ||
            !AuthorialIntegrity.CanInitiate(book,site,listener) ||
            !current.Beats.Any(b=>b.SpeakerId==listener && b.ToId==speaker && b.IfResponse=="refused")) return false;
        var day=Math.Max(1,book.Calendar?.MinutesPerDay ?? 1440);
        foreach (var response in state.SocialHistory.TakeLast(256).Reverse())
        {
            if (response.Kind!="reaction" || response.SubjectId!=speaker || response.ActorId!=listener ||
                response.Revision<1 || response.Revision>state.Revision || response.Minute>=state.Minute ||
                state.Minute-(long)response.Minute>day || !book.EventsById.TryGetValue(response.Key,out var prior) ||
                prior.Topic!=current.Topic || prior.ActorId!=speaker || prior.Exchange is not {Count:>0} beats ||
                beats[0].ToId!=listener || beats[0].Intent!=opening.Intent ||
                book.FindScene(prior.SiteSceneId) is not {} then || response.SceneId!=then.Id ||
                site.HistoryScope!=then.HistoryScope || then.Chapter>site.Chapter ||
                book.ProfileIdentities.At(listener,speaker,site.Chapter)!=book.ProfileIdentities.At(listener,speaker,then.Chapter) ||
                !AuthorialIntegrity.CanInitiate(book,then,listener) ||
                !state.Events.TakeLast(512).Any(e=>e.RuleId==prior.Id && e.Outcome==EventOutcome.Applied &&
                    e.ResolvedMinute==response.Minute && e.ResolvedRevision==response.Revision) ||
                !Delivered(state,then,beats[0],response.Revision,response.Minute)) continue;
            return response.Response=="refused" && beats.Any(b=>b.IfResponse=="refused" && b.SpeakerId==listener &&
                b.ToId==speaker && Delivered(state,then,b,response.Revision,response.Minute));
        }
        return false;
    }
}
