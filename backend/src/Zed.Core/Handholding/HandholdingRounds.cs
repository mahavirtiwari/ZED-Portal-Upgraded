using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Zed.Core.Handholding;

/// <summary>
/// 2026-12-17 (the user: "at any certification level, only handholding will be taken once … If gold handholding taken at bronze
/// level, still at silver after getting silver certification, he can avail again gold handholding"): a unit may take the same
/// handholding level a second time (Gold at Bronze, then Gold again once Silver certified). The legacy consultancy tables key a
/// handholding by unit + level + milestone (no case number), and the procedures, the consultant app and the portal read the level
/// by name, so the earlier, finished round is kept aside under a round label (<c>GoldR1</c>, <c>GoldR2</c> …) in every one of those
/// tables before the new round starts. The live flow reads the plain level and sees only the new round; the earlier round stays
/// readable (reports, the unit's page, dashboards) through its label.
/// <para>
/// Files: the consultant app stores a round's photos under <c>{store}/{ZedId}/{Level}/…</c> with names that repeat every round
/// (<c>Opening Meeting Photo_om1.jpg</c>), and the portal its receipts as <c>{Level}_Milestone{n}_Payment_Receipt.pdf</c>. Each
/// writer moves the earlier round's files to the label (<see cref="MoveEarlierFolder"/>, <see cref="MoveEarlierReceipts"/>) before
/// its first write of the new round, leaving a mark so that it is done once; readers of an earlier round look under the label and,
/// while nothing was moved yet, under the plain level (<see cref="EarlierFolderMoved"/>).
/// </para>
/// </summary>
public static partial class HandholdingRounds
{
    public static readonly IReadOnlyList<string> Levels = ["Silver", "Gold", "ZEDX"];

    /// <summary>The stored value of an earlier round of a level (round 1 = the first round taken).</summary>
    public static string Label(string level, int round) => level + "R" + round.ToString(CultureInfo.InvariantCulture);

    /// <summary>The stored value for a level: the live round (no round) or an earlier one.</summary>
    public static string Stored(string level, int? round) => round is > 0 ? Label(level, round.Value) : level;

    /// <summary>An earlier round's label split into its level and round.</summary>
    public static bool TryParse(string? value, out string level, out int round)
    {
        level = "";
        round = 0;
        var m = LabelPattern().Match(value?.Trim() ?? "");
        if (!m.Success) return false;
        level = Levels.First(l => string.Equals(l, m.Groups["level"].Value, StringComparison.OrdinalIgnoreCase));
        round = int.Parse(m.Groups["round"].Value, CultureInfo.InvariantCulture);
        return true;
    }

    /// <summary>The level of a stored value (an earlier round's label or the level itself), else the value.</summary>
    public static string LevelOf(string? value) => TryParse(value, out var level, out _) ? level : value?.Trim() ?? "";

    /// <summary>T-SQL LIKE pattern of a level's earlier rounds.</summary>
    public static string Pattern(string level) => level + "[R][0-9]%";

    /// <summary>
    /// The tables of ZED_CONSULTANT that hold a handholding's level by name (found on a full case and a schema scan, 2026-12-17), and the column.
    /// Others hold it by the case's Id (MsmeCertifications) and follow it. Incentive tables (FinancialAssistance, Tu*, GstDetails …)
    /// carry the unit's certificate level, not a handholding, and stay.
    /// </summary>
    public static readonly IReadOnlyList<(string Table, string Column)> Tables =
    [
        ("MsmeCertifications", "Certification"), ("MsmeCertifications_moveback", "Certification"),
        ("AllotedCoAssessors", "Certification"), ("AllotedTechExperts", "Certification"), ("AssessorComments", "Certification"),
        ("ConsultancyBasicInformation", "CertificationType"), ("ConsultantDailyAttendance", "Certification"),
        ("ManualUpdatePaymentDetails", "Certification"), ("MeetingParticipants", "CertificationType"), ("Meetings", "CertificationType"),
        ("MsmeEvidences", "SectionType"), ("MsmeHistory", "CertificationType"), ("MsmeLocations", "Certification"),
        ("MsmeOptions", "SectionType"), ("MsmePaymentInfo", "Certification"), ("MsmePhotos", "Certification"),
        ("MsmeProducts", "Certification"), ("MsmeRawMaterials", "Certification"), ("MsmeRequirementBullets", "CertificationType"),
        ("MsmeRequirements", "SectionType"), ("MsmeSections", "SectionType"), ("MsmeSelfies", "Certification"),
        ("NcClosureDateHistory", "Certification"), ("PaymentGateWayTransactions", "Certification"), ("SaPhotos", "Certification"),
        ("SaProducts", "Certification"), ("SaRawMaterials", "Certification"), ("SaRequirementPhotos", "Certification"),
        ("ScreenshotPhotos", "Certification"), ("StateHandholdingPaymentDates", "CertificationLevel"), ("TrainingInfo", "CertificationType"),
        ("TrainingPhotos", "Certification"), ("UploadPhotoBackend", "Certification"),
        // Found by a schema scan (every table with the unit and a level column): sub-answers, the recommended technologies, the app forms.
        ("MsmeSubOptions", "SectionType"), ("RecommandedTechnologies", "Certification"), ("V4AppFormValues", "CertificationType"),
    ];

