namespace FrogLock.Core.Settings;

public sealed class Setting<T>
    where T : notnull
{
    private readonly Func<string, T> _parse;
    private readonly Func<T, string?> _format;

    internal Setting(string key, T defaultValue, bool requiresRestart, Func<string, T> parse, Func<T, string?> format)
    {
        Key = key;
        Default = defaultValue;
        RequiresRestart = requiresRestart;
        _parse = parse;
        _format = format;
    }

    public string Key { get; }

    public T Default { get; }

    public bool RequiresRestart { get; }

    public T Parse(string? stored) => stored is null ? Default : _parse(stored);

    internal string Format(T value) =>
        _format(value) ?? throw new ArgumentException($"«{value}» no es un valor válido para el ajuste «{Key}». No se ha guardado nada.", nameof(value));
}
