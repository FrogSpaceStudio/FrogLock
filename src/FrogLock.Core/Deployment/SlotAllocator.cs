using System.Globalization;

namespace FrogLock.Core.Deployment;

public enum Layer
{
    Global,
    Profile,
}

public static class SlotAllocator
{
    public const int SlotsPerFolder = 99;

    public const int Folders = 10;

    public const int ProfileCapacity = SlotsPerFolder * Folders;

    public const int GlobalCapacity = SlotsPerFolder;

    internal const string GlobalFolder = "froglock_global";

    internal const string AddonsPrefix = "froglock_addons";

    public static IReadOnlyList<string> ManagedFolders { get; } =
        [GlobalFolder, .. Enumerable.Range(0, Folders).Select(folder => new Slot(Layer.Profile, folder * SlotsPerFolder).FolderName)];

    public static int CapacityOf(Layer layer) => layer == Layer.Global ? GlobalCapacity : ProfileCapacity;

    public static Slot SlotOf(Layer layer, int position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(position, CapacityOf(layer));
        return new Slot(layer, position);
    }
}

public readonly record struct Slot(Layer Layer, int Position)
{
    public int Folder => Position / SlotAllocator.SlotsPerFolder + 1;

    public int Number => Position % SlotAllocator.SlotsPerFolder + 1;

    public string FolderName => Layer == Layer.Global
        ? SlotAllocator.GlobalFolder
        : string.Create(CultureInfo.InvariantCulture, $"{SlotAllocator.AddonsPrefix}{Folder:00}");

    public string PathOf(VpkPart part) => string.Create(CultureInfo.InvariantCulture, $"{FolderName}/pak{Number:00}_{part.Suffix}.vpk");

    internal int Order => Layer == Layer.Global ? Position : SlotAllocator.GlobalCapacity + Position;

    internal static bool TryParse(string path, out Slot slot, out VpkPart part)
    {
        slot = default;
        part = default;
        var separator = path.IndexOf('/', StringComparison.Ordinal);
        if (separator < 0 || path.Length < separator + 12 || !TryParseFolder(path.AsSpan(0, separator), out var layer, out var folder)
            || !int.TryParse(path.AsSpan(separator + 4, 2), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number is < 1 or > SlotAllocator.SlotsPerFolder)
        {
            return false;
        }

        var suffix = path.AsSpan()[(separator + 7)..^4];
        if (suffix.SequenceEqual("dir"))
        {
            part = VpkPart.Directory;
        }
        else if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out var chunk))
        {
            part = VpkPart.ChunkAt(chunk);
        }
        else
        {
            return false;
        }

        slot = new Slot(layer, (folder - 1) * SlotAllocator.SlotsPerFolder + number - 1);
        return string.Equals(slot.PathOf(part), path, StringComparison.Ordinal);
    }

    private static bool TryParseFolder(ReadOnlySpan<char> name, out Layer layer, out int folder)
    {
        layer = Layer.Global;
        folder = 1;
        if (name.SequenceEqual(SlotAllocator.GlobalFolder))
        {
            return true;
        }

        layer = Layer.Profile;
        return name.StartsWith(SlotAllocator.AddonsPrefix, StringComparison.Ordinal)
            && int.TryParse(name[SlotAllocator.AddonsPrefix.Length..], NumberStyles.None, CultureInfo.InvariantCulture, out folder)
            && folder is >= 1 and <= SlotAllocator.Folders;
    }
}
