using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Numa.BookStudio.Pages;

// Keep the cast review context separate from the response editor's own trait and chapter inputs.
public sealed class RelationshipFilters
{
    public int? ActiveChapter { get; set; }
    public int? CitedChapter { get; set; }
    public string? ProfileTrait { get; set; }
    public string? ProfileRating { get; set; }
    public bool ConflictsOnly { get; set; }
    public bool UnresolvedOnly { get; set; }

    internal bool IsActive => ActiveChapter != null || CitedChapter != null || ProfileTrait != null ||
        ProfileRating != null || ConflictsOnly || UnresolvedOnly;
    internal bool NeedsTrait => ProfileRating != null && ProfileTrait == null;

    internal bool Valid(ModelStateDictionary state) =>
        state.GetFieldValidationState("Filters") != ModelValidationState.Invalid &&
        ActiveChapter is null or (>= 1 and <= 5000) && CitedChapter is null or (>= 1 and <= 5000) &&
        ProfileTrait?.Length is null or <= 120 && ProfileRating?.Length is null or <= 80;

    internal bool Matches(CastRelationship record) =>
        (!ConflictsOnly || record.ConflictingRegisterEntry != null) &&
        (!UnresolvedOnly || record.SubjectId == null) &&
        (ActiveChapter is not int active || record.Applies(active)) &&
        (CitedChapter is not int cited || record.CitedChapters.Contains(cited)) &&
        (ProfileTrait == null ? ProfileRating == null :
            record.Levels.TryGetValue(ProfileTrait, out var value) && (ProfileRating == null || value == ProfileRating));

    internal Dictionary<string, string> RouteValues()
    {
        var values = new Dictionary<string, string>();
        if (ActiveChapter is int active) values["Filters.ActiveChapter"] = active.ToString(CultureInfo.InvariantCulture);
        if (CitedChapter is int cited) values["Filters.CitedChapter"] = cited.ToString(CultureInfo.InvariantCulture);
        if (ProfileTrait != null) values["Filters.ProfileTrait"] = ProfileTrait;
        if (ProfileRating != null) values["Filters.ProfileRating"] = ProfileRating;
        if (ConflictsOnly) values["Filters.ConflictsOnly"] = "true";
        if (UnresolvedOnly) values["Filters.UnresolvedOnly"] = "true";
        return values;
    }

    internal RouteValueDictionary WithFilters(object values)
    {
        var route = new RouteValueDictionary(values);
        foreach (var pair in RouteValues()) route[pair.Key] = pair.Value;
        return route;
    }
}