    /// <summary>
    /// Keeps a unit's finished round of a level aside under the next label, in one transaction: only when its milestone 3 is
    /// accepted (100), so a running handholding is never touched; a second call finds nothing left. Returns the label used
    /// (<c>Label</c>, null when nothing was kept aside). <paramref name="schema"/>: <c>ZED_CONSULTANT.dbo.</c> from the main
    /// database, <c>dbo.</c> on ZED_CONSULTANT. Parameters: @ZedId, @Level.
    /// </summary>
    public static string ArchiveSql(string schema)
    {
        var sb = new StringBuilder();
        sb.Append("SET XACT_ABORT ON; SET NOCOUNT ON; BEGIN TRAN; DECLARE @Label varchar(50) = NULL; ");
        sb.Append($"IF EXISTS (SELECT 1 FROM {schema}MsmeCertifications WITH (UPDLOCK, HOLDLOCK) WHERE ZedId = @ZedId AND Certification = @Level ");
        sb.Append("AND NcCount = 3 AND CertificationStatus = 100) BEGIN ");
        sb.Append($"SET @Label = @Level + 'R' + CAST(1 + (SELECT COUNT(DISTINCT Certification) FROM {schema}MsmeCertifications ");
        sb.Append("WHERE ZedId = @ZedId AND Certification LIKE @Level + '[R][0-9]%') AS varchar(5)); ");
        foreach (var (table, column) in Tables)
            sb.Append($"IF OBJECT_ID(N'{schema}{table}', N'U') IS NOT NULL UPDATE {schema}[{table}] SET [{column}] = @Label ")
              .Append($"WHERE ZedId = @ZedId AND [{column}] = @Level; ");
        // The unit row's paid mark of the level (the procedures' stepper and the web page read it): the new round is not paid yet.
        sb.Append($"IF @Level = 'Silver' UPDATE {schema}Msme SET IsSilverPaymentDone = 0 WHERE ZedId = @ZedId; ");
        sb.Append($"IF @Level = 'Gold' UPDATE {schema}Msme SET IsGoldPaymentDone = 0 WHERE ZedId = @ZedId; ");
        sb.Append("END; COMMIT; SELECT @Label AS Label;");
        return sb.ToString();
    }

    /// <summary>The number of earlier rounds of a level kept for a unit (the latest is that number). @ZedId, @Pattern.</summary>
    public static string RoundsSql(string schema) =>
        $"SELECT COUNT(DISTINCT Certification) AS Rounds FROM {schema}MsmeCertifications WHERE ZedId = @ZedId AND Certification LIKE @Pattern;";

    /// <summary>
    /// The photo paths of an earlier round as stored (<c>…/SaPhotos/{ZedId}/Gold/…</c>, written before the round was kept aside)
    /// pointed at its label's folder (<c>…/{ZedId}/GoldR1/…</c>, where <see cref="MoveEarlierFolder"/> put them) first, then as
    /// stored (nothing moved yet). Any other level: the paths as they are.
    /// </summary>
    public static IEnumerable<string?> EarlierPaths(IEnumerable<string?> paths, string zedId, string stored)
    {
        if (!TryParse(stored, out var level, out _))
        {
            foreach (var p in paths) yield return p;
            yield break;
        }
        var from = $"/{zedId}/{level}/";
        var to = $"/{zedId}/{stored}/";
        foreach (var p in paths)
        {
            if (p is not null && p.Replace('\\', '/').IndexOf(from, StringComparison.OrdinalIgnoreCase) is var i and >= 0)
                yield return string.Concat(p.Replace('\\', '/').AsSpan(0, i), to, p.Replace('\\', '/').AsSpan(i + from.Length));
            yield return p;
        }
    }

    /// <summary>The column of <see cref="RoundsSql"/> (COUNT: int).</summary>
    public sealed class RoundsRow
    {
        public int Rounds { get; init; }
    }

    /// <summary>
    /// Before the new round's first file in <c>{unitFolder}/{level}</c>: moves the earlier round's folder to
    /// <c>{unitFolder}/{label}</c>, or (no files then) creates the label's folder, which marks it done. Concurrent calls: the
    /// loser finds the label's folder.
    /// </summary>
    public static void MoveEarlierFolder(string unitFolder, string level, int round)
    {
        if (round <= 0) return;
        var target = Path.Combine(unitFolder, Label(level, round));
        if (Directory.Exists(target)) return;
        var source = Path.Combine(unitFolder, level);
        try
        {
            if (Directory.Exists(source)) Directory.Move(source, target);
            else Directory.CreateDirectory(target);
        }
        catch (IOException) when (Directory.Exists(target))
        {
        }
    }

    /// <summary>Whether an earlier round's folder was moved (else its files are still under the plain level).</summary>
    public static bool EarlierFolderMoved(string unitFolder, string label) => Directory.Exists(Path.Combine(unitFolder, label));

    /// <summary>
    /// Before the new round's first receipt in <paramref name="folder"/> (<c>PDFs/SA/{ZedId}</c>): renames the earlier round's
    /// <c>{level}_Milestone{n}_Payment_Receipt.pdf</c> to <c>{label}_Milestone{n}_…</c> and leaves <c>{label}.archived</c> as the mark.
    /// </summary>
    public static void MoveEarlierReceipts(string folder, string level, int round, Func<string, string> fileName)
    {
        if (round <= 0 || !Directory.Exists(folder)) return;
        var label = Label(level, round);
        var mark = Path.Combine(folder, label + ".archived");
        if (File.Exists(mark)) return;
        foreach (var n in new[] { "1", "2", "3" })
        {
            var source = Path.Combine(folder, fileName(level).Replace("{n}", n, StringComparison.Ordinal));
            var target = Path.Combine(folder, fileName(label).Replace("{n}", n, StringComparison.Ordinal));
            try
            {
                if (File.Exists(source) && !File.Exists(target)) File.Move(source, target);
            }
            catch (IOException)
            {
            }
        }
        try
        {
            File.WriteAllText(mark, "");
        }
        catch (IOException)
        {
        }
    }

    [GeneratedRegex(@"^(?<level>Silver|Gold|ZEDX)R(?<round>[1-9][0-9]{0,2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LabelPattern();
}
