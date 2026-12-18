namespace Numa.Core;

public static partial class Correspondence
{
    // An edition can qualify an indirect request. Otherwise a conservative
    // question form dispatches only to a response supplied for that purpose.
    public static string IntentOf(string text)
    {
        string line = StoryEngine.NormalizeWords(text) + " ";
        bool Starts(params string[] forms) => forms.Any(f => line.StartsWith(f + " ",StringComparison.Ordinal));
        if (Starts("how wide","what width","quelle largeur")) return "width";
        if (Starts("can i","may i","could i","can we","may we","puis je","est ce que je peux")) return "permission";
        if (Starts("when","what time","quand","à quelle heure")) return "time";
        if (Starts("where","où")) return "place";
        if (Starts("who","whose","qui")) return "who";
        if (Starts("why","pourquoi")) return "why";
        if (Starts("please","can you","could you","would you","will you","please could you",
            "pourriez vous","peux tu","pouvez vous","merci de")) return "request";
        if (text.TrimEnd().EndsWith('?')) return "question";
        if (Starts("i promise to","i ll","i will","je promets de")) return "promise";
        if (Starts("you must","you need to","do not","leave","take","give","keep","close","shut","open",
            "bring","put","send","look","call","check","vous devez","tu dois")) return "instruction";
        return "information";
    }

    private static bool ValidIntent(string intent) => intent is "question" or "request" or "permission" or
        "instruction" or "width" or "time" or "place" or "who" or "why" or "information" or "promise";

    public static string? ResponseText(MessageOperation answer,string intent) =>
        answer.Replies?.FirstOrDefault(r => r.Intent == intent)?.Text ?? answer.Text;

    internal static void ResolveAnswers(BookEdition book,Scene scene,Reading state,List<StoryAction> choices)
    {
        if (!book.HasMessages) return;
        for (int i=choices.Count-1;i>=0;i--)
        {
            if (choices[i].Message is { Acknowledgement:"repeat" or "clarify", SourceId: { } sourceId } receipt)
            {
                var parent = Latest(state,sourceId)!;
                var words = receipt.Acknowledgement=="repeat" ? parent.MisunderstoodAs ?? parent.Text :
                    Latest(state,parent.SourceId!)!.Text;
                var answer=choices[i].WithReplyText(words);
                if (!PassageSafety.Allows(book,scene,state,words) || !PassageSafety.Allows(book,scene,state,answer.Passage))
                    choices.RemoveAt(i);
                else choices[i] = answer;
                continue;
            }
            if (choices[i].Message is { FindingKey: { } key } statement)
            {
                var result=state.ExperienceHistory.FindLast(e=>e.SceneId==scene.Id && e.Kind=="calculation" &&
                    e.Key==key && e.ActorId==scene.ViewpointId && e.Minute<=state.Minute && e.Revision<=state.Revision);
                if (result is not { State:"confirmed",Number: { } amount, Unit: { } unit } ||
                    result.Expires<=(long)state.Minute+WorldRules.Duration(scene,choices[i]) ||
                    !CharacterReality.Verifies(scene,state,result) ||
                    !PassageSafety.Allows(book,scene,state,result.Detail!))
                {
                    choices.RemoveAt(i);
                    continue;
                }
                var rendered=statement.Text!.Replace("{value}",new Measured(amount,unit).Display(),StringComparison.Ordinal);
                if (!PassageSafety.Allows(book,scene,state,rendered)) choices.RemoveAt(i);
                else choices[i]=choices[i].WithReplyText(rendered);
                continue;
            }
            if (choices[i].Message is not { Kind:"answer", Replies:not null, SourceId: { } source } op) continue;
            if (Latest(state,source) is not { RecipientStatus:"understood" or "forwarded" } message ||
                message.Recipient != scene.ViewpointId ||
                ResponseText(op,message.Intent ?? IntentOf(message.Text)) is not { } text ||
                !PassageSafety.Allows(book,scene,state,text))
            {
                choices.RemoveAt(i);
                continue;
            }
            if (op.Text != text) choices[i] = choices[i].WithReplyText(text);
        }
    }
}
