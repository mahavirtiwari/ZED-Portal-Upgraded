using System.Globalization;
using Zed.Core.Data;

namespace Zed.Portal.Features.Staff.Assessment;

/// <summary>
/// The unit's location on every page is where the unit took its Site Exterior photo in the ZED MSME app.
/// 2026-12-01 (the owner, ZEDM000023 Bronze): set 8 of SP_ASSESSMENT_DA_DETAILS, first round; set 9 reads the product photo once
/// ModeOfAssessment turns 'Remote Assessment', so the pages showed other (or no) coordinates than the desktop assessor saw.
/// 2026-12-30 (the user: "if MSME captured site exterior picture, that will be the default location for all the checking"): the
/// same on surveillance, whose set 22 has the Site Exterior photo of the unit's certification (ZedLatitude / ZedLongitude) when
/// the surveillance round has none of its own. Set 9 stays the fallback for a unit whose Site Exterior photo carries no location.
/// </summary>
internal static class UnitLocation
{
    /// <summary>The unit's Latitude and Longitude, or null.</summary>
    public static Dictionary<string, object?>? Of(ResultSets da)
    {
        if (da[8].FirstOrDefault(p => p.Text("PhotoType") == "SiteExteriorPhotos" && p.Text("NcCount") is "" or "0"
                && Coordinate(p.Text("Latitude")) && Coordinate(p.Text("Longitude"))) is { } own)
            return Point(own.Text("Latitude"), own.Text("Longitude"));
        if (da[22].FirstOrDefault() is { } zed && Coordinate(zed.Text("ZedLatitude")) && Coordinate(zed.Text("ZedLongitude")))
            return Point(zed.Text("ZedLatitude"), zed.Text("ZedLongitude"));
        return da[9].FirstOrDefault() is { } row && Coordinate(row.Text("Latitude")) && Coordinate(row.Text("Longitude"))
            ? Point(row.Text("Latitude"), row.Text("Longitude")) : null;
    }

    private static Dictionary<string, object?> Point(string latitude, string longitude) =>
        new() { ["Latitude"] = latitude.Trim(), ["Longitude"] = longitude.Trim() };

    /// <summary>A recorded latitude or longitude: a number other than 0 (0 is not a place a unit can be).</summary>
    public static bool Coordinate(string value) =>
        double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d != 0;
}
