using Luban.Datas;
using Xunit;

namespace Luban.Tests;

public class DateTimeContextTests
{
    [Fact]
    public void DatesCaptureTheirTimeZoneWithoutAnActiveSession()
    {
        var instant = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Unspecified);
        var utc = new DDateTime(instant, TimeZoneInfo.Utc);
        var east = new DDateTime(
            instant,
            TimeZoneInfo.CreateCustomTimeZone("east", TimeSpan.FromHours(8), "east", "east")
        );
        Assert.Equal(8 * 3600, utc.UnixTime - east.UnixTime);
    }
}
