using System.Text.Json;
using DSCParser.CSharp;
using DSCParser.PSDSC;
using Xunit;

namespace DSCParser.Tests;

public sealed class DscSchemaCacheFileTests : IDisposable
{
    private const string SourceName = "Contoso.psm1";

    private readonly string _folder = Directory.CreateTempSubdirectory("DscSchemaCacheFile").FullName;

    public DscSchemaCacheFileTests()
    {
        File.WriteAllText(Path.Combine(_folder, SourceName), "source");
    }

    public void Dispose()
    {
        DscKeywordRegistry.ClearKeywordTable();
        DscParser.ClearCaches();
        Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Read_WithAValidFile_ShouldReturnKeywordsAConfigurationCanUse()
    {
        DscSchemaCacheFile? cache = DscSchemaCacheFile.Read(WriteCache(), out string? skipReason);

        Assert.NotNull(cache);
        Assert.Null(skipReason);
        Assert.Equal("Contoso", cache.ModuleName);
        Assert.Equal(1, cache.Keywords.Count);

        DscParseResult result = DscParser.ParseConfiguration(
            """
            Configuration TenantConfig
            {
                Node localhost
                {
                    ContosoPolicy "Corp"
                    {
                        DisplayName = 'Corp'
                    }
                }
            }
            """,
            new DscParseOptions { Keywords = cache.Keywords });

        Assert.Equal("Corp", Assert.Single(result.Resources).ResourceInstanceName);
    }

    [Theory]
    [InlineData(3, 6, SourceName, "format version '3'")]
    [InlineData(2, 7, SourceName, SourceName)]
    [InlineData(2, 6, "Missing.psm1", "Missing.psm1")]
    public void Read_WithAFileThatDoesNotFit_ShouldReturnTheReason(int formatVersion, int sourceLength, string sourceName, string reason)
    {
        DscSchemaCacheFile? cache = DscSchemaCacheFile.Read(WriteCache(formatVersion, sourceLength, sourceName), out string? skipReason);

        Assert.Null(cache);
        Assert.Contains(reason, skipReason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Read_WithATruncatedFile_ShouldThrow(int lineCount)
    {
        string path = WriteCache();
        File.WriteAllLines(path, File.ReadAllLines(path).Take(lineCount));

        _ = Assert.Throws<InvalidDataException>(() => DscSchemaCacheFile.Read(path, out _));
    }

    private string WriteCache(int formatVersion = 2, int sourceLength = 6, string sourceName = SourceName)
    {
        object header = new
        {
            formatVersion,
            module = new { name = "Contoso", version = "2.0.0" },
            index = new Dictionary<string, int> { ["ContosoPolicy"] = 2 },
        };
        object sources = new Dictionary<string, object> { [sourceName] = new { length = sourceLength } };
        object keyword = SchemaCacheEntry.Build(
            "ContosoPolicy", "NameRequired", new Dictionary<string, string[]> { ["DisplayName"] = ["String"] }, "DisplayName");

        string path = Path.Combine(_folder, "DscSchemaCache.json");
        File.WriteAllLines(path, new[] { header, sources, keyword }.Select(line => JsonSerializer.Serialize(line)));
        return path;
    }
}
