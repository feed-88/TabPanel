using TabPanel;
using Xunit;

namespace TabPanel.Tests;

public class HttpRequestParsingTests
{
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
