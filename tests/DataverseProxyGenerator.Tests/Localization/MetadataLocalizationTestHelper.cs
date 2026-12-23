using System.Reflection;
using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Metadata;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Metadata;

namespace DataverseProxyGenerator.Tests.Localization;

internal static class MetadataLocalizationTestHelper
{
    public static Label CreateLabel(string? english, string? german, int? userLanguageCode = 1031)
    {
        var label = new Label();
        if (german is not null)
        {
            label.LocalizedLabels.Add(new LocalizedLabel(german, 1031));
        }

        if (english is not null)
        {
            label.LocalizedLabels.Add(new LocalizedLabel(english, 1033));
        }

        label.UserLocalizedLabel = label.LocalizedLabels.FirstOrDefault(localized => localized.LanguageCode == userLanguageCode);
        return label;
    }

    public static ColumnModel BuildColumn(AttributeMetadata attribute, int baseLanguageCode = 1033, string deprecatedPrefix = "Deprecated", IReadOnlyDictionary<string, string>? mappings = null)
    {
        var fetcher = CreateFetcher(deprecatedPrefix, mappings);
        return Assert.IsAssignableFrom<ColumnModel>(Invoke(fetcher, "BuildColumnModel", attribute, baseLanguageCode));
    }

    public static TableModel BuildTable(
        EntityMetadata entity,
        int baseLanguageCode = 1033,
        string deprecatedPrefix = "Deprecated",
        IReadOnlyDictionary<string, string>? mappings = null,
        EntityMetadata? relatedEntity = null)
    {
        var fetcher = CreateFetcher(deprecatedPrefix, mappings);
        var entities = new Dictionary<string, EntityMetadata>(StringComparer.Ordinal) { [entity.LogicalName] = entity };
        if (relatedEntity is not null)
        {
            entities.Add(relatedEntity.LogicalName, relatedEntity);
        }

        return Assert.IsType<TableModel>(Invoke(fetcher, "BuildTableModelFromMetadata", entities, entity, baseLanguageCode));
    }

    public static EntityMetadata CreateEntity(int? userLanguageCode = 1031)
    {
        var entity = new EntityMetadata
        {
            LogicalName = "sample",
            SchemaName = "Sample",
            DisplayName = CreateLabel("Base table", "German table", userLanguageCode),
            Description = CreateLabel("Base table description", "German table description", userLanguageCode),
        };
        var name = new StringAttributeMetadata
        {
            LogicalName = "name",
            SchemaName = "Name",
            DisplayName = CreateLabel("Base column", "German column", userLanguageCode),
            Description = CreateLabel("Base column description", "German column description", userLanguageCode),
        };
        var identifier = new UniqueIdentifierAttributeMetadata
        {
            LogicalName = "sampleid",
            SchemaName = "SampleId",
            DisplayName = CreateLabel("Base identifier", "German identifier", userLanguageCode),
        };
        var key = new EntityKeyMetadata
        {
            SchemaName = "NameKey",
            DisplayName = CreateLabel("Base key", "German key", userLanguageCode),
        };
        string[] keyAttributes = ["name"];
        SetProperty(key, "KeyAttributes", keyAttributes);
        SetProperty(entity, "PrimaryIdAttribute", "sampleid");
        SetProperty(entity, "PrimaryNameAttribute", "name");
        SetProperty(entity, "Attributes", new AttributeMetadata[] { name, identifier });
        SetProperty(entity, "Keys", new[] { key });
        SetProperty(entity, "ManyToOneRelationships", Array.Empty<OneToManyRelationshipMetadata>());
        SetProperty(entity, "OneToManyRelationships", Array.Empty<OneToManyRelationshipMetadata>());
        SetProperty(entity, "ManyToManyRelationships", Array.Empty<ManyToManyRelationshipMetadata>());
        return entity;
    }

    public static void SetProperty(object metadata, string propertyName, object value)
    {
        var property = metadata.GetType().GetProperty(propertyName);
        Assert.NotNull(property);
        property.SetValue(metadata, value);
    }

    private static DataverseMetadataFetcher CreateFetcher(string deprecatedPrefix, IReadOnlyDictionary<string, string>? mappings)
    {
        var config = new XrmFetchConfig([], [], deprecatedPrefix, mappings ?? new Dictionary<string, string>(StringComparer.Ordinal));
        return new DataverseMetadataFetcher(null!, config);
    }

    private static object? Invoke(DataverseMetadataFetcher fetcher, string methodName, params object[] arguments)
    {
        var method = typeof(DataverseMetadataFetcher).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        return method.Invoke(fetcher, arguments);
    }
}