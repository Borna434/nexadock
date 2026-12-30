using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Productivity;
using NexaDock.Core.Widgets;
using NexaDock.UI.ViewModels;
using NexaDock.UI.Widgets;

namespace NexaDock.Tests;

/// <summary>Notes and to-dos keep their content. Timers never tick here: nothing pumps the dispatcher.</summary>
public class ProductivityWidgetTests
{
    private const string BookKey = "notes.book";

    private sealed class MemoryStore : IKeyValueStore
    {
        private readonly Dictionary<string, string> _values = [];

        public int Writes { get; private set; }

        public string? Get(string key) => _values.GetValueOrDefault(key);

        public void Set(string key, string? value)
        {
            Writes++;
            if (value is null)
            {
                _values.Remove(key);
            }
            else
            {
                _values[key] = value;
            }
        }

        public IReadOnlyDictionary<string, string> GetAll() => _values;
    }

    private static string Book(string text)
    {
        var note = StickyNote.Create() with { Text = text };
        return NoteBook.Save(new NoteBookState([note], note.Id));
    }

    private static NoteBookModel Notes(IKeyValueStore store) =>
        new(store, new AppDataLocation(Path.Combine(Path.GetTempPath(), "nexadock-tests", "no-such-folder")));

    private static TodosWidget Todos(IKeyValueStore store) => new(WidgetPlacement.Create(WidgetTypes.Todos), store);

    private static void Add(TodosWidget widget, string text)
    {
        widget.NewText = text;
        widget.AddCommand.Execute(null);
    }

    [Fact]
    public void Closing_the_bar_after_a_restore_keeps_the_restored_notes()
    {
        var store = new MemoryStore();
        store.Set(BookKey, Book("old"));
        var model = Notes(store);

        store.Set(BookKey, Book("restored")); // what Import settings does before the restart
        model.Flush();

        Assert.Equal("restored", NoteBook.Load(store.Get(BookKey), null).Notes[0].Text);
    }

    [Fact]
    public void Opening_the_notes_writes_nothing()
    {
        var store = new MemoryStore();

        Notes(store).Flush();

        // When the database could not be read at start, an empty note must not replace the real ones.
        Assert.Equal(0, store.Writes);
    }

    [Fact]
    public void Typed_text_is_saved_when_the_bar_closes()
    {
        var store = new MemoryStore();
        var model = Notes(store);

        model.Active.Text = "typed";
        model.Flush();

        Assert.Equal("typed", NoteBook.Load(store.Get(BookKey), null).Notes[0].Text);
    }

    [Fact]
    public void A_deleted_picture_can_be_brought_back_until_the_notes_close()
    {
        var folder = Path.Combine(Path.GetTempPath(), "nexadock-tests", Guid.NewGuid().ToString("N"));
        try
        {
            var store = new MemoryStore();
            var model = new NoteBookModel(store, new AppDataLocation(folder));
            foreach (byte b in new byte[] { 1, 2, 3 })
            {
                model.PasteImageCommand.Execute(new[] { b });
            }

            var second = model.Active.Images[1];
            model.RemoveImageCommand.Execute(second);
            Assert.Equal(2, model.Active.Images.Count);
            Assert.True(model.CanRestoreImage);
            Assert.True(File.Exists(second.Path));

            model.RestoreImageCommand.Execute(null);
            Assert.Same(second, model.Active.Images[1]); // back in its old place
            Assert.False(model.CanRestoreImage);

            var first = model.Active.Images[0];
            model.RemoveImageCommand.Execute(first);
            model.RemoveImageCommand.Execute(second); // only the last one can be brought back
            Assert.False(File.Exists(first.Path));
            Assert.True(File.Exists(second.Path));

            model.Flush();
            Assert.False(File.Exists(second.Path));
            Assert.False(model.CanRestoreImage);
            Assert.Single(NoteBook.Load(store.Get(BookKey), null).Notes[0].Images);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Tasks_added_on_two_bars_are_all_kept()
    {
        var store = new MemoryStore();
        using var left = Todos(store);
        using var right = Todos(store);

        Add(left, "one");
        Add(right, "two");
        left.Items[0].Done = true;

        Assert.Equal(["one", "two"], right.Items.Select(i => i.Text));
        Assert.True(right.Items[0].Done);
        using var next = Todos(store);
        Assert.Equal(["one", "two"], next.Items.Select(i => i.Text));
    }

    [Fact]
    public void A_removed_bar_no_longer_follows_the_tasks()
    {
        var store = new MemoryStore();
        using var left = Todos(store);
        var right = Todos(store);
        right.Dispose();

        Add(left, "one");

        Assert.Empty(right.Items);
    }
}
