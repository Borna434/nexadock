using System.Xml.Linq;
using NexaDock.Core;

namespace NexaDock.Tests;

public class ProductVersionTests
{
    [Theory]
    [InlineData("0.8.3+5f1c2ab9", "0.8.3")]
    [InlineData("0.8.3", "0.8.3")]
    [InlineData(" ", null)]
    [InlineData(null, null)]
    public void Commit_suffix_is_dropped(string? raw, string? expected) =>
        Assert.Equal(expected, ProductInfo.CleanVersion(raw));

    [Fact]
    public void App_version_is_the_one_in_Directory_Build_props()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Directory.Build.props")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        var props = XDocument.Load(Path.Combine(dir!.FullName, "Directory.Build.props"));
        var version = props.Descendants("Version").First().Value.Trim();
        Assert.Equal(version, ProductInfo.Version);
    }
}
