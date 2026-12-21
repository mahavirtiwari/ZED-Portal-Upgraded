using Zed.Core.Assessment;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>
/// 2026-12-22 (migration 0264; the user: "In a particular checkpoint, till all evidences are not being opened, their respective
/// conformance level should not be visible"): the gate of a checkpoint's NC reply counts its own photos and the requirement's document.
/// </summary>
public sealed class NcReplyViewsTests
{
    private static NcReplyViews.FileRow Row(string kind, long id, string? option, bool viewed, string file = "f1", string? ext = "jpg") =>
        new() { Kind = kind, Id = id, OptionCode = option, FileName = file, Extension = ext, Viewed = viewed };

    [Fact]
    public void One_of_three_opened_stays_locked_and_three_of_three_unlocks()
    {
        var files = NcReplyViews.Shown([Row("evidence", 1, null, true, "EV1", null), Row("photo", 2, "01", false), Row("photo", 3, "1", false), Row("photo", 4, "2", false)]);
        var gate = NcReplyViews.For(files, "1");
        Assert.Equal((1, 3, true), (gate.Opened, gate.Total, gate.Locked));
        Assert.Equal("Open all evidences of the unit's reply to answer conformance (1 of 3 opened).", gate.Message);

        files = NcReplyViews.Shown([Row("evidence", 1, null, true, "EV1", null), Row("photo", 2, "01", true), Row("photo", 3, "1", true), Row("photo", 4, "2", false)]);
        Assert.False(NcReplyViews.For(files, "1").Locked);
        Assert.Null(NcReplyViews.FirstLocked(files, ["1"]));
        // Answering checkpoints 1 and 2 together: checkpoint 2 (its photo not opened, the document opened) holds it.
        var second = NcReplyViews.FirstLocked(files, ["1", "2"])!;
        Assert.Equal((1, 2), (second.Opened, second.Total));
    }

    [Fact]
    public void A_text_only_reply_and_files_the_pages_do_not_show_hold_nothing()
    {
        Assert.False(NcReplyViews.For([], "1").Locked);
        // A photo id that is not a plain file name, a non-picture, and a document id with a path are not shown, so not counted.
        var files = NcReplyViews.Shown([Row("photo", 2, "1", false, "../x"), Row("photo", 3, "1", false, "p3", "gif"), Row("evidence", 4, null, false, "a/b", null)]);
        Assert.Empty(files);
        // A requirement without checkpoints: its documents only; one file asks to view the reply.
        var one = NcReplyViews.For(NcReplyViews.Shown([Row("evidence", 1, null, false, "EV1", null), Row("photo", 2, "1", false)]), null);
        Assert.Equal((0, 1), (one.Opened, one.Total));
        Assert.Equal("View the unit's reply first to answer conformance.", one.Message);
    }
}
