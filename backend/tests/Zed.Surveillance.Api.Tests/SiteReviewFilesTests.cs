using Zed.Portal.Features.Staff.SiteReview;

namespace Zed.Surveillance.Api.Tests;

/// <summary>
/// 2026-12-24 (full application run): the unit's NC reply photos of a surveillance round are stored by the surveillance app server;
/// the assessor's page asked only main's app folder for them and showed no photo.
/// </summary>
public sealed class SiteReviewFilesTests
{
    private const string Reply = "mobileapi/Photos/ZEDMSME000001/Silver/Evidences/P1.jpg";

    [Fact]
    public void A_surveillance_reply_photo_is_also_looked_for_in_the_surveillance_apps_folder()
    {
        var found = SiteReviewFiles.StorageCandidates(Reply, "ZEDMSME000001", surveillance: true).ToList();
        Assert.Equal(Reply, found[0]);   // main's evidences first
        Assert.Contains("surveillancemobileapi/Photos/ZEDMSME000001/Silver/Evidences/P1.jpg", found);
    }

    [Fact]
    public void Main_looks_only_in_its_own_folder() =>
        Assert.DoesNotContain(SiteReviewFiles.StorageCandidates(Reply, "ZEDMSME000001"), p => p.StartsWith("surveillance", StringComparison.Ordinal));
}
