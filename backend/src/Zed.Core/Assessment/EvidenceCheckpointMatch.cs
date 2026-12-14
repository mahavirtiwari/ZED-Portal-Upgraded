using System.Text.RegularExpressions;

namespace Zed.Core.Assessment;

/// <summary>
/// 2026-12-14 (approved, option A): the field apps show each evidence on its own checkpoint. The questionnaire ties an evidence
/// to a checkpoint (dbo.Evidences.OptionCode); one entered before V4 belongs to the whole requirement, and the ZED SA app put all
/// of those on the requirement's last checkpoint. Until the Admin ties it in Questionnaire, such an evidence goes to the
/// checkpoint whose wording shares the most words with its name; when none shares a word, to the checkpoint at the evidence's
/// place among the requirement's untied evidences (the first to checkpoint 1, ..., the rest to the last). Only the apps' login
/// payloads use it; the saved rows and the server's checks keep the evidence untied (an untied evidence that is not available
/// still keeps the requirement from conforming, and its checkpoint cannot be Yes without its photo in the apps).
/// </summary>
public static partial class EvidenceCheckpointMatch
{
    /// <summary>Words that say nothing about which checkpoint an evidence belongs to.</summary>
    private static readonly HashSet<string> Ignored = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "with", "are", "was", "were", "has", "have", "had", "from", "that", "this", "these", "those", "its", "their",
        "all", "any", "each", "per", "into", "onto", "upon", "not", "but", "also", "being", "been", "which", "who", "whom", "where",
        "when", "there", "here", "unit", "msme", "photo", "photos", "copy", "copies", "document", "documents", "evidence", "evidences",
        "record", "records", "available", "maintained", "proof", "details", "list", "shall", "should", "must", "will", "may", "can",
    };

    [GeneratedRegex("[a-z0-9]+")]
    private static partial Regex WordRegex();

    /// <summary>The meaningful words of a text, lower case, a plural "s" taken off.</summary>
    public static HashSet<string> Words(string? text)
    {
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match m in WordRegex().Matches((text ?? "").ToLowerInvariant()))
        {
            var w = m.Value;
            if (w.Length < 3 || Ignored.Contains(w) || w.All(char.IsAsciiDigit)) continue;
            if (w.Length > 3 && w.EndsWith('s') && !w.EndsWith("ss", StringComparison.Ordinal)) w = w[..^1];
            if (!Ignored.Contains(w)) set.Add(w);
        }
        return set;
    }

    /// <summary>
    /// The checkpoint (its option code) of each untied evidence of one requirement, in the evidences' order; null when the
    /// requirement has no checkpoints.
    /// </summary>
    /// <param name="checkpoints">The requirement's checkpoints in order: option code and wording.</param>
    /// <param name="evidenceNames">The requirement's untied evidences in order.</param>
    public static IReadOnlyList<string?> Assign(IReadOnlyList<(string Code, string? Text)> checkpoints, IReadOnlyList<string?> evidenceNames)
    {
        if (checkpoints.Count == 0) return evidenceNames.Select(_ => (string?)null).ToList();
        var words = checkpoints.Select(c => Words(c.Text)).ToList();
        var result = new List<string?>(evidenceNames.Count);
        for (var i = 0; i < evidenceNames.Count; i++)
        {
            var mine = Words(evidenceNames[i]);
            int best = -1, bestScore = 0;
            for (var k = 0; k < checkpoints.Count; k++)
            {
                var score = words[k].Count(mine.Contains);
                if (score > bestScore) (best, bestScore) = (k, score);
            }
            if (best < 0) best = Math.Min(i, checkpoints.Count - 1);
            result.Add(checkpoints[best].Code);
        }
        return result;
    }
}
