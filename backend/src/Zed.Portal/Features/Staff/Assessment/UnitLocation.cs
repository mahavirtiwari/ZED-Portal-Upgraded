using System.Globalization;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// 2026-12-01 (the owner, ZEDM000023 Bronze): the unit's location on Main's Assessment Details and Remote Assessment pages is
/// the coordinates of its Site Exterior photo (set 8 of SP_ASSESSMENT_DA_DETAILS, first round), the row set 9 reads while the
/// case is at desktop assessment. Once ModeOfAssessment turns 'Remote Assessment' set 9 reads the product photo instead, so
/// both pages showed other (or no) coordinates than the desktop assessor saw. Set 9 stays the fallback for a unit whose Site
/// Exterior photo carries none.
/// </summary>
internal static class UnitLocation
{
    /// <summary>The row holding the unit's Latitude/Longitude, or null.</summary>
    public static IDictionary<string, object?>? Row(ResultSets da) =>
        da[8].FirstOrDefault(p => p.Text("PhotoType") == "SiteExteriorPhotos" && p.Text("NcCount") is "" or "0"
            && Coordinate(p.Text("Latitude")) && Coordinate(p.Text("Longitude")))
        ?? da[9].FirstOrDefault();

    /// <summary>A recorded latitude or longitude: a number other than 0 (0 is not a place a unit can be).</summary>
    private static bool Coordinate(string value) =>
        double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d != 0;
}
