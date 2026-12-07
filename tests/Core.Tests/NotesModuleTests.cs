using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using DeskDot.Core.Modules;
using Xunit;

namespace DeskDot.Core.Tests;

public sealed class NotesModuleTests : IDisposable
{
    private readonly string _tempRoot = Path.Combine(
        Path.GetTempPath(),
        "DeskDot.NotesTests",
        Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task CreateEditAndChecklist_PersistsAcrossReloadAndUpdatesPinnedSummary()
    {
        AppPaths paths = new(_tempRoot);

        using (NotesModule module = new(paths))
        {
            await module.InitializeAsync();
            await module.CreateNoteCommand.ExecuteAsync(null);

            Assert.NotNull(module.SelectedNote);
            Assert.True(module.SelectedNote.IsPinned);

            module.SelectedNote.Title = "Sprint Prep";
            module.SelectedNote.Body = "Verify release checklist before shipping.";
            module.NewChecklistText = "Run release tests";
            await module.AddChecklistItemCommand.ExecuteAsync(null);

            ChecklistItemViewModel checkItem = Assert.Single(module.SelectedNote.Checklist);
            checkItem.IsChecked = true;
            await module.ToggleChecklistItemCommand.ExecuteAsync(checkItem);
            await module.PersistNowAsync();

            Assert.Equal("Sprint Prep", module.PinnedNoteTitle);
            Assert.Equal("1/1 checklist done", module.PinnedNotePreview);
        }

        using (NotesModule reloaded = new(paths))
        {
            await reloaded.InitializeAsync();
            NoteItemViewModel restored = Assert.Single(reloaded.Notes);
            Assert.Equal("Sprint Prep", restored.Title);
            Assert.Equal("Verify release checklist before shipping.", restored.Body);
            Assert.True(restored.IsPinned);
            Assert.True(Assert.Single(restored.Checklist).IsChecked);
            Assert.Equal("1/1 checklist done", reloaded.PinnedNotePreview);
        }
    }

    [Fact]
    public async Task TogglePinSelected_AllowsOnlyOnePinnedNote()
    {
        AppPaths paths = new(_tempRoot);
        using NotesModule module = new(paths);
        await module.InitializeAsync();

        await module.CreateNoteCommand.ExecuteAsync(null);
        NoteItemViewModel first = module.SelectedNote!;
        first.Title = "First Note";
        Assert.True(first.IsPinned);

        await module.CreateNoteCommand.ExecuteAsync(null);
        NoteItemViewModel second = module.SelectedNote!;
        second.Title = "Second Note";
        Assert.False(second.IsPinned);

        await module.TogglePinSelectedCommand.ExecuteAsync(null);
        Assert.True(second.IsPinned);
        NoteItemViewModel refreshedFirst = module.Notes.First(n => n.Title == "First Note");
        Assert.False(refreshedFirst.IsPinned);
        Assert.Equal("Second Note", module.PinnedNoteTitle);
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
}
