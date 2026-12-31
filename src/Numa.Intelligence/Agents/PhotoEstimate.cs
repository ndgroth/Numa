namespace Numa.Intelligence;

// Advisory metadata only. Word is the absolute, zero-based anchor in saved
// wording. Paragraph is one-based. The browser owns physical page layout.
public sealed record PhotoPlacement(string Kind,string Decision,string Subject,string Side,
    int Paragraph,int Word,string Reason);

public sealed record PhotoEstimate(string Decision,string Reason,IReadOnlyList<PhotoPlacement> Placements);
