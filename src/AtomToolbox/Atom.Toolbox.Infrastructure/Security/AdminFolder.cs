using System.Security.AccessControl;
using System.Security.Principal;

namespace Atom.Toolbox.Infrastructure.Security;

/// <summary>
/// Folders that only administrators and Windows itself can change. The app is elevated, so anything
/// it later trusts or runs (undo records, downloads, power plans) must not sit where a normal
/// program can change it.
/// </summary>
public static class AdminFolder
{
    private const FileSystemRights Dangerous =
        FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.WriteAttributes |
        FileSystemRights.WriteExtendedAttributes | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles |
        FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership |
        (FileSystemRights)0x50000000; // GENERIC_WRITE and GENERIC_ALL

    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    /// <summary>
    /// Creates the folder, or accepts it when it is already safe. A folder of that name that
    /// someone else prepared is moved aside, never used. Throws when no safe folder can be had.
    /// </summary>
    public static string Ensure(string path)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (!Directory.Exists(path) && !File.Exists(path))
            {
                // The permissions are part of the create call: there is no moment without them.
                Rules().CreateDirectory(path);
            }
            if (IsSafe(path))
            {
                return path;
            }
            var aside = path + ".unsafe-" + Guid.NewGuid().ToString("N");
            if (Directory.Exists(path))
            {
                Directory.Move(path, aside);
            }
            else
            {
                File.Move(path, aside);
            }
        }
        throw new UnauthorizedAccessException($"No protected folder could be created at {path}.");
    }

    /// <summary>A new, empty protected folder with a name nobody can guess.</summary>
    public static string CreateNew(string parent)
    {
        var path = Path.Combine(parent, Guid.NewGuid().ToString("N"));
        Rules().CreateDirectory(path);
        if (!IsSafe(path))
        {
            throw new UnauthorizedAccessException("The protected folder has the wrong permissions.");
        }
        return path;
    }

    internal static bool IsSafe(string path)
    {
        var info = new DirectoryInfo(path);
        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return false;
        }
        var security = info.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !Trusted(owner) ||
            !security.AreAccessRulesProtected)
        {
            return false;
        }
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType == AccessControlType.Allow &&
                (rule.FileSystemRights & Dangerous) != 0 &&
                !Trusted((SecurityIdentifier)rule.IdentityReference))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Trusted(SecurityIdentifier sid) => sid.Equals(Administrators) || sid.Equals(LocalSystem);

    private static DirectorySecurity Rules()
    {
        var security = new DirectorySecurity();
        security.SetOwner(Administrators);
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var sid in new[] { Administrators, LocalSystem })
        {
            security.AddAccessRule(new FileSystemAccessRule(sid, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        }
        // Read access for the signed-in user. Without it Explorer offers "Continue", which rewrites the permissions.
        using var identity = WindowsIdentity.GetCurrent();
        security.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.ReadAndExecute,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        return security;
    }
}
