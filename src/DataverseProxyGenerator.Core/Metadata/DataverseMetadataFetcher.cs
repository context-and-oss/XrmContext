using DataverseProxyGenerator.Core.Domain;
using Microsoft.PowerPlatform.Dataverse.Client;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Messages;
using Microsoft.Xrm.Sdk.Metadata;
using Microsoft.Xrm.Sdk.Query;

namespace DataverseProxyGenerator.Core.Metadata;

public class DataverseMetadataFetcher : IDataverseMetadataFetcher
{
    private const int MaxParallelism = 8;
    private readonly ServiceClient serviceClient;
    private readonly XrmFetchConfig config;

    public DataverseMetadataFetcher(ServiceClient serviceClient, XrmFetchConfig config)
    {
        this.serviceClient = serviceClient;
        this.config = config;
    }

    public async Task<IEnumerable<TableModel>> FetchMetadataAsync()
    {
        var baseLanguageCode = await GetBaseLanguageCodeAsync();
        var tables = new List<TableModel>();

        // Fetch from solutions
        var metadataFromSolution = await GetEntityMetadataFromSolutionsAsync();
        var fetchedLogicalNames = metadataFromSolution.Select(m => m.LogicalName).ToHashSet(StringComparer.InvariantCulture);

        // Fetch by logical names not already fetched
        var toolLogicalNames = new List<string>() { "activityparty" };
        var logicalNamesToFetch =
            config.Entities
            .Concat(toolLogicalNames)
            .Where(name => !string.IsNullOrWhiteSpace(name) && !fetchedLogicalNames.Contains(name))
            .Distinct(StringComparer.InvariantCulture)
            .ToList();
        var metadataFromLogicalNames = await GetEntityMetadataFromLogicalNamesAsync(logicalNamesToFetch);

        var allMetadata = metadataFromSolution.Concat(metadataFromLogicalNames).ToList();

        var logicalNameToMetadata = allMetadata.ToDictionary(m => m.LogicalName, m => m, StringComparer.InvariantCulture);

        // Merge all metadata
        foreach (var metadata in allMetadata)
        {
            var table = BuildTableModelFromMetadata(logicalNameToMetadata, metadata, baseLanguageCode);
            tables.Add(table);
        }

        return tables;
    }

    private async Task<int> GetBaseLanguageCodeAsync()
    {
        var query = new QueryExpression("organization")
        {
            ColumnSet = new ColumnSet("languagecode"),
        };
        var organizations = await serviceClient.RetrieveMultipleAsync(query);
        return organizations.Entities.Single().GetAttributeValue<int>("languagecode");
    }

    private async Task<List<EntityMetadata>> GetEntityMetadataFromSolutionsAsync()
    {
        var logicalNameToMetadata = new Dictionary<string, EntityMetadata>(StringComparer.InvariantCulture);
        foreach (var solutionUniqueName in config.Solutions)
        {
            var solutionId = GetSolutionId(solutionUniqueName);
            if (solutionId == Guid.Empty)
                continue;

            var entityIds = GetEntityIdsFromSolution(solutionId);

            using var semaphore = new SemaphoreSlim(MaxParallelism);
            var metadataTasks = entityIds.Select(async entityId =>
            {
                await semaphore.WaitAsync();
                try
                {
                    return await GetEntityMetadataFromIdAsync(entityId);
                }
                finally
                {
                    semaphore.Release();
                }
            });
            var metadata = await Task.WhenAll(metadataTasks);

            foreach (var m in metadata)
            {
                if (!string.IsNullOrEmpty(m.LogicalName) && !logicalNameToMetadata.ContainsKey(m.LogicalName))
                    logicalNameToMetadata.Add(m.LogicalName, m);
            }
        }

        return logicalNameToMetadata.Values.ToList();
    }

