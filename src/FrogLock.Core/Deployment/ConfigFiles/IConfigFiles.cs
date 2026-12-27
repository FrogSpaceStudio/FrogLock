using FrogLock.Core.Deployment.ConVars;

namespace FrogLock.Core.Deployment.ConfigFiles;

public interface IConfigFiles
{
    ConfigFileContent Read(ConfigFile file);

    string? Sha256Of(ConfigFile file);

    void KeepCopy(ConfigFile file, ReadOnlyMemory<byte> content);

    void Stage(ConfigFile file, Guid operation, ReadOnlyMemory<byte> content);

    void Replace(ConfigFile file, Guid operation, bool exists, ConVarSetting? takeOver);

    string? DisplacedSha256(ConfigFile file, Guid operation);

    void PutBack(ConfigFile file, Guid operation, string sha256);
}

public sealed record ConfigFileContent(bool Exists, bool IsReadOnly, bool IsLink, bool TooLarge, ReadOnlyMemory<byte> Bytes);
