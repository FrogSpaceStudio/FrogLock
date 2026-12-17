using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using FrogLock.Infrastructure.Native;

namespace FrogLock.Infrastructure.Inspection.Isolation.Windows;

[SupportedOSPlatform("windows")]
internal static class ContainerFolderAccess
{
    public const FileSystemRights Read = FileSystemRights.ReadAndExecute;

    public const FileSystemRights ReadWrite = FileSystemRights.ReadAndExecute | FileSystemRights.Write | FileSystemRights.DeleteSubdirectoriesAndFiles;

    private const InheritanceFlags Inherited = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    public static void Grant(string directory, SecurityIdentifier container, FileSystemRights rights)
    {
        var folder = new DirectoryInfo(directory);
        var security = folder.GetAccessControl(AccessControlSections.Access);
        var granted = security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier))
            .Cast<FileSystemAccessRule>()
            .Any(rule => rule.IdentityReference.Equals(container)
                && rule.AccessControlType == AccessControlType.Allow
                && rule.InheritanceFlags == Inherited
                && rule.PropagationFlags == PropagationFlags.None
                && rule.FileSystemRights.HasFlag(rights));
        if (granted)
        {
            return;
        }

        security.AddAccessRule(new FileSystemAccessRule(container, rights, Inherited, PropagationFlags.None, AccessControlType.Allow));
        folder.SetAccessControl(security);
    }

    public static void GrantWorker(string directory, SecurityIdentifier container, FileSystemRights rights)
    {
        Grant(directory, container, rights);
        Grant(directory, ProcessCreation.Restricted, rights);
    }

    public static void RevokeWorker(string directory, SecurityIdentifier container)
    {
        Revoke(directory, container);
        Revoke(directory, ProcessCreation.Restricted);
    }

    public static void Revoke(string directory, SecurityIdentifier container)
    {
        var folder = new DirectoryInfo(directory);
        var security = folder.GetAccessControl(AccessControlSections.Access);
        security.PurgeAccessRules(container);
        folder.SetAccessControl(security);
    }
}
