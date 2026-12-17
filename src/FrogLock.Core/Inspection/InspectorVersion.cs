using System.Globalization;

namespace FrogLock.Core.Inspection;

public sealed record InspectorVersion(int Policy, string Inspector)
{
    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"política {Policy} e inspector {Inspector}");
}
