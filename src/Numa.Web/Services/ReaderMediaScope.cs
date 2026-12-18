using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;

namespace Numa.Web.Services;

// Pagination lives in the Blazor circuit. Asset requests run outside it, so
// attest the displayed source segment without persisting a page turn or sharing
// a cursor across tabs. An omitted token permits only the opening segment.
public sealed class ReaderMediaScope(IDataProtectionProvider provider)
{
    private IDataProtector For(Guid reading,int turn) =>
        provider.CreateProtector("Numa.SourceSegment.v1",reading.ToString("N"),turn.ToString());

    public string? Issue(Guid reading,int turn,int part) => part == 0 ? null : For(reading,turn).Protect(part.ToString());

    public int Open(Guid reading,int turn,string? token)
    {
        if (token is null) return 0;
        try { return int.TryParse(For(reading,turn).Unprotect(token),out var part) ? part : -1; }
        catch (CryptographicException) { return -1; }
    }
}
