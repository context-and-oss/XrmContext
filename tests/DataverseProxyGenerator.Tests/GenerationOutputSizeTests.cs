using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation;

namespace DataverseProxyGenerator.Tests;

public sealed class GenerationOutputSizeTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LargeOutput_IsNotSilentlyTruncated(bool singleFile)
    {
        var table = new TableModel
        {
            SchemaName = "LargeEntity",
            LogicalName = "largeentity",
            DisplayName = "Large Entity",
            PrimaryIdAttribute = "largeentityid",
            Columns = Enumerable.Range(0, 120).Select(i => (ColumnModel)new StringColumnModel
            {
                SchemaName = $"Column{i}",
                LogicalName = $"column{i:D3}",
                DisplayName = $"Column {i}",
                Description = new string('x', 10_000),
            }).ToList(),
        };
        var config = new XrmGenerationConfig(
            "Output",
            "TestNamespace",
            "TestContext",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
            SingleFile: singleFile,
            NullableTypes: false);
        var files = await new CSharpProxyGenerator().GenerateCodeAsync(new[] { table }, Array.Empty<CustomApiModel>(), config).ToListAsync();
        var entityContent = singleFile ? Assert.Single(files).Content : files.Single(f => f.Filename.EndsWith("LargeEntity.cs", StringComparison.Ordinal)).Content;

        Assert.True(entityContent.Length > 1_048_576);
        Assert.Contains("public string Column119", entityContent, StringComparison.Ordinal);
        Assert.Contains("public static LargeEntity Retrieve", entityContent, StringComparison.Ordinal);
        var content = string.Join("\n", files.Select(f => f.Content));
        Assert.Contains("public class ExtendedEntity", content, StringComparison.Ordinal);
        Assert.Contains("public static class TableAttributeHelpers", content, StringComparison.Ordinal);
        Assert.Contains("public class TestContext : OrganizationServiceContext", content, StringComparison.Ordinal);
    }
}
