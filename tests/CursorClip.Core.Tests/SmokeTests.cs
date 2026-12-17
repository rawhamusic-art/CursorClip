using CursorClip.Core.Models;
using Xunit;

namespace CursorClip.Core.Tests;

public class SmokeTests
{
    [Fact]
    public void DefaultAppSettings_HasExpectedDefaults()
    {
        var settings = new AppSettings();
        Assert.Equal(30, settings.Retention.MaxDays);
        Assert.Equal(1000, settings.Retention.MaxItems);
        Assert.Contains("1password", settings.ExcludedProcessNames);
        Assert.Contains("bitwarden", settings.ExcludedProcessNames);
        Assert.Contains("keepassxc", settings.ExcludedProcessNames);
    }
}
