using DayBar.Services;

namespace DayBar.Tests;

public sealed class QuickParseTests
{
    [Theory]
    [InlineData("12月32日18点 提交")]
    [InlineData("11月31日 提交")]
    [InlineData("2月30日 提交")]
    [InlineData("13月1日 提交")]
    public void Parse_RejectsImpossibleDates(string input)
    {
        var result = QuickParse.Parse(input);

        Assert.NotNull(result.Error);
        Assert.Contains("日期", result.Error, StringComparison.Ordinal);
        Assert.False(result.HasDeadline);
        Assert.Null(result.Due);
    }

    [Theory]
    [InlineData("今天25:00 提交")]
    [InlineData("今天12:60 提交")]
    [InlineData("明天18点99分 提交")]
    public void Parse_RejectsImpossibleTimes(string input)
    {
        var result = QuickParse.Parse(input);

        Assert.NotNull(result.Error);
        Assert.Contains("时间", result.Error, StringComparison.Ordinal);
        Assert.False(result.HasDeadline);
    }

    [Fact]
    public void Parse_ParsesDateTimeDurationAndMetadata()
    {
        var result = QuickParse.Parse("明天 下午3点 学习C# 90分钟 学习 高 #开发组");

        Assert.Null(result.Error);
        Assert.Equal("学习C#", result.Title);
        Assert.Equal("学习", result.Category);
        Assert.Equal(0, result.Priority);
        Assert.Equal("开发组", result.Project);
        Assert.Equal(DateTime.Today.AddDays(1).AddHours(15), result.Start);
        Assert.Equal(result.Start.AddMinutes(90), result.Due);
        Assert.True(result.HasDeadline);
    }

    [Fact]
    public void Parse_MovesValidFebruary29ToNextLeapYear()
    {
        var result = QuickParse.Parse("2月29日 复盘");

        Assert.Null(result.Error);
        Assert.Equal(2, result.Start.Month);
        Assert.Equal(29, result.Start.Day);
        Assert.True(result.Start.Year >= DateTime.Today.Year);
    }

    [Fact]
    public void Parse_EmptyInputHasNoDeadline()
    {
        var result = QuickParse.Parse("  ");

        Assert.Null(result.Error);
        Assert.Equal("", result.Title);
        Assert.False(result.HasDeadline);
        Assert.Null(result.Due);
    }
}
