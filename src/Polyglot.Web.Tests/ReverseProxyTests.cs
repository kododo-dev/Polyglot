using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Logging;

namespace Kododo.Polyglot.Web.Tests;

public class ReverseProxyTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" , ")]
    public void WithoutTrustedProxies_TheHeadersAreNotUsed(string? trustedProxies)
        => Assert.False(ReverseProxy.TryConfigure(new ForwardedHeadersOptions(), trustedProxies));

    [Fact]
    public void TrustedProxies_AreTheOnlyOnesTrusted()
    {
        var options = new ForwardedHeadersOptions();

        Assert.True(ReverseProxy.TryConfigure(options, "10.0.0.5, 172.16.0.0/12"));

        Assert.Equal(ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, options.ForwardedHeaders);
        Assert.Equal([IPAddress.Parse("10.0.0.5")], options.KnownProxies);
        Assert.Equal([System.Net.IPNetwork.Parse("172.16.0.0/12")], options.KnownIPNetworks);
    }

    [Theory]
    [InlineData("proxy.local")]
    [InlineData("10.0.0.0/99")]
    public void InvalidEntry_StopsTheStartup(string trustedProxies)
        => Assert.Throws<InvalidOperationException>(() => ReverseProxy.TryConfigure(new ForwardedHeadersOptions(), trustedProxies));

    [Theory]
    [InlineData("10.0.0.5", true)]
    [InlineData("::ffff:10.0.0.5", true)]
    [InlineData("172.18.0.2", true)]
    [InlineData("10.0.0.6", false)]
    public void IsTrusted_ChecksAddressesAndNetworks(string address, bool trusted)
    {
        var options = new ForwardedHeadersOptions();
        ReverseProxy.TryConfigure(options, "10.0.0.5, 172.16.0.0/12");

        Assert.Equal(trusted, ReverseProxy.IsTrusted(options, IPAddress.Parse(address)));
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }

    private static HttpContext Request(string address, string? forwardedFor)
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse(address);
        if (forwardedFor is not null)
            context.Request.Headers["X-Forwarded-For"] = forwardedFor;
        return context;
    }

    [Fact]
    public void ForwardedHeaders_WithoutTrustedProxies_AreReportedOnce()
    {
        var logger = new ListLogger();
        var warning = new UntrustedForwardedHeadersWarning(new ForwardedHeadersOptions(), behindProxy: false, logger);

        warning.Check(Request("172.18.0.2", "203.0.113.7"));
        warning.Check(Request("172.18.0.2", "203.0.113.8"));

        var message = Assert.Single(logger.Warnings);
        Assert.Contains("172.18.0.2", message);
        Assert.Contains("Polyglot__TrustedProxies", message);
    }

    [Fact]
    public void ForwardedHeaders_FromATrustedProxy_AreNotReported()
    {
        var options = new ForwardedHeadersOptions();
        ReverseProxy.TryConfigure(options, "172.16.0.0/12");
        var logger = new ListLogger();
        var warning = new UntrustedForwardedHeadersWarning(options, behindProxy: true, logger);

        warning.Check(Request("172.18.0.2", "203.0.113.7"));
        warning.Check(Request("10.0.0.9", null));

        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void ForwardedHeaders_FromAnotherAddress_AreReported()
    {
        var options = new ForwardedHeadersOptions();
        ReverseProxy.TryConfigure(options, "172.16.0.0/12");
        var logger = new ListLogger();
        var warning = new UntrustedForwardedHeadersWarning(options, behindProxy: true, logger);

        warning.Check(Request("10.0.0.9", "203.0.113.7"));

        Assert.Single(logger.Warnings);
    }
}
