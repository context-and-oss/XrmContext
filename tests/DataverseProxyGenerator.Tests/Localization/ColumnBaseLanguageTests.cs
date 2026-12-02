using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;

namespace DataverseProxyGenerator.Tests.Localization;

public sealed class ColumnBaseLanguageTests
{
    [Theory]
    [InlineData("string")]
    [InlineData("entityname")]
    [InlineData("memo")]
    [InlineData("integer")]
    [InlineData("bigint")]
    [InlineData("boolean")]
    [InlineData("datetime")]
    [InlineData("decimal")]
    [InlineData("double")]
    [InlineData("money")]
    [InlineData("picklist")]
    [InlineData("multiselect")]
    [InlineData("state")]
    [InlineData("status")]
    [InlineData("partylist")]
    [InlineData("lookup")]
    [InlineData("file")]
    [InlineData("image")]
    [InlineData("managed")]
    [InlineData("managedboolean")]
    [InlineData("uniqueidentifier")]
    [InlineData("genericuniqueidentifier")]
    public void BuildColumn_UsesBaseLanguageForAllColumnTypes(string attributeType)
    {
        var attribute = CreateAttribute(attributeType);
        attribute.DisplayName = MetadataLocalizationTestHelper.CreateLabel("Base name", "German name");
        attribute.Description = MetadataLocalizationTestHelper.CreateLabel("Base description", "German description");

        var english = MetadataLocalizationTestHelper.BuildColumn(attribute);
        attribute.DisplayName.UserLocalizedLabel = attribute.DisplayName.LocalizedLabels[1];
        attribute.Description.UserLocalizedLabel = attribute.Description.LocalizedLabels[1];
        var german = MetadataLocalizationTestHelper.BuildColumn(attribute, 1031);

        Assert.Equal("Base name", english.DisplayName);
        Assert.Equal("Base description", english.Description);
        Assert.Equal("German name", german.DisplayName);
        Assert.Equal("German description", german.Description);
    }

    [Theory]
    [InlineData("Deprecated base", "German name", true)]
    [InlineData("Base name", "Deprecated German", false)]
    [InlineData("dEpReCaTeD base", "German name", true)]
    [InlineData("Base name", "German name", false)]
    [InlineData(null, "Deprecated German", false)]
    public void BuildColumn_DeprecationDependsOnlyOnBaseDisplayName(string? baseName, string userName, bool expectedObsolete)
    {
        var attribute = CreateAttribute("string");
        attribute.DisplayName = MetadataLocalizationTestHelper.CreateLabel(baseName, userName);

        var column = MetadataLocalizationTestHelper.BuildColumn(attribute);

        Assert.Equal(expectedObsolete, column.IsObsolete);
    }

    [Fact]
    public void BuildColumn_DeprecationUsesNonEnglishBaseLanguage()
    {
        var attribute = CreateAttribute("picklist");
        attribute.DisplayName = MetadataLocalizationTestHelper.CreateLabel("Deprecated English", "German name", 1033);

        var column = MetadataLocalizationTestHelper.BuildColumn(attribute, 1031);

        Assert.False(column.IsObsolete);
    }

    [Fact]
    public void BuildColumn_MissingBaseLabelsDoNotFallBackToUserLabels()
    {
        var attribute = CreateAttribute("string");
        attribute.LogicalName = "Deprecated_logicalname";
        attribute.DisplayName = MetadataLocalizationTestHelper.CreateLabel(null, "Deprecated German");
        attribute.Description = MetadataLocalizationTestHelper.CreateLabel(null, "German description");
        attribute.DisplayName.UserLocalizedLabel = new LocalizedLabel("Deprecated user-only English", 1033);

        var column = MetadataLocalizationTestHelper.BuildColumn(attribute);

        Assert.Equal(attribute.LogicalName, column.DisplayName);
        Assert.Equal(string.Empty, column.Description);
        Assert.False(column.IsObsolete);
    }

    [Fact]
    public void BuildColumn_NullLabelsUseStableFallbacks()
    {
        var column = MetadataLocalizationTestHelper.BuildColumn(CreateAttribute("string"));

        Assert.Equal("column", column.DisplayName);
        Assert.Equal(string.Empty, column.Description);
        Assert.False(column.IsObsolete);
    }

    [Fact]
    public void BuildColumn_UsesBaseLabelsWithoutUserLabels()
    {
        var attribute = CreateAttribute("string");
        attribute.DisplayName = MetadataLocalizationTestHelper.CreateLabel("Base name", "German name", null);
        attribute.Description = MetadataLocalizationTestHelper.CreateLabel("Base description", "German description", null);

        var column = MetadataLocalizationTestHelper.BuildColumn(attribute);

        Assert.Equal("Base name", column.DisplayName);
        Assert.Equal("Base description", column.Description);
    }

    [Fact]
    public void BuildColumn_AppliesMappingsToBaseLabelsAndDeprecation()
    {
        var attribute = CreateAttribute("string");
        attribute.DisplayName = MetadataLocalizationTestHelper.CreateLabel("Ält Name", "German name");
        attribute.Description = MetadataLocalizationTestHelper.CreateLabel("Ä description", "German description");
        var mappings = new Dictionary<string, string>(StringComparer.Ordinal) { ["Ä"] = "Ae" };

        var column = MetadataLocalizationTestHelper.BuildColumn(attribute, deprecatedPrefix: "Aelt", mappings: mappings);

        Assert.Equal("Aelt Name", column.DisplayName);
        Assert.Equal("Ae description", column.Description);
        Assert.True(column.IsObsolete);
    }

    private static AttributeMetadata CreateAttribute(string attributeType)
    {
        AttributeMetadata attribute = attributeType switch
        {
            "entityname" => new EntityNameAttributeMetadata(),
            "memo" => new MemoAttributeMetadata(),
            "integer" => new IntegerAttributeMetadata(),
            "bigint" => new BigIntAttributeMetadata(),
            "boolean" => new BooleanAttributeMetadata(),
            "datetime" => new DateTimeAttributeMetadata(),
            "decimal" => new DecimalAttributeMetadata(),
            "double" => new DoubleAttributeMetadata(),
            "money" => new MoneyAttributeMetadata(),
            "picklist" => new PicklistAttributeMetadata(),
            "multiselect" => new MultiSelectPicklistAttributeMetadata(),
            "state" => new StateAttributeMetadata(),
            "status" => new StatusAttributeMetadata(),
            "partylist" or "lookup" => new LookupAttributeMetadata(),
            "file" => new FileAttributeMetadata(),
            "image" => new ImageAttributeMetadata(),
            "managed" or "managedboolean" => new ManagedPropertyAttributeMetadata(),
            "uniqueidentifier" => new UniqueIdentifierAttributeMetadata(),
            "genericuniqueidentifier" => new AttributeMetadata(),
            _ => new StringAttributeMetadata(),
        };
        if (attribute is ManagedPropertyAttributeMetadata)
        {
            MetadataLocalizationTestHelper.SetProperty(attribute, "ValueAttributeTypeCode", attributeType == "managed" ? AttributeTypeCode.String : AttributeTypeCode.Boolean);
        }

        if (attributeType == "partylist" || attributeType == "genericuniqueidentifier")
        {
            MetadataLocalizationTestHelper.SetProperty(attribute, "AttributeType", attributeType == "partylist" ? AttributeTypeCode.PartyList : AttributeTypeCode.Uniqueidentifier);
        }

        attribute.LogicalName = "column";
        attribute.SchemaName = "Column";
        return attribute;
    }
}