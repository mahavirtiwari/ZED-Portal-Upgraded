using Zed.Core.Forms;

namespace Zed.Main.Api.Tests.Staff;

/// <summary>2026-12-30 (rule 47): a question the answers' table cannot keep (dbo.EsgCheckList.Question, varchar(100)) is refused at the
/// Admin's save: a unit asked it could not send its checklist.</summary>
public sealed class EsgQuestionLengthTests
{
    private static string? Error(int question, int followUp)
    {
        var std = EsgChecklistFormat.Standard;
        var q = new EsgQuestion(null, new string('q', question), ["Yes", "No"], [new EsgFollowUp(null, "Yes", new string('f', followUp), "text_box", [])]);
        return EsgChecklistRules.Check(new EsgChecklistDefinition([std.Sections[0] with { Questions = [.. std.Sections[0].Questions, q] }, std.Sections[1]]), std).Error;
    }

    [Fact]
    public void A_question_has_up_to_100_characters_and_a_follow_up_500()
    {
        Assert.Null(Error(100, 500));
        Assert.Contains("question 9: please enter the question (up to 100 characters)", Error(101, 10));
        Assert.Contains("follow-up: please enter the question (up to 500 characters)", Error(100, 501));
        Assert.All(EsgChecklistFormat.Standard.Sections.SelectMany(s => s.Questions), q => Assert.InRange(q.Question.Length, 1, EsgChecklistRules.MaxQuestionLength));
    }
}
