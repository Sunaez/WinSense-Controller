using System.Security.AccessControl;
using System.Security.Principal;

namespace WinSense.Service;

/// <summary>
/// The folder for settings and logs. Any user can create folders in ProgramData, so this makes sure ours is really
/// ours: only administrators and SYSTEM may write to it, and everyone else may read.
/// </summary>
static class DataFolder
{
    static readonly SecurityIdentifier System = new(WellKnownSidType.LocalSystemSid, null);
    static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    static readonly SecurityIdentifier Users = new(WellKnownSidType.BuiltinUsersSid, null);

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "WinSenseController");

    /// <summary>Creates or repairs the folder. Throws if it can't be made safe.</summary>
    public static void Prepare(string path)
    {
        var folder = new DirectoryInfo(path);
        if (folder.Exists && !IsTrusted(folder))
        {
            // Someone else made it, and could still change it. Move it aside rather than delete what's in it.
            folder.MoveTo($"{path}.untrusted-{DateTime.UtcNow:yyyyMMddHHmmss}");
            folder = new DirectoryInfo(path);
        }

        DirectorySecurity security = Permissions();
        if (folder.Exists) folder.SetAccessControl(security);
        else folder.Create(security);
    }

    static bool IsTrusted(DirectoryInfo folder)
    {
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        IdentityReference? owner = folder.GetAccessControl(AccessControlSections.Owner).GetOwner(typeof(SecurityIdentifier));
        return System.Equals(owner) || Administrators.Equals(owner);
    }

    internal static DirectorySecurity Permissions()
    {
        var security = new DirectorySecurity();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        security.SetOwner(Administrators);
        void Allow(SecurityIdentifier who, FileSystemRights rights) => security.AddAccessRule(new FileSystemAccessRule(who, rights,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        Allow(System, FileSystemRights.FullControl);
        Allow(Administrators, FileSystemRights.FullControl);
        Allow(Users, FileSystemRights.ReadAndExecute);
        return security;
    }
}
