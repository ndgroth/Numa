using Numa.Core;

namespace Numa.Web.Services;

// Only reader-facing language and the viewpoint's visible words belong
// here. Keep the underlying balance, scene keys and character IDs in Core.
public sealed record OutlookMoment(string Label,string Text,int Chapter,int Revision);
public sealed record OutlookNote(string Topic,string? Other,string Summary,
    IReadOnlyList<OutlookMoment> Moments,bool French,bool Boundary)
{
    internal static OutlookNote From(OutlookTrend trend,bool french)
    {
        var (more,less) = trend.Dimension switch
        {
            "confidence" => french ? ("Plus d’assurance","Moins d’assurance") : ("More confidence","Less confidence"),
            "fear" => french ? ("Plus de crainte","Moins de crainte") : ("More fear","Less fear"),
            "loyalty" => french ? ("Loyauté renforcée","Loyauté ébranlée") : ("Stronger loyalty","Weaker loyalty"),
            "boundary" => french ? ("Une limite réaffirmée","Une limite reconsidérée") :
                ("A firmer boundary","A boundary reconsidered"),
            "risk" => french ? ("Plus de goût pour le risque","Plus de prudence") :
                ("More willing to take risks","More cautious about risks"),
            "assertiveness" => french ? ("Je m’affirme davantage","Je m’affirme moins") :
                ("I speak up more","I speak up less"),
            "vulnerability" => french ? ("Plus vulnérable","Moins vulnérable") : ("More vulnerable","Less vulnerable"),
            "resolve" => french ? ("Plus de détermination","Moins de détermination") : ("Firmer resolve","Wavering resolve"),
            "conflict" => french ? ("Plus de tiraillement","Moins de tiraillement") : ("More conflicted","Less conflicted"),
            "affection" => french ? ("Plus d’affection","Moins d’affection") : ("Growing affection","Waning affection"),
            "desire" => french ? ("Désir accru","Désir moindre") : ("Growing desire","Waning desire"),
            "respect" => french ? ("Plus de respect","Moins de respect") : ("More respect","Less respect"),
            "dependence" => french ? ("Plus de dépendance","Moins de dépendance") : ("More dependent","Less dependent"),
            "suspicion" => french ? ("Plus de méfiance","Moins de méfiance") : ("More suspicious","Less suspicious"),
            "resentment" => french ? ("Plus de rancœur","Moins de rancœur") : ("Growing resentment","Easing resentment"),
            "obligation" => french ? ("Devoir renforcé","Devoir allégé") : ("Stronger sense of duty","Less sense of duty"),
            "influence" => french ? ("Plus d’influence","Moins d’influence") : ("More influence","Less influence"),
            "rivalry" => french ? ("Rivalité accrue","Rivalité apaisée") : ("Growing rivalry","Easing rivalry"),
            "admiration" => french ? ("Plus d’admiration","Moins d’admiration") : ("More admiration","Less admiration"),
            "authority" => french ? ("Plus d’autorité","Moins d’autorité") : ("More authority","Less authority"),
            "cooperation" => french ? ("Plus de coopération","Moins de coopération") : ("Closer cooperation","Less cooperation"),
            "opposition" => french ? ("Plus d’opposition","Moins d’opposition") : ("Growing opposition","Easing opposition"),
            _ => throw new ArgumentOutOfRangeException(nameof(trend))
        };
        var moments = trend.Evidence.Select(e => new OutlookMoment(e.Delta > 0 ? more : less,e.Quote,e.Chapter,e.Revision)).ToArray();
        var status = moments.Length == 1 ? (french ? "Premier signe" : "First sign") :
            trend.Direction == 0 ? (french ? "Signes contradictoires" : "Mixed signs") :
            Math.Sign(trend.Evidence[^1].Delta) != trend.Direction ? (french ? "Revirement récent" : "Recent reversal") :
            trend.Sustained ? (french ? "Tendance qui se confirme" : "Recurring pattern") :
            (french ? "Tendance incertaine" : "Tentative pattern");
        return new(trend.Topic,trend.Other,$"{status} · {moments[^1].Label}",moments,french,trend.Dimension == "boundary");
    }
}
