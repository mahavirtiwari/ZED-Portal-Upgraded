using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Zed.Core.Http;
using Zed.Core.Security;

namespace Zed.Main.Api.Tests;

/// <summary>2026-12-13 (code review): the Sensitive rate limit counts a signed-in user per endpoint, not per address.</summary>
public sealed class SensitivePartitionTests
{
    private static DefaultHttpContext Call(ClaimsPrincipal? user)
    {
        var ctx = new DefaultHttpContext();
        ctx.Request.Path = "/api/msme/Checkout";
        ctx.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3");
        if (user is not null) ctx.User = user;
        return ctx;
    }

    [Fact]
    public void A_signed_in_user_has_its_own_bucket_per_endpoint()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ZedClaims.UserId, "ZEDM000016"), new Claim(ZedClaims.RoleId, "5"), new Claim(ClaimTypes.Name, "Acme Unit")], "Cookies"));
        Assert.Equal("u:ZEDM000016#5|/api/msme/checkout", ZedHostingExtensions.SensitivePartition(Call(user)));
    }

    [Fact]
    public void Anyone_not_signed_in_is_counted_by_address()
    {
        Assert.Equal("ip:10.1.2.3", ZedHostingExtensions.SensitivePartition(Call(null)));
        Assert.Equal("ip:10.1.2.3", ZedHostingExtensions.SensitivePartition(Call(new ClaimsPrincipal(new ClaimsIdentity()))));
    }
}
