using NexaDock.Core.Productivity;

namespace NexaDock.Tests;

public class NoteBookTests
{
    [Fact]
    public void Old_single_note_becomes_the_first_sticky_note()
    {
        var state = NoteBook.Load(null, "LaPerle 92665");

        var note = Assert.Single(state.Notes);
        Assert.Equal("LaPerle 92665", note.Text);
        Assert.Equal(note.Id, state.ActiveId);
    }

    [Fact]
    public void Notes_round_trip_with_colour_pictures_and_open_note()
    {
        var a = StickyNote.Create(0) with { Text = "a" };
        var b = StickyNote.Create(3) with { Text = "b\nsecond", Images = ["x.png"] };

        var loaded = NoteBook.Load(NoteBook.Save(new NoteBookState([a, b], b.Id)), "ignored");

        Assert.Equal(2, loaded.Notes.Count);
        Assert.Equal(b.Id, loaded.ActiveId);
        Assert.Equal(3, loaded.Notes[1].Color);
        Assert.Equal(["x.png"], loaded.Notes[1].Images);
        Assert.Equal("b", loaded.Notes[1].Title);
    }

    [Fact]
    public void Picture_names_that_escape_the_notes_folder_are_dropped()
    {
        var bad = StickyNote.Create() with { Images = ["../../secret.png", @"a\b.png","C:x.png", "ok.png", "doc.txt"] };

        var loaded = NoteBook.Load(NoteBook.Save(new NoteBookState([bad], bad.Id)), null);

        Assert.Equal(["ok.png"], loaded.Notes[0].Images);
    }

    [Fact]
    public void Broken_json_falls_back_to_one_note_and_new_notes_pick_unused_colours()
    {
        Assert.Equal("kept", Assert.Single(NoteBook.Load("""{"notes":[null,{"id":"a","text":"kept"}]}""", null).Notes).Text);
        var state = NoteBook.Load("{not json", null);
        Assert.Single(state.Notes);

        Assert.Equal(1, NoteBook.NextColor([StickyNote.Create(0)]));
        Assert.Equal(2, NoteBook.NextColor([StickyNote.Create(0), StickyNote.Create(1)]));
    }

    [Fact]
    public void A_first_note_edited_by_an_older_version_is_picked_up()
    {
        var a = StickyNote.Create(0) with { Text = "old" };
        var b = StickyNote.Create(1) with { Text = "second" };
        var json = NoteBook.Save(new NoteBookState([a, b], b.Id));

        var loaded = NoteBook.Load(json, "edited in 0.8");

        Assert.Equal("edited in 0.8", loaded.Notes[0].Text);
        Assert.Equal("second", loaded.Notes[1].Text);
        Assert.Equal("old", NoteBook.Load(json, "old").Notes[0].Text);
    }
}