    private async Task<List<EntityMetadata>> GetEntityMetadataFromLogicalNamesAsync(IEnumerable<string> logicalNames)
    {
        var metadataList = new List<EntityMetadata>();
        using var semaphore = new SemaphoreSlim(MaxParallelism);
        var tasks = logicalNames.Select(async logicalName =>
        {
            await semaphore.WaitAsync();
            try
            {
                var entityRequest = new RetrieveEntityRequest
                {
                    LogicalName = logicalName,
                    EntityFilters = EntityFilters.Entity | EntityFilters.Attributes | EntityFilters.Relationships,
                    RetrieveAsIfPublished = true,
                };

                var entityResponse = (RetrieveEntityResponse)await serviceClient.ExecuteAsync(entityRequest);
                if (entityResponse?.EntityMetadata != null)
                {
                    return entityResponse.EntityMetadata;
                }

                return null;
            }
            finally
            {
                semaphore.Release();
            }
        });

        var results = await Task.WhenAll(tasks);
        metadataList.AddRange(results.Where(m => m != null)!);
        return metadataList;
    }

    private Guid GetSolutionId(string solutionUniqueName)
    {
        var solutionQuery = new QueryExpression("solution")
        {
            ColumnSet = new ColumnSet("solutionid"),
            Criteria = new FilterExpression
            {
                Conditions =
                {
                    new ConditionExpression("uniquename", ConditionOperator.Equal, solutionUniqueName),
                },
            },
        };
        var solutionEntity = serviceClient.RetrieveMultiple(solutionQuery).Entities.FirstOrDefault();
        return solutionEntity?.Id ?? Guid.Empty;
    }

    private List<Guid> GetEntityIdsFromSolution(Guid solutionId)
    {
        var componentQuery = new QueryExpression("solutioncomponent")
        {
            ColumnSet = new ColumnSet("objectid"),
            Criteria = new FilterExpression
            {
                Conditions =
                {
                    new ConditionExpression("solutionid", ConditionOperator.Equal, solutionId),
                    new ConditionExpression("componenttype", ConditionOperator.Equal, 1), // 1 = Entity
                },
            },
        };
        return serviceClient.RetrieveMultiple(componentQuery).Entities
            .Where(c => c.Contains("objectid") && c["objectid"] is Guid)
            .Select(c => (Guid)c["objectid"])
            .ToList();
    }

    private async Task<EntityMetadata> GetEntityMetadataFromIdAsync(Guid entityId)
    {
        var entityRequest = new Microsoft.Xrm.Sdk.Messages.RetrieveEntityRequest
        {
            MetadataId = entityId,
            EntityFilters = EntityFilters.Entity | EntityFilters.Attributes | EntityFilters.Relationships,
            RetrieveAsIfPublished = true,
        };
        var entityResponse = (Microsoft.Xrm.Sdk.Messages.RetrieveEntityResponse)await serviceClient.ExecuteAsync(entityRequest);
        return entityResponse.EntityMetadata;
    }

    private TableModel BuildTableModelFromMetadata(Dictionary<string, EntityMetadata> logicalNameToMetadata, EntityMetadata entityMetadata, int baseLanguageCode)
    {
        var table = new TableModel
        {
            LogicalName = entityMetadata.LogicalName,
            SchemaName = entityMetadata.SchemaName,
            DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(entityMetadata.DisplayName, baseLanguageCode) ?? entityMetadata.LogicalName),
            Description = GetBaseLanguageLabel(entityMetadata.Description, baseLanguageCode) ?? string.Empty,
            EntityTypeCode = entityMetadata.ObjectTypeCode ?? 0,
            PrimaryNameAttribute = entityMetadata.PrimaryNameAttribute,
            PrimaryIdAttribute = entityMetadata.PrimaryIdAttribute,
            IsIntersect = entityMetadata.IsIntersect ?? false,
            Columns = new List<ColumnModel>(),
            Relationships = new List<RelationshipModel>(),
            Keys = new List<AlternateKeyModel>(),
        };

