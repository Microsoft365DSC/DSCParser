using DSCParser.PSDSC;
using Xunit;

namespace DSCParser.Tests;

public class JsonReaderTests
{
    [Theory]
    [InlineData("\"text\"", "text")]
    [InlineData("\"\"", "")]
    [InlineData(@"""a\""\\\/\b\f\n\r\t\u00e4""", "a\"\\/\b\f\n\r\t\u00e4")]
    [InlineData("42", 42L)]
    [InlineData("-7", -7L)]
    [InlineData("-2.5e3", -2500d)]
    [InlineData(" true ", true)]
    [InlineData("false", false)]
    [InlineData("null", null)]
    public void Parse_WithASimpleValue_ShouldReturnIt(string json, object? expected)
    {
        Assert.Equal(expected, JsonReader.Parse(json));
    }

    [Fact]
    public void Parse_WithNestedValues_ShouldKeepOrderAndCase()
    {
        Dictionary<string, object?> result = Assert.IsType<Dictionary<string, object?>>(
            JsonReader.Parse("""{ "b": [1, {}, [], "x"], "B": { "inner": null }, "a": true }"""));

        Assert.Equal(["b", "B", "a"], result.Keys);
        object?[] values = Assert.IsType<object?[]>(result["b"]);
        Assert.Equal(4, values.Length);
        Assert.Equal(1L, values[0]);
        Assert.Empty(Assert.IsType<Dictionary<string, object?>>(values[1]));
        Assert.Empty(Assert.IsType<object?[]>(values[2]));
        Assert.True(Assert.IsType<Dictionary<string, object?>>(result["B"]).ContainsKey("inner"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{\"a\":1")]
    [InlineData("{\"a\" 1}")]
    [InlineData("{a:1}")]
    [InlineData("[1,]")]
    [InlineData("[1 2]")]
    [InlineData("\"open")]
    [InlineData(@"""\x""")]
    [InlineData(@"""\u00g0""")]
    [InlineData(@"""\u00")]
    [InlineData("tru")]
    [InlineData("1.2.3")]
    [InlineData("{} {}")]
    public void Parse_WithInvalidJson_ShouldThrowWithThePosition(string json)
    {
        FormatException exception = Assert.Throws<FormatException>(() => JsonReader.Parse(json));

        Assert.Contains("at position", exception.Message, StringComparison.Ordinal);
    }
}
