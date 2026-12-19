using System.Buffers.Binary;
using System.Xml.Linq;
using SceneSwitch.Desktop.Interop;
using SceneSwitch.Desktop.Tray;

namespace SceneSwitch.Tests;

/// <summary>
/// Slice 2.7 icon tests: validates the multi-size PNG-in-ICO binary layout of
/// <c>Assets/app.ico</c>, its csproj wiring, and that <see cref="AppIconLoader"/> returns usable
/// icons without a running WPF Application. No tray process or GUI is started.
/// </summary>
public sealed class DesktopIconTests
{
    private static readonly int[] ExpectedSizes = [16, 24, 32, 48, 64, 128, 256];

    [Fact]
    public void AppIcon_FileExistsAndHasReasonableSize()
    {
        var iconPath = FindDesktopAssetPath("app.ico");

        var info = new FileInfo(iconPath);
        Assert.True(info.Exists, $"Icon not found: {iconPath}");
        Assert.InRange(info.Length, 8 * 1024, 256 * 1024);
    }

    [Fact]
    public void AppIcon_HasStandardIcoHeaderWithSevenPngEntries()
    {
        var bytes = File.ReadAllBytes(FindDesktopAssetPath("app.ico"));

        Assert.True(bytes.Length >= 6 + (16 * ExpectedSizes.Length));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(0, 2)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2, 2)));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4, 2));
        Assert.Equal(ExpectedSizes.Length, count);

        var seenSizes = new List<int>();
        for (var index = 0; index < count; index++)
        {
            var entry = bytes.AsSpan(6 + (16 * index), 16);
            var width = entry[0] == 0 ? 256 : entry[0];
            var height = entry[1] == 0 ? 256 : entry[1];
            var colorCount = entry[2];
            var reserved = entry[3];
            var planes = BinaryPrimitives.ReadUInt16LittleEndian(entry[4..6]);
            var bitCount = BinaryPrimitives.ReadUInt16LittleEndian(entry[6..8]);
            var payloadLength = BinaryPrimitives.ReadUInt32LittleEndian(entry[8..12]);
            var payloadOffset = BinaryPrimitives.ReadUInt32LittleEndian(entry[12..16]);

            Assert.Equal(width, height);
            Assert.Equal(0, colorCount);
            Assert.Equal(0, reserved);
            Assert.Equal(1, planes);
            Assert.Equal(32, bitCount);
            Assert.True(payloadLength > 64, $"Payload for {width}px is suspiciously small.");
            Assert.True((long)payloadOffset + payloadLength <= bytes.Length, $"Payload for {width}px overruns the file.");

            var payload = bytes.AsSpan((int)payloadOffset, (int)payloadLength);
            byte[] pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            Assert.True(payload[..8].SequenceEqual(pngSignature), $"Payload for {width}px is not a PNG.");

            var pngWidth = BinaryPrimitives.ReadUInt32BigEndian(payload[16..20]);
            var pngHeight = BinaryPrimitives.ReadUInt32BigEndian(payload[20..24]);
            Assert.Equal((uint)width, pngWidth);
            Assert.Equal((uint)height, pngHeight);

            seenSizes.Add(width);
        }

        Assert.Equal(ExpectedSizes, seenSizes.ToArray());
    }

    [Fact]
    public void AppIcon_EntriesUseDistinctNonOverlappingPayloadsOrderedBySize()
    {
        var bytes = File.ReadAllBytes(FindDesktopAssetPath("app.ico"));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4, 2));
        var ranges = new List<(uint Offset, uint Length)>();
        for (var index = 0; index < count; index++)
        {
            var entry = bytes.AsSpan(6 + (16 * index), 16);
            ranges.Add((
                BinaryPrimitives.ReadUInt32LittleEndian(entry[12..16]),
                BinaryPrimitives.ReadUInt32LittleEndian(entry[8..12])));
        }

        Assert.True(ranges[0].Offset >= 6 + (16 * count));
        for (var index = 1; index < ranges.Count; index++)
        {
            var previous = ranges[index - 1];
            var current = ranges[index];
            Assert.Equal(previous.Offset + previous.Length, current.Offset);
            Assert.True(current.Length > previous.Length, "Larger icon entries must carry larger PNG payloads.");
        }
    }

    [Fact]
    public void AppIconLoader_WithoutWpfApplication_ReturnsUsableOwnedDrawingIcon()
    {
        Assert.Null(System.Windows.Application.Current);

        var icon = AppIconLoader.TryLoadDrawingIcon(out var ownsIcon);

        try
        {
            Assert.NotNull(icon);
            Assert.True(ownsIcon, "The embedded icon should decode into a caller-owned Icon copy.");
            Assert.True(icon.Width > 0 && icon.Height > 0);
            using var cloned = (System.Drawing.Icon)icon.Clone();
            Assert.True(cloned.Width > 0);
        }
        finally
        {
            if (ownsIcon)
            {
                icon.Dispose();
            }
        }
    }

    [Fact]
    public void AppIconLoader_TryLoadDrawingIcon_ConvenienceOverload_ReturnsSameEmbeddedIcon()
    {
        using var icon = AppIconLoader.TryLoadDrawingIcon();

        Assert.NotNull(icon);
        Assert.True(icon.Width > 0 && icon.Height > 0);
    }

    [Fact]
    public void AppIconLoader_WithoutWpfApplication_ReturnsFrozenImageSource()
    {
        var imageSource = AppIconLoader.TryLoadImageSource();

        var frame = Assert.IsAssignableFrom<System.Windows.Media.Imaging.BitmapFrame>(imageSource);
        Assert.True(frame.IsFrozen);
        Assert.True(frame.PixelWidth >= 16 && frame.PixelHeight >= 16);
    }

    [Fact]
    public void DesktopProject_DeclaresApplicationIconAndResource()
    {
        var projectPath = FindDesktopProjectPath();
        var document = XDocument.Load(projectPath);

        var applicationIcon = document.Descendants()
            .Single(e => e.Name.LocalName == "ApplicationIcon")
            .Value
            .Replace('/', '\\')
            .Trim();
        Assert.Equal(@"Assets\app.ico", applicationIcon);

        var resourceInclude = document.Descendants()
            .Where(e => e.Name.LocalName == "Resource")
            .Select(e => e.Attribute("Include")?.Value.Replace('/', '\\').Trim())
            .ToArray();
        Assert.Contains(@"Assets\app.ico", resourceInclude);
    }

    [Fact]
    public void DesktopTrayHost_SourceUsesAppIconLoaderAndDisposesOwnedIcon()
    {
        var source = File.ReadAllText(Path.Combine(
            Path.GetDirectoryName(FindDesktopProjectPath())!,
            "Tray",
            "DesktopTrayHost.cs"));

        Assert.Contains("AppIconLoader.TryLoadDrawingIcon", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Icon = System.Drawing.SystemIcons.Application", source, StringComparison.Ordinal);
        Assert.Contains("_ownedIcon", source, StringComparison.Ordinal);
    }

    [Fact]
    public void DesktopTrayHost_TrayMenuConstantsStillContainExit()
    {
        // Guards against accidental churn in the tray host while the icon wiring changed.
        Assert.Equal("Exit", TrayMenuKinds.Exit);
    }

    private static string FindDesktopProjectPath()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            var candidate = Path.Combine(directory.FullName, "src", "SceneSwitch.Desktop", "SceneSwitch.Desktop.csproj");
            if (File.Exists(candidate))
            {
                return candidate;
            }

            directory = directory.Parent;
        }

        throw new FileNotFoundException("Could not locate src/SceneSwitch.Desktop/SceneSwitch.Desktop.csproj above the test output directory.");
    }

    private static string FindDesktopAssetPath(string fileName)
    {
        var projectPath = FindDesktopProjectPath();
        var candidate = Path.Combine(Path.GetDirectoryName(projectPath)!, "Assets", fileName);
        if (!File.Exists(candidate))
        {
            throw new FileNotFoundException($"Could not locate desktop asset: {candidate}");
        }

        return candidate;
    }
}
