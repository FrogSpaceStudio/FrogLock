namespace FrogLock.Core.AppUpdate;

public enum TrustRole
{
    Active,

    Reserve,
}

public sealed record TrustAnchor(string Id, TrustRole Role, byte[] PublicKey);

public sealed class TrustAnchors
{
    private const string ActiveId = "active-20261217";
    private const string ActiveKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEHVvRrkhEWIvLEYsRNrsQCW8M6wEOCuqxh9kNKhg7kUlPgpsUSvmRCicSPcmc4OSuQi+giNLFCtv2HkcEn3d7GA==";
    private const string ReserveId = "reserve-20261217";
    private const string ReserveKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEtezDbCPF+YFVPd/noHT4DWZWv5rwc+Iyn04n5WIoDePnj+7oU8AvPLFDC3C7bD9tYfUOFGpRmJYWpGczT5IIlw==";

    public TrustAnchors(TrustAnchor active, TrustAnchor reserve)
    {
        ArgumentNullException.ThrowIfNull(active);
        ArgumentNullException.ThrowIfNull(reserve);
        if (active.Role != TrustRole.Active || reserve.Role != TrustRole.Reserve || active.Id == reserve.Id)
        {
            throw new ArgumentException("Hace falta una clave activa y una de reserva, con nombres distintos.");
        }

        Active = active;
        Reserve = reserve;
    }

    public TrustAnchor Active { get; }

    public TrustAnchor Reserve { get; }

    public static TrustAnchors? Release { get; } = ActiveKey.Length == 0 || ReserveKey.Length == 0
        ? null
        : new TrustAnchors(new TrustAnchor(ActiveId, TrustRole.Active, Convert.FromBase64String(ActiveKey)),
            new TrustAnchor(ReserveId, TrustRole.Reserve, Convert.FromBase64String(ReserveKey)));

    public TrustAnchor? Find(string id) => id == Active.Id ? Active : id == Reserve.Id ? Reserve : null;
}
