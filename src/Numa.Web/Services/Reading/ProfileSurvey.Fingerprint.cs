using System.Security.Cryptography;
using System.Text;
using Numa.Core;

namespace Numa.Web.Services;

internal static partial class ProfileSurvey
{
    internal static string Fingerprint(ProfilePoint point) => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(string.Join("\n", point.ActorId, point.TargetId, point.Trait,
            FormattableString.Invariant($"{point.Chapter}/{point.Minute}/{point.Value}"), point.Evidence))));
}
