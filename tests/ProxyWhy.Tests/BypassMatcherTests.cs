namespace ProxyWhy.Tests;

public class BypassMatcherTests
{
    [Theory]
    [InlineData("intranet", 443, "https", "<local>", true)]
    [InlineData("intranet.local", 443, "https", "<local>", false)]
    [InlineData("example.com", 443, "https", "<local>", false)]
    [InlineData("127.0.0.1", 443, "https", "<local>", false)]
    [InlineData("a.example.com", 443, "https", "*.example.com", true)]
    [InlineData("a.b.example.com", 443, "https", "*.example.com", true)]
    [InlineData("example.com", 443, "https", "*.example.com", false)]
    [InlineData("notexample.com", 443, "https", "*.example.com", false)]
    [InlineData("example.com", 443, "https", "example.com", true)]
    [InlineData("www.example.com", 443, "https", "example.com", false)]
    [InlineData("example.com", 443, "https", ".example.com", false)]
    [InlineData("example.com", 443, "https", "example.com:443", true)]
    [InlineData("example.com", 80, "https", "example.com:443", false)]
    [InlineData("a.example.com", 443, "https", "https://*.example.com", true)]
    [InlineData("a.example.com", 80, "http", "https://*.example.com", false)]
    [InlineData("10.1.2.3", 443, "https", "10.0.0.0/8", false)]
    [InlineData("anything", 443, "https", "*", true)]
    public void WinInet_rules(string host, int port, string scheme, string list, bool expected) =>
        Assert.Equal(expected, BypassMatcher.IsBypassed(host, port, scheme, list, BypassMatchOptions.WinInet));

    [Theory]
    [InlineData("example.com", "example.com", true)]
    [InlineData("www.example.com", "example.com", true)]
    [InlineData("notexample.com", "example.com", false)]
    [InlineData("example.com", ".example.com", true)]
    [InlineData("a.example.com", ".example.com", true)]
    [InlineData("example.com.", "example.com", true)]
    [InlineData("10.1.2.3", "10.0.0.0/8", true)]
    [InlineData("11.0.0.1", "10.0.0.0/8", false)]
    [InlineData("10.1.2.3", "10.0.0.0/32", false)]
    [InlineData("192.168.1.20", "192.168.1.0/24", true)]
    [InlineData("192.168.2.20", "192.168.1.0/24", false)]
    [InlineData("2001:db8::1", "2001:db8::/32", true)]
    [InlineData("2001:db9::1", "2001:db8::/32", false)]
    [InlineData("example.com", "*", true)]
    [InlineData("www.example.com", "*.example.com", false)]
    [InlineData("example.com", "example.com:443", false)]
    [InlineData("other.test", "example.com example.org", false)]
    [InlineData("example.com", "example.com example.org", true)]
    [InlineData("example.org", "example.com, example.org", true)]
    [InlineData("localhost", "<local>", false)]
    public void Curl_rules(string host, string list, bool expected) =>
        Assert.Equal(expected, BypassMatcher.IsBypassed(host, 443, "https", list, BypassMatchOptions.Curl));

    [Theory]
    [InlineData("www.example.com", "example.com", true)]
    [InlineData("intranet", "<local>", true)]
    [InlineData("example.com", "<local>", false)]
    [InlineData("10.1.2.3", "10.0.0.0/8", true)]
    [InlineData("example.com", "example.com:443", true)]
    [InlineData("example.com", "example.com:80", false)]
    [InlineData("a.example.com", "*.example.com", false)]
    public void Firefox_rules(string host, string list, bool expected) =>
        Assert.Equal(expected, BypassMatcher.IsBypassed(host, 443, "https", list, BypassMatchOptions.Firefox));

    [Fact]
    public void Firefox_port_is_honored()
    {
        Assert.True(BypassMatcher.IsBypassed("example.com", 443, "https", "example.com:443", BypassMatchOptions.Firefox));
        Assert.False(BypassMatcher.IsBypassed("example.com", 80, "https", "example.com:443", BypassMatchOptions.Firefox));
    }

    [Theory]
    [InlineData("example.com", ".example.com", true)]
    [InlineData("a.example.com", ".example.com", true)]
    [InlineData("example.com", "example.com", true)]
    [InlineData("www.example.com", "example.com", false)]
    [InlineData("example.com", "*", false)]
    [InlineData("10.1.2.3", "10.0.0.0/8", false)]
    [InlineData("example.com", "localhost, example.com", true)]
    [InlineData("example.com", "localhost example.com", false)]
    public void DotNet_rules(string host, string list, bool expected) =>
        Assert.Equal(expected, BypassMatcher.IsBypassed(host, 443, "https", list, BypassMatchOptions.DotNet));

    [Fact]
    public void Empty_list_is_not_a_bypass()
    {
        Assert.False(BypassMatcher.IsBypassed("example.com", 443, "https", null, BypassMatchOptions.WinInet));
        Assert.False(BypassMatcher.IsBypassed("example.com", 443, "https", "  ", BypassMatchOptions.Curl));
    }
}
