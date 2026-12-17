using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using FrogLock.Infrastructure.Native;
using Microsoft.Win32;

namespace FrogLock.Infrastructure.Inspection.Isolation.Windows;

[SupportedOSPlatform("windows")]
internal static class ContainerStorage
{
    private const string StorageKeyRoot = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppContainer\Storage";

    public static string RegistryKey(string containerName) => $@"{StorageKeyRoot}\{containerName}";

    public static void Seal(string containerName, SecurityIdentifier container)
    {
        ContainerFolderAccess.Revoke(AppContainer.FolderPath(container), container);

        using var key = Registry.CurrentUser.OpenSubKey(RegistryKey(containerName), RegistryKeyPermissionCheck.ReadWriteSubTree, RegistryRights.ReadPermissions | RegistryRights.ChangePermissions)
            ?? throw new InvalidOperationException($@"No existe HKCU\{RegistryKey(containerName)}.");
        var security = key.GetAccessControl(AccessControlSections.Access);
        security.PurgeAccessRules(container);
        key.SetAccessControl(security);
    }
}
