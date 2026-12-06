using System.Net;
using System.Threading.RateLimiting;
using Kododo.Polyglot.Web.Api;
using Microsoft.AspNetCore.Http;

namespace Kododo.Polyglot.Web.Tests;

public class RateLimitTests
{
    [Fact]
    public void KeyLimit_IsCountedPerKey()
    {
        using var limiter = new ApiKeyRateLimiter(requestsPerMinute: 1);

        using (var first = limiter.AttemptAcquire("aaaaaaaa"))
            Assert.True(first.IsAcquired);
        using (var again = limiter.AttemptAcquire("aaaaaaaa"))
            Assert.False(again.IsAcquired);
        using (var other = limiter.AttemptAcquire("bbbbbbbb"))
            Assert.True(other.IsAcquired);
    }

    [Fact]
    public void AddressLimit_MustBePositive()
        => Assert.Throws<InvalidOperationException>(() => new ApiOptions { RequestsPerMinutePerAddress = 0 }.Validate());

    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7")]
    [InlineData("::ffff:203.0.113.7", "203.0.113.7")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:2::1", "2001:db8:1:2::/64")]
    [InlineData("2001:db8:1:3::1", "2001:db8:1:3::/64")]
    [InlineData(null, "unknown")]
    public void AddressPartition_GroupsIPv6By64_AndMapsIPv4(string? address, string expected)
        => Assert.Equal(expected, ClientAddress.PartitionKey(address is null ? null : IPAddress.Parse(address)));

    private static HttpContext Request(string address, string apiKey)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        context.Request.Headers.Authorization = "Bearer " + apiKey;
        return context;
    }

    [Fact]
    public void AddressLimit_RandomKeysFromOneIPv6Network_GetRejected()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => ApiExtensions.AddressPartition(ctx, requestsPerMinute: 2));

        // A new address of the same /64 and a new key on every request: the budget is still shared.
        var acquired = new[]
        {
            Request("2001:db8:1:2::1", "pg_aaaaaaaa_x"),
            Request("2001:db8:1:2::2", "pg_bbbbbbbb_x"),
            Request("2001:db8:1:2:ffff::3", "pg_cccccccc_x"),
        }.Select(ctx =>
        {
            using var lease = limiter.AttemptAcquire(ctx);
            return lease.IsAcquired;
        }).ToArray();

        Assert.Equal([true, true, false], acquired);

        using var otherNetwork = limiter.AttemptAcquire(Request("2001:db8:1:3::1", "pg_dddddddd_x"));
        Assert.True(otherNetwork.IsAcquired);
    }

    [Fact]
    public void AddressLimit_IPv4MappedAddress_SharesTheBudgetOfItsIPv4Address()
    {
        using var limiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => ApiExtensions.AddressPartition(ctx, requestsPerMinute: 1));

        using (var first = limiter.AttemptAcquire(Request("203.0.113.7", "pg_aaaaaaaa_x")))
            Assert.True(first.IsAcquired);
        using (var mapped = limiter.AttemptAcquire(Request("::ffff:203.0.113.7", "pg_bbbbbbbb_x")))
            Assert.False(mapped.IsAcquired);
    }
}
