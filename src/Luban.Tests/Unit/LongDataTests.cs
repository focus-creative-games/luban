using System.Globalization;
using System.Text.Json;
using Luban.DataLoader.Builtin.DataVisitors;
using Luban.Datas;
using Luban.Diagnostics;
using Luban.Types;
using Xunit;

namespace Luban.Tests.Unit;

public class LongDataTests
{
    private static DLong Parse(long value)
    {
        using var json = JsonDocument.Parse(value.ToString(CultureInfo.InvariantCulture));
        return (DLong)JsonDataCreator.Ins.Accept(TLong.Create(false, null, false), json.RootElement, null);
    }

    [Theory]
    [InlineData(-9007199254740991L)]
    [InlineData(0L)]
    [InlineData(9007199254740991L)]
    public void ReadsSafeInteger(long value) => Assert.Equal(value, Parse(value).Value);

    [Theory]
    [InlineData(long.MinValue)]
    [InlineData(-9007199254740992L)]
    [InlineData(9007199254740992L)]
    [InlineData(9007199254740993L)]
    [InlineData(long.MaxValue)]
    public void RejectsUnsafeIntegerDuringParsing(long value) =>
        Assert.Throws<LubanException>(() => Parse(value));
}
