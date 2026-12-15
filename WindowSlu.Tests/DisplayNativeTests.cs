using System.IO;
using WindowSlu.Services;

namespace WindowSlu.Tests;

// Read-only: lists the real displays of the test machine and never changes them.
[Collection("Native desktop")]
public class DisplayNativeTests
{
    [Fact]
    public void NativeStructuresHaveTheSizesWindowsExpects()
    {
        var sizes = WindowsDisplayPlatform.NativeSizes;
        Assert.Equal(72, sizes["DISPLAYCONFIG_PATH_INFO"]);
        Assert.Equal(64, sizes["DISPLAYCONFIG_MODE_INFO"]);
        Assert.Equal(84, sizes["DISPLAYCONFIG_SOURCE_DEVICE_NAME"]);
        Assert.Equal(420, sizes["DISPLAYCONFIG_TARGET_DEVICE_NAME"]);
        Assert.Equal(32, sizes["DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO"]);
        Assert.Equal(24, sizes["DISPLAYCONFIG_SET_ADVANCED_COLOR_STATE"]);
        Assert.Equal(220, sizes["DEVMODE"]);
    }

    [Fact]
    public void ListingTheRealDisplaysReturnsConsistentValues()
    {
        var service = new DisplayService(new WindowsDisplayPlatform(), Path.Combine(Path.GetTempPath(), "WindowSlu.DisplayNative", Guid.NewGuid().ToString("N"), "display-restore.json"));
        var displays = service.GetDisplays(); // a build machine may have no display at all: then the list is empty
        Assert.Null(service.LastError);
        Assert.True(displays.Count(d => d.IsPrimary) <= 1);
        foreach (var display in displays)
        {
            Assert.InRange(display.Width, 0, 32768);
            Assert.InRange(display.Height, 0, 32768);
            Assert.All(display.Modes, mode => Assert.True(mode.Width > 0 && mode.Height > 0));
            Assert.False(display.HdrEnabled && !display.HdrSupported);
            Assert.False(string.IsNullOrWhiteSpace(display.Summary));
        }
        Assert.False(service.CanRestore); // listing never saves a snapshot
    }
}
