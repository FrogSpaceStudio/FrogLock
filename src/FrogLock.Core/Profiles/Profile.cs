namespace FrogLock.Core.Profiles;

public sealed record Profile(Guid Id, string Name, DateTimeOffset CreatedAt)
{
    public const int MaxNameLength = 60;

    public static string NameOf(string? name)
    {
        var trimmed = name?.Trim() ?? "";
        return trimmed.Length == 0 ? throw new ProfileNameException(ProfileNameProblem.Empty, trimmed)
            : trimmed.Length > MaxNameLength ? throw new ProfileNameException(ProfileNameProblem.TooLong, trimmed)
            : trimmed;
    }
}

public sealed class ProfileNameException(ProfileNameProblem problem, string name)
    : ArgumentException($"Nombre de perfil no válido ({problem}): «{name}».")
{
    public ProfileNameProblem Problem { get; } = problem;

    public string Name { get; } = name;
}

public enum ProfileNameProblem
{
    Empty,

    TooLong,

    Taken,
}
