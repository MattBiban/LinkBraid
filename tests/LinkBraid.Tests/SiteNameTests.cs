using LinkBraid.Core.Combining;

namespace LinkBraid.Tests;

public class SiteNameTests
{
    [Theory]
    [InlineData("example.com", "example.com")]
    [InlineData("cdn.video.example.com", "example.com")]
    [InlineData("WWW.Example.COM.", "example.com")]
    [InlineData("online.bank.com.lb", "bank.com.lb")]
    [InlineData("www.shop.co.uk", "shop.co.uk")]
    [InlineData("co.uk", "co.uk")]
    [InlineData("localhost", "localhost")]
    [InlineData("93.184.216.34", "93.184.216.34")]
    public void A_site_is_the_part_someone_can_register(string host, string site) => Assert.Equal(site, SiteName.Of(host));
}
