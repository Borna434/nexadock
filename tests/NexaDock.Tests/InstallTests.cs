using NexaDock.Core.Updates;
using NexaDock.Infrastructure.Updates;

namespace NexaDock.Tests;

public sealed class InstallTests : IDisposable
{
    private const string Installed = @"C:\Users\someone\AppData\Local\Programs\NexaDock";
    private const string Download = @"C:\Users\someone\Downloads\NexaDock-win-x64";
    private static readonly Version Current = new(1, 2, 3);

    private readonly string _root = Directory.CreateTempSubdirectory("nexadock-install-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static InstallOffer Decide(
        string folder = Download, bool isPackage = true, bool hasArguments = false, Version? installed = null, string? declined = null) =>
        InstallRules.Decide(folder, Installed, isPackage, hasArguments, Current, installed, declined);

    [Fact]
    public void An_unzipped_download_offers_to_install() => Assert.Equal(InstallOffer.Install, Decide());

    [Theory]
    [InlineData(Installed)]
    [InlineData(Installed + @"\")]
    [InlineData(@"c:\users\SOMEONE\AppData\Local\Programs\Other\..\nexadock\")]
    public void The_installed_copy_never_asks(string folder) => Assert.Equal(InstallOffer.None, Decide(folder));

    [Fact]
    public void Options_on_the_command_line_skip_the_question() => Assert.Equal(InstallOffer.None, Decide(hasArguments: true));

    [Theory]
    [InlineData("1.2.2.0", InstallOffer.Install)]
    [InlineData("1.2.3.0", InstallOffer.OpenInstalled)]
    [InlineData("1.3.0.0", InstallOffer.OpenInstalled)] // never a downgrade
    public void An_installed_version_is_replaced_only_by_a_newer_one(string installed, InstallOffer expected) =>
        Assert.Equal(expected, Decide(installed: Version.Parse(installed)));

    [Fact]
    public void A_no_is_remembered_for_this_folder_and_version_only()
    {
        Assert.Equal(InstallOffer.None, Decide(declined: InstallRules.DeclinedKey(Download + @"\", Current) + "\r\n"));
        Assert.Equal(InstallOffer.Install, Decide(declined: InstallRules.DeclinedKey(Download, new Version(1, 2, 2))));
        Assert.Equal(InstallOffer.Install, Decide(declined: InstallRules.DeclinedKey(Download + " (1)", Current)));
    }

    [Fact]
    public void A_development_build_is_not_a_package()
    {
        var build = Write(@"src\NexaDock.App\bin\Debug\net10.0-windows", ("NexaDock.exe", "exe"), ("NexaDock.dll", "dll"));

        var files = InstallPackage.ReadFileList(build);

        Assert.Null(files);
        Assert.Equal(InstallOffer.None, Decide(build, isPackage: files is not null));
    }

    [Theory]
    [InlineData("")]
    [InlineData("NexaDock.dll")]
    [InlineData("NexaDock.exe\n..\\evil.dll")]
    [InlineData("NexaDock.exe\nC:\\Windows\\evil.dll")]
    public void A_file_list_that_is_empty_or_points_elsewhere_is_refused(string list) =>
        Assert.Null(InstallPackage.ReadFileList(Write("package", (InstallRules.FileListName, list))));

    [Fact]
    public void Copies_only_the_listed_files_and_deletes_nothing()
    {
        var source = Write("Downloads",
            (InstallRules.FileListName, "NexaDock.exe\r\nNexaDock.dll\r\nhr\\texts.dll\r\n"),
            ("NexaDock.exe", "new exe"), ("NexaDock.dll", "new dll"), (@"hr\texts.dll", "hr"), ("tax return.pdf", "private"));
        var target = Write("Programs", ("NexaDock.dll", "old dll"), ("mine.txt", "keep"));

        InstallPackage.Copy(source, target, InstallPackage.ReadFileList(source)!);

        Assert.Equal("new exe", File.ReadAllText(Path.Combine(target, "NexaDock.exe")));
        Assert.Equal("new dll", File.ReadAllText(Path.Combine(target, "NexaDock.dll")));
        Assert.Equal("hr", File.ReadAllText(Path.Combine(target, "hr", "texts.dll")));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(target, "mine.txt")));
        Assert.False(File.Exists(Path.Combine(target, "tax return.pdf")));
        Assert.Equal(5, Directory.GetFiles(source, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public void A_half_unzipped_package_changes_nothing()
    {
        var source = Write("half", (InstallRules.FileListName, "NexaDock.dll\nNexaDock.exe\nmissing.dll"), ("NexaDock.exe", "exe"), ("NexaDock.dll", "new"));
        var target = Write("Programs", ("NexaDock.dll", "old"));

        Assert.Throws<FileNotFoundException>(() => InstallPackage.Copy(source, target, InstallPackage.ReadFileList(source)!));

        Assert.Equal("old", File.ReadAllText(Path.Combine(target, "NexaDock.dll")));
        Assert.False(File.Exists(Path.Combine(target, "NexaDock.exe")));
    }

    [Fact]
    public void A_copy_that_is_cut_short_leaves_no_new_exe()
    {
        var source = Write("source", (InstallRules.FileListName, "NexaDock.exe\nNexaDock.dll"), ("NexaDock.exe", "exe"), ("NexaDock.dll", "new"));
        var target = Write("Programs", ("NexaDock.dll", "old"));

        using (File.Open(Path.Combine(target, "NexaDock.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.ThrowsAny<IOException>(() => InstallPackage.Copy(source, target, InstallPackage.ReadFileList(source)!));
        }

        Assert.False(File.Exists(Path.Combine(target, "NexaDock.exe"))); // so the next start offers the install again
    }

    private string Write(string folder, params (string Name, string Text)[] files)
    {
        var dir = Path.Combine(_root, folder);
        foreach (var (name, text) in files)
        {
            var path = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }

        return dir;
    }
}
