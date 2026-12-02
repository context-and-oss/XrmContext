using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation;

namespace DataverseProxyGenerator.Tests.Localization;

public sealed class TableBaseLanguageTests
{
    [Theory]
    [InlineData(1033, 1031, "Base")]
    [InlineData(1031, 1033, "German")]
    [InlineData(1033, null, "Base")]
    [InlineData(1031, null, "German")]
    public void BuildTable_UsesBaseLanguageForTablePrimaryIdAndAlternateKeys(int baseLanguageCode, int? userLanguageCode, string expectedPrefix)
    {
        var entity = MetadataLocalizationTestHelper.CreateEntity(userLanguageCode);

        var table = MetadataLocalizationTestHelper.BuildTable(entity, baseLanguageCode);

        Assert.Equal($"{expectedPrefix} table", table.DisplayName);
        Assert.Equal($"{expectedPrefix} table description", table.Description);
        Assert.Equal($"{expectedPrefix} identifier", Assert.Single(table.Columns.OfType<PrimaryIdColumnModel>()).DisplayName);
        Assert.Equal($"{expectedPrefix} key", Assert.Single(table.Keys).DisplayName);
    }

    [Theory]
    [InlineData("Deprecated identifier", "German identifier", "name", true)]
    [InlineData("Base identifier", "Deprecated German", "name", false)]
    [InlineData("Base identifier", "German identifier", "Deprecated_logicalname", false)]
    [InlineData(null, "Deprecated German", "Deprecated_logicalname", false)]
    public void BuildTable_PrimaryIdDeprecationDependsOnlyOnBaseDisplayName(string? baseName, string userName, string primaryName, bool expectedObsolete)
    {
        var entity = MetadataLocalizationTestHelper.CreateEntity();
        var identifier = Assert.Single(entity.Attributes.Where(attribute => attribute.LogicalName == entity.PrimaryIdAttribute));
        identifier.DisplayName = MetadataLocalizationTestHelper.CreateLabel(baseName, userName);
        MetadataLocalizationTestHelper.SetProperty(entity, "PrimaryNameAttribute", primaryName);

        var table = MetadataLocalizationTestHelper.BuildTable(entity);

        Assert.Equal(expectedObsolete, Assert.Single(table.Columns.OfType<PrimaryIdColumnModel>()).IsObsolete);
    }

    [Fact]
    public void BuildTable_MissingBaseLabelsUseStableFallbacks()
    {
        var entity = MetadataLocalizationTestHelper.CreateEntity();
        entity.DisplayName = MetadataLocalizationTestHelper.CreateLabel(null, "German table");
        entity.Description = MetadataLocalizationTestHelper.CreateLabel(null, "German description");
        entity.Keys[0].DisplayName = MetadataLocalizationTestHelper.CreateLabel(null, "German key");
        var identifier = Assert.Single(entity.Attributes.Where(attribute => attribute.LogicalName == entity.PrimaryIdAttribute));
        identifier.DisplayName = MetadataLocalizationTestHelper.CreateLabel(null, "German identifier");

        var table = MetadataLocalizationTestHelper.BuildTable(entity);

        Assert.Equal(entity.LogicalName, table.DisplayName);
        Assert.Empty(table.Description);
        Assert.Empty(Assert.Single(table.Keys).DisplayName);
        Assert.Equal(entity.PrimaryIdAttribute, Assert.Single(table.Columns.OfType<PrimaryIdColumnModel>()).DisplayName);
    }

    [Fact]
    public void BuildTable_NullLabelsUseStableFallbacks()
    {
        var entity = MetadataLocalizationTestHelper.CreateEntity();
        entity.DisplayName = null;
        entity.Description = null;
        entity.Keys[0].DisplayName = null;
        var identifier = Assert.Single(entity.Attributes.Where(attribute => attribute.LogicalName == entity.PrimaryIdAttribute));
        identifier.DisplayName = null;

        var table = MetadataLocalizationTestHelper.BuildTable(entity);

        Assert.Equal(entity.LogicalName, table.DisplayName);
        Assert.Empty(table.Description);
        Assert.Empty(Assert.Single(table.Keys).DisplayName);
        Assert.Equal(entity.PrimaryIdAttribute, Assert.Single(table.Columns.OfType<PrimaryIdColumnModel>()).DisplayName);
    }

