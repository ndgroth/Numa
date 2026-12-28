namespace Numa.Core;

// Practice and unresolved strain can increase together. Neither describes
// desire, agreement, self-identification or someone's reason for acting.
internal readonly record struct AdaptationState(int Practice,int Strain,bool Familiar,bool Sensitive,string Phase);
internal sealed class AdaptationHistory(int familiarAfter,int sensitiveAfter,int? recoveryMinutes=null)
{
    internal const int Limit=8;
    private int practice, strain, lastRevision, lastMinute, recoveryStart, events;
    private bool interrupted;

    internal static bool ValidEffect(string? effect) => effect is "routine" or "strain" or "relief" or "break";

    private int Remaining(int minute) => recoveryMinutes is >0
        ? Math.Max(0,strain-Math.Max(0,minute-recoveryStart)/recoveryMinutes.Value) : strain;

    internal bool Apply(int revision,int minute,string effect)
    {
        if (events>=Limit || revision<=lastRevision || minute<lastMinute || !ValidEffect(effect)) return false;
        int remaining=Remaining(minute);
        if (effect=="relief" && remaining==0 || effect=="break" && practice==0) return false;
        switch (effect)
        {
            case "routine":
            case "strain":
                practice++;
                interrupted=false;
                if (effect=="strain")
                {
                    strain=remaining+1;
                    recoveryStart=minute;
                }
                break;
            case "relief":
                strain=remaining-1;
                recoveryStart=minute;
                break;
            case "break":
                practice=0;
                interrupted=true;
                break;
        }
        events++;
        lastRevision=revision;
        lastMinute=minute;
        return true;
    }

    internal AdaptationState Read(int minute)
    {
        int remaining=Remaining(minute);
        bool familiar=practice>=familiarAfter;
        bool sensitive=remaining>=sensitiveAfter;
        return new(practice,remaining,familiar,sensitive,
            events==0 ? "unseen" : interrupted ? "interrupted" : familiar && sensitive ? "mixed" :
            familiar ? "practised" : sensitive ? "guarded" : "starting");
    }
}