        var validAttributes = entityMetadata.Attributes
            .Where(x => x.AttributeOf == null && x.LogicalName != entityMetadata.PrimaryIdAttribute)
            .ToList();

        foreach (var attr in validAttributes)
        {
            var column = BuildColumnModel(attr, baseLanguageCode);
            if (column != null)
            {
                table.Columns.Add(column);
            }
        }

        AddPrimaryIdColumn(table, entityMetadata, baseLanguageCode);

        MapRelationships(logicalNameToMetadata, entityMetadata, table);

        MapAlternateKeys(entityMetadata, table, baseLanguageCode);

        return table;
    }

    private ColumnModel? BuildColumnModel(AttributeMetadata attr, int baseLanguageCode)
    {
        ColumnModel? column = attr switch
        {
            StringAttributeMetadata stringAttr => BuildStringColumn(stringAttr, baseLanguageCode),
            MemoAttributeMetadata memoAttr => BuildMemoColumn(memoAttr, baseLanguageCode),
            IntegerAttributeMetadata intAttr => BuildIntegerColumn(intAttr, baseLanguageCode),
            BigIntAttributeMetadata bigIntAttr => BuildBigIntColumn(bigIntAttr, baseLanguageCode),
            BooleanAttributeMetadata boolAttr => BuildBooleanColumn(boolAttr, baseLanguageCode),
            DateTimeAttributeMetadata dateAttr => BuildDateTimeColumn(dateAttr, baseLanguageCode),
            DecimalAttributeMetadata decAttr => BuildDecimalColumn(decAttr, baseLanguageCode),
            DoubleAttributeMetadata dblAttr => BuildDoubleColumn(dblAttr, baseLanguageCode),
            MoneyAttributeMetadata moneyAttr => BuildMoneyColumn(moneyAttr, baseLanguageCode),
            EnumAttributeMetadata enumAttribute when enumAttribute.AttributeType == AttributeTypeCode.EntityName => BuildStringColumn(enumAttribute, baseLanguageCode),
            EnumAttributeMetadata enumAttr => BuildEnumColumn(enumAttr, baseLanguageCode),
            LookupAttributeMetadata lookupAttr when lookupAttr.AttributeType == AttributeTypeCode.PartyList => BuildPartyListColumn(lookupAttr, baseLanguageCode),
            LookupAttributeMetadata lookupAttr => BuildLookupColumn(lookupAttr, baseLanguageCode),
            FileAttributeMetadata fileAttr => BuildFileColumn(fileAttr, baseLanguageCode),
            ImageAttributeMetadata imageAttr => BuildImageColumn(imageAttr, baseLanguageCode),
            ManagedPropertyAttributeMetadata managedAttr => BuildManagedPropertyColumn(managedAttr, baseLanguageCode),
            UniqueIdentifierAttributeMetadata uniqueAttr => BuildUniqueIdentifierColumn(uniqueAttr, baseLanguageCode),
            AttributeMetadata attrAttr when attrAttr.AttributeType == AttributeTypeCode.Uniqueidentifier => BuildUniqueIdentifierColumn(attrAttr, baseLanguageCode),
            _ => null,
        };

        if (column != null)
        {
            column = column with
            {
                IsObsolete = IsDeprecatedDisplayName(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode)),
            };
        }

        return column;
    }

    private static string? GetBaseLanguageLabel(Label? label, int baseLanguageCode) =>
        label?.LocalizedLabels?.FirstOrDefault(localized => localized.LanguageCode == baseLanguageCode)?.Label;

    private bool IsDeprecatedDisplayName(string? displayName) =>
        !string.IsNullOrEmpty(displayName) &&
        !string.IsNullOrEmpty(config.DeprecatedPrefix) &&
        ApplyLabelMapping(displayName).StartsWith(config.DeprecatedPrefix, StringComparison.OrdinalIgnoreCase);

    private string ApplyLabelMapping(string label)
    {
        if (string.IsNullOrEmpty(label) || config.LabelMappings.Count == 0)
            return label;

        foreach (var kvp in config.LabelMappings)
        {
            if (!string.IsNullOrEmpty(kvp.Key))
                label = label.Replace(kvp.Key, kvp.Value, StringComparison.InvariantCulture);
        }

        return label;
    }

    private void AddPrimaryIdColumn(TableModel table, EntityMetadata entityMetadata, int baseLanguageCode)
    {
        var primaryIdAttribute = Array.Find(entityMetadata.Attributes, x => x.LogicalName == entityMetadata.PrimaryIdAttribute);

        var primaryIdColumn = new PrimaryIdColumnModel
        {
            LogicalName = entityMetadata.PrimaryIdAttribute,
            SchemaName = primaryIdAttribute?.SchemaName ?? entityMetadata.PrimaryIdAttribute,
            DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(primaryIdAttribute?.DisplayName, baseLanguageCode) ?? entityMetadata.PrimaryIdAttribute),
            IsObsolete = IsDeprecatedDisplayName(GetBaseLanguageLabel(primaryIdAttribute?.DisplayName, baseLanguageCode)),
        };
        table.Columns.Add(primaryIdColumn);
    }

    private StringColumnModel BuildStringColumn(StringAttributeMetadata attr, int baseLanguageCode) => new StringColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
        MaxLength = attr.MaxLength,
    };

    private StringColumnModel BuildStringColumn(EnumAttributeMetadata attr, int baseLanguageCode) => new StringColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private MemoColumnModel BuildMemoColumn(MemoAttributeMetadata attr, int baseLanguageCode) => new MemoColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
        MaxLength = attr.MaxLength,
    };

    private IntegerColumnModel BuildIntegerColumn(IntegerAttributeMetadata attr, int baseLanguageCode) => new IntegerColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
        Min = attr.MinValue ?? int.MinValue,
        Max = attr.MaxValue ?? int.MaxValue,
    };

    private BigIntColumnModel BuildBigIntColumn(BigIntAttributeMetadata attr, int baseLanguageCode) => new BigIntColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private BooleanColumnModel BuildBooleanColumn(BooleanAttributeMetadata attr, int baseLanguageCode) => new BooleanColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private DateTimeColumnModel BuildDateTimeColumn(DateTimeAttributeMetadata attr, int baseLanguageCode) => new DateTimeColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private DecimalColumnModel BuildDecimalColumn(DecimalAttributeMetadata attr, int baseLanguageCode) => new DecimalColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
        Precision = attr.Precision,
    };

    private DoubleColumnModel BuildDoubleColumn(DoubleAttributeMetadata attr, int baseLanguageCode) => new DoubleColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private MoneyColumnModel BuildMoneyColumn(MoneyAttributeMetadata attr, int baseLanguageCode) => new MoneyColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
        Precision = attr.Precision,
    };

    private EnumColumnModel BuildEnumColumn(EnumAttributeMetadata attr, int baseLanguageCode)
    {
        var optionsetValues = attr.OptionSet?.Options?
            .Where(o => o.Value != null)
            .ToDictionary(
                o => o.Value.GetValueOrDefault(),
                o => ApplyLabelMapping(GetBaseLanguageLabel(o.Label, baseLanguageCode) ?? string.Empty)) ?? [];

        // Build OptionLocalizations: option value -> (LCID -> label)
        var optionLocalizations = BuildOptionLocalizations(attr);

        return new EnumColumnModel
        {
            LogicalName = attr.LogicalName,
            SchemaName = attr.SchemaName,
            DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
            Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
            OptionsetName = attr.OptionSet?.Name ?? attr.LogicalName,
            IsGlobalOptionset = attr.OptionSet?.IsGlobal ?? false,
            IsMultiSelect = attr.AttributeTypeName == "MultiSelectPicklistType",
            OptionsetValues = optionsetValues,
            OptionLocalizations = optionLocalizations,
        };
    }

    private static Dictionary<int, Dictionary<int, string>> BuildOptionLocalizations(EnumAttributeMetadata attr)
    {
        var optionLocalizations = new Dictionary<int, Dictionary<int, string>>();
        if (attr.OptionSet?.Options != null)
        {
            foreach (var o in attr.OptionSet.Options)
            {
                if (o.Value == null)
                    continue;
                var value = o.Value.GetValueOrDefault();
                var localizations = new Dictionary<int, string>();
                if (o.Label?.LocalizedLabels != null)
                {
                    foreach (var loc in o.Label.LocalizedLabels.OrderBy(label => label.LanguageCode))
                    {
                        if (!string.IsNullOrWhiteSpace(loc.Label))
                        {
                            localizations[loc.LanguageCode] = loc.Label;
                        }
                    }
                }

                if (localizations.Count > 0)
                {
                    optionLocalizations[value] = localizations;
                }
            }
        }

        return optionLocalizations;
    }

    private PartyListColumnModel BuildPartyListColumn(LookupAttributeMetadata attr, int baseLanguageCode) => new PartyListColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private LookupColumnModel BuildLookupColumn(LookupAttributeMetadata attr, int baseLanguageCode) => new LookupColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
        TargetTable = attr.Targets?.FirstOrDefault() ?? "Unknown",
    };

    private FileColumnModel BuildFileColumn(FileAttributeMetadata attr, int baseLanguageCode) => new FileColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private ImageColumnModel BuildImageColumn(ImageAttributeMetadata attr, int baseLanguageCode) => new ImageColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private ManagedColumnModel? BuildManagedPropertyColumn(ManagedPropertyAttributeMetadata attr, int baseLanguageCode)
    {
        return attr.ValueAttributeTypeCode switch
        {
            AttributeTypeCode.Boolean => BuildBooleanManagedColumnModel(attr, baseLanguageCode),
            AttributeTypeCode.DateTime => BuildManagedColumnModel(attr, baseLanguageCode, "DateTime", nullable: true),
            AttributeTypeCode.Decimal => BuildManagedColumnModel(attr, baseLanguageCode, "decimal", nullable: true),
            AttributeTypeCode.Double => BuildManagedColumnModel(attr, baseLanguageCode, "double", nullable: true),
            AttributeTypeCode.Integer => BuildManagedColumnModel(attr, baseLanguageCode, "int", nullable: true),
            AttributeTypeCode.BigInt => BuildManagedColumnModel(attr, baseLanguageCode, "long", nullable: true),
            AttributeTypeCode.Lookup => BuildManagedColumnModel(attr, baseLanguageCode, "EntityReference", nullable: true),
            AttributeTypeCode.Money => BuildManagedColumnModel(attr, baseLanguageCode, "decimal", nullable: true),
            AttributeTypeCode.Memo => BuildManagedColumnModel(attr, baseLanguageCode, "string"),
            AttributeTypeCode.PartyList => BuildManagedColumnModel(attr, baseLanguageCode, "IEnumerable<ActivityParty>"),
            AttributeTypeCode.String => BuildManagedColumnModel(attr, baseLanguageCode, "string"),
            _ => null,
        };
    }

    private ManagedColumnModel BuildManagedColumnModel(AttributeMetadata attr, int baseLanguageCode, string returnType, bool nullable = false) => new ManagedColumnModel(returnType, nullable)
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private BooleanManagedColumnModel BuildBooleanManagedColumnModel(AttributeMetadata attr, int baseLanguageCode) => new BooleanManagedColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private UniqueIdentifierColumnModel BuildUniqueIdentifierColumn(AttributeMetadata attr, int baseLanguageCode) => new UniqueIdentifierColumnModel
    {
        LogicalName = attr.LogicalName,
        SchemaName = attr.SchemaName,
        DisplayName = ApplyLabelMapping(GetBaseLanguageLabel(attr.DisplayName, baseLanguageCode) ?? attr.LogicalName),
        Description = ApplyLabelMapping(GetBaseLanguageLabel(attr.Description, baseLanguageCode) ?? string.Empty),
    };

    private static void MapRelationships(Dictionary<string, EntityMetadata> logicalNameToMetadata, EntityMetadata entityMetadata, TableModel table)
    {
        MapManyToOne(logicalNameToMetadata, entityMetadata, table);
        MapOneToMany(logicalNameToMetadata, entityMetadata, table);
        MapManyToMany(logicalNameToMetadata, entityMetadata, table);

        table = table with
        {
            Relationships = [.. table.Relationships.DistinctBy(x => x.SchemaName)],
        };
    }

    private static void MapManyToOne(Dictionary<string, EntityMetadata> logicalNameToMetadata, EntityMetadata entityMetadata, TableModel table)
    {
        foreach (var rel in entityMetadata.ManyToOneRelationships)
        {
            if (!logicalNameToMetadata.TryGetValue(rel.ReferencedEntity, out var relatedMetadata))
                continue;

            table.Relationships.Add(new RelationshipModel
            {
                SchemaName = rel.SchemaName,
                RelationshipType = "ManyToOne",
                ThisEntityRole = "Referencing",
                ThisEntityAttribute = rel.ReferencingAttribute,
                RelatedEntity = rel.ReferencedEntity,
                RelatedEntityAttribute = rel.ReferencedAttribute,
                RelatedEntitySchemaName = relatedMetadata.SchemaName,
            });
        }
    }

    private static void MapOneToMany(Dictionary<string, EntityMetadata> logicalNameToMetadata, EntityMetadata entityMetadata, TableModel table)
    {
        foreach (var rel in entityMetadata.OneToManyRelationships.Where(x => x.ReferencingEntity != entityMetadata.LogicalName))
        {
            if (!logicalNameToMetadata.TryGetValue(rel.ReferencingEntity, out var relatedMetadata))
                continue;

            table.Relationships.Add(new RelationshipModel
            {
                SchemaName = rel.SchemaName,
                RelationshipType = "OneToMany",
                ThisEntityRole = "Referenced",
                ThisEntityAttribute = rel.ReferencedAttribute,
                RelatedEntity = rel.ReferencingEntity,
                RelatedEntityAttribute = rel.ReferencingAttribute,
                RelatedEntitySchemaName = relatedMetadata.SchemaName,
            });
        }
    }

    private static void MapManyToMany(Dictionary<string, EntityMetadata> logicalNameToMetadata, EntityMetadata entityMetadata, TableModel table)
    {
        foreach (var rel in entityMetadata.ManyToManyRelationships.Where(x => logicalNameToMetadata.ContainsKey(x.Entity1LogicalName) && logicalNameToMetadata.ContainsKey(x.Entity2LogicalName)))
        {
            if (rel.Entity2LogicalName != entityMetadata.LogicalName)
            {
                table.Relationships.Add(new RelationshipModel
                {
                    SchemaName = rel.SchemaName,
                    RelationshipType = "ManyToMany",
                    ThisEntityRole = "Entity1",
                    IntersectEntityName = rel.IntersectEntityName,
                    ThisEntityAttribute = rel.Entity1IntersectAttribute,
                    RelatedEntity = rel.Entity2LogicalName,
                    RelatedEntityAttribute = rel.Entity2IntersectAttribute,
                    RelatedEntitySchemaName = logicalNameToMetadata.TryGetValue(rel.Entity2LogicalName, out var relatedMetadata2) ? relatedMetadata2.SchemaName : "Entity",
                });
                continue;
            }

            table.Relationships.Add(new RelationshipModel
            {
                SchemaName = rel.SchemaName,
                RelationshipType = "ManyToMany",
                ThisEntityRole = "Entity2",
                IntersectEntityName = rel.IntersectEntityName,
                ThisEntityAttribute = rel.Entity2IntersectAttribute,
                RelatedEntity = rel.Entity1LogicalName,
                RelatedEntityAttribute = rel.Entity1IntersectAttribute,
                RelatedEntitySchemaName = logicalNameToMetadata.TryGetValue(rel.Entity1LogicalName, out var relatedMetadata1) ? relatedMetadata1.SchemaName : "Entity",
            });
        }
    }

    private static void MapAlternateKeys(EntityMetadata entityMetadata, TableModel table, int baseLanguageCode)
    {
        // Try to access Keys property through reflection if it exists
        // This approach allows us to work even if the SDK version doesn't expose Keys directly
        var keysProperty = entityMetadata.GetType().GetProperty("Keys");
        if (keysProperty == null)
            return;

        var keys = keysProperty.GetValue(entityMetadata) as IEnumerable<object>;
        if (keys == null)
            return;

        foreach (var key in keys)
        {
            var keyType = key.GetType();
            var schemaNameProperty = keyType.GetProperty("SchemaName");
            var displayNameProperty = keyType.GetProperty("DisplayName");
            var keyAttributesProperty = keyType.GetProperty("KeyAttributes");

            if (schemaNameProperty == null || keyAttributesProperty == null)
                continue;

            var schemaName = schemaNameProperty.GetValue(key) as string ?? string.Empty;
            var displayName = GetBaseLanguageLabel(displayNameProperty?.GetValue(key) as Label, baseLanguageCode) ?? string.Empty;
            var keyAttributes = keyAttributesProperty.GetValue(key) as IEnumerable<string>;

            if (keyAttributes == null)
                continue;

            var alternateKeyAttributes = new List<ColumnModel>();
            foreach (var attrLogicalName in keyAttributes)
            {
                var attr = table.Columns.FirstOrDefault(a => a.LogicalName == attrLogicalName);
                if (attr != null)
                {
                    alternateKeyAttributes.Add(attr);
                }
            }

            if (alternateKeyAttributes.Count > 0)
            {
                table.Keys.Add(new AlternateKeyModel
                {
                    SchemaName = schemaName,
                    DisplayName = displayName,
                    KeyAttributes = alternateKeyAttributes,
                });
            }
        }
    }

    public async Task<IEnumerable<CustomApiModel>> FetchCustomApisAsync()
    {
        var customApis = new List<CustomApiModel>();

        // Fetch custom APIs from solutions
        foreach (var solutionUniqueName in config.Solutions)
        {
            var solutionId = GetSolutionId(solutionUniqueName);
            if (solutionId == Guid.Empty)
                continue;

            customApis.AddRange(await GetCustomApisFromSolutionId(solutionId));
        }

        return customApis;
    }

    private async Task<IEnumerable<CustomApiModel>> GetCustomApisFromSolutionId(Guid solutionId)
    {
        var customApis = await GetBaseCustomApisFromSolutionId(solutionId);

        using var semaphore = new SemaphoreSlim(MaxParallelism);
        return await Task.WhenAll(customApis.Select(async customApi =>
        {
            await semaphore.WaitAsync();
            try
            {
                return await AddRequestAndResponseParameters(customApi);
            }
            finally
            {
                semaphore.Release();
            }
        }));
    }

    private async Task<IEnumerable<CustomApiModel>> GetBaseCustomApisFromSolutionId(Guid solutionId)
    {
        var query = new QueryExpression("customapi")
        {
            ColumnSet = new ColumnSet("displayname", "description", "isfunction", "uniquename", "bindingtype", "boundentitylogicalname"),
            LinkEntities =
            {
                new LinkEntity("customapi", "solutioncomponent", "customapiid", "objectid", JoinOperator.Exists)
                {
                    LinkCriteria = new FilterExpression
                    {
                        Conditions =
                        {
                            new ConditionExpression("solutionid", ConditionOperator.Equal, solutionId),
                        },
                    },
                },
            },
        };

        var result = await serviceClient.RetrieveMultipleAsync(query);

        return result.Entities.Select(customApiEntity => new CustomApiModel
        {
            Id = customApiEntity.Id,
            UniqueName = customApiEntity.GetAttributeValue<string>("uniquename") ?? string.Empty,
            DisplayName = customApiEntity.GetAttributeValue<string>("displayname") ?? string.Empty,
            Description = customApiEntity.GetAttributeValue<string>("description") ?? string.Empty,
            IsFunction = customApiEntity.GetAttributeValue<bool>("isfunction"),
            BindingType = (CustomApiBindingType)(customApiEntity.GetAttributeValue<OptionSetValue>("bindingtype")?.Value ?? 0),
            BoundEntityLogicalName = customApiEntity.GetAttributeValue<string>("boundentitylogicalname"),
        });
    }

    private async Task<CustomApiModel> AddRequestAndResponseParameters(CustomApiModel customApi)
    {
        var requestParameters = await FetchCustomApiRequestParametersAsync(customApi.Id);
        var responseProperties = await FetchCustomApiResponsePropertiesAsync(customApi.Id);

        return customApi with
        {
            RequestParameters = requestParameters,
            ResponseProperties = responseProperties,
        };
    }

    private async Task<IList<CustomApiParameterModel>> FetchCustomApiRequestParametersAsync(Guid customApiId)
    {
        var requestParametersQuery = new QueryExpression("customapirequestparameter")
        {
            ColumnSet = new ColumnSet("name", "uniquename", "displayname", "description", "type", "isoptional", "logicalentityname"),
            Criteria = new FilterExpression
            {
                Conditions =
                {
                    new ConditionExpression("customapiid", ConditionOperator.Equal, customApiId),
                },
            },
        };

        var requestParametersResult = await serviceClient.RetrieveMultipleAsync(requestParametersQuery);
        return requestParametersResult.Entities
            .Select(param => new CustomApiParameterModel
            {
                Name = param.GetAttributeValue<string>("name") ?? string.Empty,
                UniqueName = param.GetAttributeValue<string>("uniquename") ?? string.Empty,
                DisplayName = param.GetAttributeValue<string>("displayname") ?? string.Empty,
                Description = param.GetAttributeValue<string>("description") ?? string.Empty,
                Type = (CustomApiParameterType)param.GetAttributeValue<OptionSetValue>("type").Value,
                IsOptional = param.GetAttributeValue<bool>("isoptional"),
                LogicalEntityName = param.GetAttributeValue<string>("logicalentityname"),
            })
            .ToList();
    }

    private async Task<IList<CustomApiParameterModel>> FetchCustomApiResponsePropertiesAsync(Guid customApiId)
    {
        var responsePropertiesQuery = new QueryExpression("customapiresponseproperty")
        {
            ColumnSet = new ColumnSet("name", "uniquename", "displayname", "description", "type", "logicalentityname"),
            Criteria = new FilterExpression
            {
                Conditions =
                {
                    new ConditionExpression("customapiid", ConditionOperator.Equal, customApiId),
                },
            },
        };

        var responsePropertiesResult = await serviceClient.RetrieveMultipleAsync(responsePropertiesQuery);
        return responsePropertiesResult.Entities
            .Select(prop => new CustomApiParameterModel
            {
                Name = prop.GetAttributeValue<string>("name") ?? string.Empty,
                UniqueName = prop.GetAttributeValue<string>("uniquename") ?? string.Empty,
                DisplayName = prop.GetAttributeValue<string>("displayname") ?? string.Empty,
                Description = prop.GetAttributeValue<string>("description") ?? string.Empty,
                Type = (CustomApiParameterType)prop.GetAttributeValue<OptionSetValue>("type").Value,
                IsOptional = false, // Response properties are always required
                LogicalEntityName = prop.GetAttributeValue<string>("logicalentityname"),
            })
            .ToList();
    }
}