    [Fact]
    public void BuildTable_AppliesExistingMappingsToBaseDisplayNames()
    {
        var entity = MetadataLocalizationTestHelper.CreateEntity();
        entity.DisplayName = MetadataLocalizationTestHelper.CreateLabel("Ä table", "German table");
        entity.Description = MetadataLocalizationTestHelper.CreateLabel("Ä description", "German description");
        var identifier = Assert.Single(entity.Attributes.Where(attribute => attribute.LogicalName == entity.PrimaryIdAttribute));
        identifier.DisplayName = MetadataLocalizationTestHelper.CreateLabel("Ä identifier", "German identifier");
        var mappings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Ä"] = "Ae" };

        var table = MetadataLocalizationTestHelper.BuildTable(entity, mappings: mappings);

        Assert.Equal("Ae table", table.DisplayName);
        Assert.Equal("Ä description", table.Description);
        Assert.Equal("Ae identifier", Assert.Single(table.Columns.OfType<PrimaryIdColumnModel>()).DisplayName);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Generate_TablePropertiesInterfacesAndKeysAreIndependentOfUserLanguage(bool singleFile)
    {
        var english = MetadataLocalizationTestHelper.BuildTable(MetadataLocalizationTestHelper.CreateEntity(1033));
        var german = MetadataLocalizationTestHelper.BuildTable(MetadataLocalizationTestHelper.CreateEntity(1031));

        var englishFiles = await GenerateAsync(english, singleFile);
        var germanFiles = await GenerateAsync(german, singleFile);

        Assert.Equal(englishFiles.Select(file => file.Filename), germanFiles.Select(file => file.Filename));
        Assert.Equal(englishFiles.Select(file => file.Content), germanFiles.Select(file => file.Content));
        var code = string.Join('\n', germanFiles.Select(file => file.Content));
        Assert.Contains("Display Name: Base table", code, StringComparison.Ordinal);
        Assert.Contains("Base table description", code, StringComparison.Ordinal);
        Assert.Contains("[DisplayName(\"Base column\")]", code, StringComparison.Ordinal);
        Assert.Contains("[DisplayName(\"Base identifier\")]", code, StringComparison.Ordinal);
        Assert.Contains("Base key alternate key", code, StringComparison.Ordinal);
        Assert.Contains("public interface ISample", code, StringComparison.Ordinal);
        Assert.DoesNotContain("German", code, StringComparison.Ordinal);
        var interfaceCode = singleFile ? code[code.IndexOf("public interface ISample", StringComparison.Ordinal)..] : Assert.Single(germanFiles.Where(file => file.Filename.Contains("ISample", StringComparison.Ordinal))).Content;
        Assert.Contains("Display Name: Base column", interfaceCode, StringComparison.Ordinal);
        Assert.Contains("Base column description", interfaceCode, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Deprecated base", "German name", true)]
    [InlineData("Base name", "Deprecated German", false)]
    public async Task Generate_ObsoleteAttributeDependsOnlyOnBaseDisplayName(string baseName, string userName, bool expectedObsolete)
    {
        var entity = MetadataLocalizationTestHelper.CreateEntity();
        var name = Assert.Single(entity.Attributes.Where(attribute => attribute.LogicalName == "name"));
        name.DisplayName = MetadataLocalizationTestHelper.CreateLabel(baseName, userName);
        var table = MetadataLocalizationTestHelper.BuildTable(entity);

        var files = await GenerateAsync(table, false);
        var code = Assert.Single(files.Where(file => string.Equals(Path.GetFileName(file.Filename), "Sample.cs", StringComparison.Ordinal))).Content;

        Assert.Equal(expectedObsolete, code.Contains("[ObsoleteAttribute()]", StringComparison.Ordinal));
    }

    private static async Task<List<GeneratedFile>> GenerateAsync(TableModel table, bool singleFile)
    {
        var interfaces = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal) { ["ISample"] = new[] { table.LogicalName } };
        var config = new XrmGenerationConfig("Output", "TestNamespace", "TestContext", interfaces, SingleFile: singleFile);
        return await new CSharpProxyGenerator().GenerateCodeAsync([table], [], config).ToListAsync();
    }
}