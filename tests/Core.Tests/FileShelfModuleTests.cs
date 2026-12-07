using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class FileShelfModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.FileShelfTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task AddFileReferences_StoresReferencesOnlyAndSupportsMultipleNamedShelves()
    {
        string appDir = Path.Combine(_tempRoot, "appdata");
        string sourceDir = Path.Combine(_tempRoot, "userfiles");
        Directory.CreateDirectory(sourceDir);

        string docPath = Path.Combine(sourceDir, "notes.txt");
        string imgPath = Path.Combine(sourceDir, "photo.jpg");
        await File.WriteAllTextAsync(docPath, "hello");
        await File.WriteAllBytesAsync(imgPath, [1, 2, 3, 4]);

        AppPaths paths = new(appDir);
        using (FileShelfModule module = new(paths))
        {
            await module.InitializeAsync();
            Assert.NotNull(module.SelectedShelf);
            Assert.Equal("Default", module.SelectedShelf.Name);

            int added = await module.AddFileReferencesAsync([docPath, docPath, imgPath]);
            Assert.Equal(2, added);
            Assert.Equal(2, module.SelectedShelf.Items.Count);
            Assert.DoesNotContain(Directory.GetFiles(appDir), f => Path.GetFileName(f) is "notes.txt" or "photo.jpg");

            module.NewShelfName = "Design Assets";
            await module.CreateShelfCommand.ExecuteAsync(null);
            Assert.Equal(2, module.Shelves.Count);
            Assert.Equal("Design Assets", module.SelectedShelf?.Name);
            Assert.Empty(module.SelectedShelf!.Items);
        }

        using (FileShelfModule reloaded = new(paths))
        {
            await reloaded.InitializeAsync();
            Assert.Equal(2, reloaded.Shelves.Count);
            Assert.Equal("Design Assets", reloaded.SelectedShelf?.Name);
            await reloaded.DeleteSelectedShelfCommand.ExecuteAsync(null);
            Assert.Single(reloaded.Shelves);
            Assert.Equal(2, reloaded.Shelves[0].Items.Count);
        }
    }

    [Fact]
    public async Task ConvertImage_ChecksMissingFilesAndInvokesWpfConverterDelegate()
    {
        string appDir = Path.Combine(_tempRoot, "appdata");
        string sourceDir = Path.Combine(_tempRoot, "images");
        Directory.CreateDirectory(sourceDir);

        string pngSource = Path.Combine(sourceDir, "capture.jpg");
        await File.WriteAllBytesAsync(pngSource, [0xFF, 0xD8, 0xFF]);

        // Test BuildUniqueOutputPath collision avoidance.
        string expected1 = FileShelfModule.BuildUniqueOutputPath(pngSource, ShelvedImageFormat.Png);
        Assert.Equal(Path.Combine(sourceDir, "capture_converted.png"), expected1);
        await File.WriteAllBytesAsync(expected1, [0x89]);
        string expected2 = FileShelfModule.BuildUniqueOutputPath(pngSource, ShelvedImageFormat.Png);
        Assert.Equal(Path.Combine(sourceDir, "capture_converted_1.png"), expected2);

        FakeImageConverter converter = new();
        AppPaths paths = new(appDir);
        using FileShelfModule module = new(paths, converter);
        await module.InitializeAsync();
        await module.AddFileReferencesAsync([pngSource]);

        ShelvedFileViewModel item = Assert.Single(module.SelectedShelf!.Items);
        Assert.True(item.IsImage);

        module.SelectedTargetFormat = ShelvedImageFormat.Tiff;
        await module.ConvertImageCommand.ExecuteAsync(item);
        Assert.Equal(1, converter.ConvertCalls);
        Assert.Equal(ShelvedImageFormat.Tiff, converter.LastFormat);
        Assert.Contains(".tiff", module.StatusMessage, StringComparison.OrdinalIgnoreCase);

        File.Delete(pngSource);
        await module.ConvertImageCommand.ExecuteAsync(item);
        Assert.Equal(1, converter.ConvertCalls);
        Assert.False(item.ExistsOnDisk);
        Assert.Contains("no longer exists", module.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private sealed class FakeImageConverter : IImageConverter
    {
        public int ConvertCalls { get; private set; }

        public ShelvedImageFormat LastFormat { get; private set; }

        public Task<string> ConvertAsync(
            string sourceFilePath,
            ShelvedImageFormat targetFormat,
            CancellationToken cancellationToken = default)
        {
            ConvertCalls++;
            LastFormat = targetFormat;
            return Task.FromResult(FileShelfModule.BuildUniqueOutputPath(sourceFilePath, targetFormat));
        }
    }
}
