using System.Security.AccessControl;
using System.Security.Principal;
using WinSense.Tests;

namespace WinSense.Service.Tests;

public class DataFolderTests
{
    const string Expected = "O:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)";
    const AccessControlSections Parts = AccessControlSections.Access | AccessControlSections.Owner;

    [Fact]
    public void Only_administrators_may_write() => Assert.Equal(Expected, DataFolder.Permissions().GetSecurityDescriptorSddlForm(Parts));

    [Fact]
    public void The_folder_is_kept_when_it_is_ours_and_moved_aside_when_it_is_not()
    {
        Assert.SkipWhen(TestPc.IsWine, "Wine doesn't store who owns a folder. Run it on Windows.");
        Assert.SkipUnless(TestPc.IsAdministrator, "Needs an administrator window.");
        using var temp = new TempFolder();
        string path = temp.File("data"), file = Path.Combine(path, "settings.json");

        Assert.Empty(DataFolder.Prepare(path));
        Assert.StartsWith("O:BA", new DirectoryInfo(path).GetAccessControl(Parts).GetSecurityDescriptorSddlForm(Parts));
        File.WriteAllText(file, "mine");
        Assert.Empty(DataFolder.Prepare(path));
        Assert.Equal("mine", File.ReadAllText(file));

        var folder = new DirectoryInfo(path);
        DirectorySecurity security = folder.GetAccessControl(AccessControlSections.Owner);
        security.SetOwner(WindowsIdentity.GetCurrent().User!);
        folder.SetAccessControl(security);
        Assert.Contains("moved aside", Assert.Single(DataFolder.Prepare(path)));
        Assert.False(File.Exists(file));
        Assert.Equal("mine", File.ReadAllText(Directory.GetFiles(temp.Path, "settings.json", SearchOption.AllDirectories).Single()));
    }

    [Fact]
    public void A_folder_that_cannot_be_made_is_reported_but_not_fatal()
    {
        using var temp = new TempFolder();
        File.WriteAllText(temp.File("in-the-way"), "");
        Assert.Contains("couldn't be prepared", Assert.Single(DataFolder.Prepare(temp.File(@"in-the-way\data"))));
    }
}
