namespace FrogLock.Setup;

internal static class SetupConsent
{
    public const string FileName = "setup-consent.json";

    private const string Content = """{"allowsGameWrites":true}""";

    public static void Save(string dataRoot)
    {
        try
        {
            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(Path.Combine(dataRoot, FileName), Content);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
