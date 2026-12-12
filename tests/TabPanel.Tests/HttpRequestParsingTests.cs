using TabPanel;
using Xunit;

namespace TabPanel.Tests;

public class HttpRequestParsingTests
{
    [Fact]
    public void RequestLine_ParsesValidHttp11Request()
    {
        Assert.True(HttpRequestParsing.TryParseRequestLine("GET /api/info HTTP/1.1", out var method, out var target, out var version));
        Assert.Equal("GET", method);
        Assert.Equal("/api/info", target);
        Assert.Equal("HTTP/1.1", version);
    }

    [Theory]
    [InlineData("GET / HTTP/2")]
    [InlineData("GET /")]
    [InlineData("GET  / HTTP/1.1")]
    [InlineData("GET / bad HTTP/1.1")]
    [InlineData("GET http://example.test/ HTTP/1.1")]
    public void RequestLine_RejectsMalformedOrUnsupportedRequest(string line)
    {
        Assert.False(HttpRequestParsing.TryParseRequestLine(line, out _, out _, out _));
    }

    [Fact]
    public void Header_RejectsInvalidName()
    {
        Assert.False(HttpRequestParsing.TryParseHeader("Bad Header: value", new Dictionary<string, string>()));
    }

    [Fact]
    public void Header_RejectsDuplicateContentLength()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Assert.True(HttpRequestParsing.TryParseHeader("Content-Length: 4", headers));
        Assert.False(HttpRequestParsing.TryParseHeader("content-length: 5", headers));
    }

    [Fact]
    public void ContentLength_RejectsTransferEncoding()
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Transfer-Encoding"] = "chunked"
        };
        Assert.False(HttpRequestParsing.TryGetContentLength(headers, 16384, out _));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("12x")]
    [InlineData("16385")]
    public void ContentLength_RejectsInvalidOrOversizedValues(string value)
    {
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Content-Length"] = value
        };
        Assert.False(HttpRequestParsing.TryGetContentLength(headers, 16384, out _));
    }

    [Fact]
    public void ContentLength_AllowsMissingLengthAsEmptyBody()
    {
        Assert.True(HttpRequestParsing.TryGetContentLength(new Dictionary<string, string>(), 16384, out var length));
        Assert.Equal(0, length);
    }

    [Fact]
    public void TokenOf_PrefersNonEmptyHeader()
    {
        var headers = new Dictionary<string, string>
        {
            ["X-Token"] = "header-token",
            ["Cookie"] = "tp_token=cookie-token"
        };

        Assert.Equal("header-token", HttpRequestParsing.TokenOf(headers, true));
    }

    [Fact]
    public void TokenOf_ReadsCookieWhenAllowed()
    {
        var headers = new Dictionary<string, string>
        {
            ["Cookie"] = "session=abc; tp_token=cookie-token; theme=dark"
        };

        Assert.Equal("cookie-token", HttpRequestParsing.TokenOf(headers, true));
    }

    [Fact]
    public void TokenOf_DoesNotReadCookieWhenDisallowed()
    {
        var headers = new Dictionary<string, string>
        {
            ["Cookie"] = "tp_token=cookie-token"
        };

        Assert.Null(HttpRequestParsing.TokenOf(headers, false));
    }

    [Fact]
    public void TokenOf_ReturnsNullWhenTokenIsMissing()
    {
        Assert.Null(HttpRequestParsing.TokenOf(new Dictionary<string, string>(), true));
    }

    [Fact]
    public void DeviceIdOf_PrefersExplicitHeader()
    {
        var headers = new Dictionary<string, string>
        {
            ["X-Device-ID"] = "android-device-id",
            ["Cookie"] = "tp_device_id=browser-device-id"
        };

        Assert.Equal("android-device-id", HttpRequestParsing.DeviceIdOf(headers));
    }

    [Fact]
    public void DeviceIdOf_ReadsCookieForWebClients()
    {
        var headers = new Dictionary<string, string>
        {
            ["Cookie"] = "session=abc; tp_device_id=browser-device-id; theme=dark"
        };

        Assert.Equal("browser-device-id", HttpRequestParsing.DeviceIdOf(headers));
    }

    [Fact]
    public void QueryValue_DecodesValue()
    {
        Assert.Equal("Final Fantasy X", HttpRequestParsing.QueryValue("page=1&id=Final%20Fantasy%20X", "id"));
    }

    [Fact]
    public void QueryValue_ReturnsEmptyWhenKeyIsMissing()
    {
        Assert.Equal("", HttpRequestParsing.QueryValue("page=1&name=TabPanel", "id"));
    }
}
