namespace FrogLock.Infrastructure.Inspection;

internal sealed class JobFolder : IDisposable
{
    public const string InputName = "input.bin";

    private JobFolder(string path) => Path = path;

    public string Path { get; }

    public string Input => System.IO.Path.Join(Path, "in");

    public string Output => System.IO.Path.Join(Path, "out");

    public string InputFile => System.IO.Path.Join(Input, InputName);

    public static JobFolder Create(string jobsRoot)
    {
        var job = Directory.CreateDirectory(System.IO.Path.Join(jobsRoot, Guid.NewGuid().ToString("N")));
        job.CreateSubdirectory("in");
        job.CreateSubdirectory("out");
        return new JobFolder(job.FullName);
    }

    public static void Sweep(string jobsRoot)
    {
        var root = new DirectoryInfo(jobsRoot);
        if (!root.Exists)
        {
            return;
        }

        foreach (var entry in root.EnumerateFileSystemInfos())
        {
            Delete(entry);
        }
    }

    public void Dispose()
    {
        try
        {
            Delete(new DirectoryInfo(Path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void Delete(FileSystemInfo entry)
    {
        if (entry is DirectoryInfo directory && !entry.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (var child in directory.EnumerateFileSystemInfos())
            {
                Delete(child);
            }
        }
        else if (!entry.Attributes.HasFlag(FileAttributes.ReparsePoint) && entry.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            entry.Attributes &= ~FileAttributes.ReadOnly;
        }

        entry.Delete();
    }
}
