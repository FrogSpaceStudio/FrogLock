using System.Net.Http.Headers;
using System.Reflection;

namespace FrogLock.Infrastructure.Http;

internal sealed class UserAgent
{
    public const string Product = "FrogLock";

    public const string SupportContact = "frogspacestudio@gmail.com";

    public UserAgent(string version, string contact)
    {
        ProductInfoHeaderValue product = new(Product, version);
        Values = contact.Length == 0 ? [product] : [product, new ProductInfoHeaderValue($"(+{contact})")];
    }

    public IReadOnlyList<ProductInfoHeaderValue> Values { get; }

    public static UserAgent Of(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        var version = informational?.Split('+')[0] is { Length: > 0 } release ? release : assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        return new UserAgent(version, SupportContact);
    }

    public override string ToString() => string.Join(' ', Values);
}
