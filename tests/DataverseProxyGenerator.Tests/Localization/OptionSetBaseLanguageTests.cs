using System.Reflection;
using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation;
using DataverseProxyGenerator.Core.Metadata;
using DataverseProxyGenerator.Core.Templates;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;
using EnumGenerator = DataverseProxyGenerator.Core.Generation.Generators.EnumGenerator;

namespace DataverseProxyGenerator.Tests.Localization;

public sealed class OptionSetBaseLanguageTests
{
    [Theory]
    [InlineData("picklist", false)]
    [InlineData("picklist", true)]
    [InlineData("multiselect", false)]
    [InlineData("multiselect", true)]
    [InlineData("state", false)]
    [InlineData("status", false)]
    public async Task Generate_UsesBaseLanguageRegardlessOfUserLanguage(string attributeType, bool isGlobal)
    {
        var englishAttribute = CreateAttribute(attributeType, isGlobal);
        var germanAttribute = CreateAttribute(attributeType, isGlobal);
        englishAttribute.OptionSet.Options[0].Label.UserLocalizedLabel = new LocalizedLabel("Active", 1033);
        germanAttribute.OptionSet.Options[0].Label.UserLocalizedLabel = new LocalizedLabel("Aktiv", 1031);
        var englishColumn = BuildColumn(englishAttribute, 1033);
        var germanColumn = BuildColumn(germanAttribute, 1033);

        var englishCode = await GenerateAsync(englishColumn);
        var germanCode = await GenerateAsync(germanColumn);

        Assert.Equal(englishCode, germanCode);
        Assert.Contains("Active = 1,", germanCode, StringComparison.Ordinal);
        Assert.Contains("[OptionSetMetadata(\"Active\", 1033)]", germanCode, StringComparison.Ordinal);
        Assert.Contains("[OptionSetMetadata(\"Aktiv\", 1031)]", germanCode, StringComparison.Ordinal);
        Assert.Equal(isGlobal, germanColumn.IsGlobalOptionset);
        Assert.Equal(attributeType == "multiselect", germanColumn.IsMultiSelect);
    }

    [Fact]
    public async Task Generate_UsesNonEnglishBaseLanguageWithoutUserLabel()
    {
        var attribute = CreateAttribute("picklist", false);
        attribute.OptionSet.Options[0].Label.UserLocalizedLabel = null;

        var column = BuildColumn(attribute, 1031);
        var code = await GenerateAsync(column);

        Assert.Contains("Aktiv = 1,", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Active = 1,", code, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task Generate_WithMissingBaseLabel_UsesNumericFallback(string? baseLabel)
    {
        var attribute = CreateAttribute("picklist", false);
        var label = attribute.OptionSet.Options[0].Label;
        label.LocalizedLabels.Clear();
        label.LocalizedLabels.Add(new LocalizedLabel("Aktiv", 1031));
        if (baseLabel is not null)
        {
            label.LocalizedLabels.Add(new LocalizedLabel(baseLabel, 1033));
        }

        label.UserLocalizedLabel = new LocalizedLabel("Aktiv", 1031);
        var column = BuildColumn(attribute, 1033);
        var code = await GenerateAsync(column);

        Assert.Contains("Option_1 = 1,", code, StringComparison.Ordinal);
        Assert.DoesNotContain("Aktiv = 1,", code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_WithNoLabel_UsesNumericFallback()
    {
        var attribute = CreateAttribute("picklist", false);
        attribute.OptionSet.Options[0].Label = null;

        var code = await GenerateAsync(BuildColumn(attribute, 1033));

        Assert.Contains("Option_1 = 1,", code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_AppliesLabelMappingsOnlyToMemberNames()
    {
        var attribute = CreateAttribute("picklist", false);
        attribute.OptionSet.Options[0].Label.LocalizedLabels[0].Label = "Äktiv";
        var mappings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Ä"] = "Ae" };

        var column = BuildColumn(attribute, 1033, mappings);
        var code = await GenerateAsync(column);

        Assert.Contains("Aektiv = 1,", code, StringComparison.Ordinal);
        Assert.Contains("[OptionSetMetadata(\"Äktiv\", 1033)]", code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Generate_LocalizationMetadataDoesNotDependOnUserLabelOrLabelOrder()
    {
        var firstAttribute = CreateAttribute("picklist", false);
        var secondAttribute = CreateAttribute("picklist", false);
        var labels = secondAttribute.OptionSet.Options[0].Label.LocalizedLabels;
        var firstLabel = labels[0];
        labels.RemoveAt(0);
        labels.Add(firstLabel);
        secondAttribute.OptionSet.Options[0].Label.UserLocalizedLabel = new LocalizedLabel("Actif", 1036);

        var firstCode = await GenerateAsync(BuildColumn(firstAttribute, 1033));
        var secondCode = await GenerateAsync(BuildColumn(secondAttribute, 1033));

        Assert.Equal(firstCode, secondCode);
    }

    private static EnumAttributeMetadata CreateAttribute(string attributeType, bool isGlobal)
    {
        EnumAttributeMetadata attribute = attributeType switch
        {
            "multiselect" => new MultiSelectPicklistAttributeMetadata(),
            "state" => new StateAttributeMetadata(),
            "status" => new StatusAttributeMetadata(),
            _ => new PicklistAttributeMetadata(),
        };
        attribute.LogicalName = "status";
        attribute.SchemaName = "Status";
        attribute.OptionSet = new OptionSetMetadata { Name = "TestOptionSet", IsGlobal = isGlobal };
        var label = new Label();
        label.LocalizedLabels.Add(new LocalizedLabel("Active", 1033));
        label.LocalizedLabels.Add(new LocalizedLabel("Aktiv", 1031));
        attribute.OptionSet.Options.Add(new OptionMetadata { Value = 1, Label = label });
        return attribute;
    }

    private static EnumColumnModel BuildColumn(EnumAttributeMetadata attribute, int baseLanguageCode, IReadOnlyDictionary<string, string>? mappings = null)
    {
        var config = new XrmFetchConfig([], [], string.Empty, mappings ?? new Dictionary<string, string>(StringComparer.Ordinal));
        var fetcher = new DataverseMetadataFetcher(null!, config);
        var method = typeof(DataverseMetadataFetcher).GetMethod("BuildColumnModel", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return Assert.IsType<EnumColumnModel>(method.Invoke(fetcher, [attribute, baseLanguageCode]));
    }

    private static async Task<string> GenerateAsync(EnumColumnModel column)
    {
        var context = new GenerationContext
        {
            Templates = new EmbeddedTemplateProvider(),
            Namespace = "TestNamespace",
            Version = "1.0.0",
        };
        var files = await new EnumGenerator().GenerateAsync(column, context).ToListAsync();
        return Assert.Single(files).Content;
    }
}