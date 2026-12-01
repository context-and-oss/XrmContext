using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation.Utilities;

namespace DataverseProxyGenerator.Core.Generation.Mappers;

public static class ProxyClassMapper
{
    /// <summary>
    /// The list is limited to properties where collisions have been identified.
    /// </summary>
    private static readonly HashSet<string> RestrictedAttributeNames = new(StringComparer.Ordinal)
    {
        "Attributes", // Collision on SdkMessageProcessingStepImage
    };

    public static object MapToTemplateModel((TableModel Table, IReadOnlyList<string> Interfaces) input, GenerationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(input.Table);

        var (table, interfaces) = input;

        var processedColumns = ProcessColumnsWithNameConflictResolution(table.Columns, table.SchemaName, context.NullableTypes);

        return new
        {
            SchemaName = table.SchemaName,
            Columns = processedColumns,
            Relationships = table.Relationships.Select(r => r with
            {
                SchemaName = GenerationUtilities.SanitizeName(r.SchemaName),
            }),
            Keys = MapKeys(table.Keys),
            LogicalName = table.LogicalName,
            DisplayName = table.DisplayName,
            Description = table.Description,
            EntityTypeCode = table.EntityTypeCode,
            PrimaryNameAttribute = table.PrimaryNameAttribute,
            PrimaryIdAttribute = table.PrimaryIdAttribute,
            IsIntersect = table.IsIntersect,
            InterfacesList = interfaces ?? new List<string>(),
        };
    }

    private static IEnumerable<ColumnModel> ProcessColumnsWithNameConflictResolution(IEnumerable<ColumnModel> columns, string className, bool nullable)
    {
        var usedNames = new HashSet<string>(RestrictedAttributeNames, StringComparer.Ordinal);
        usedNames.Add(className);

        return columns.Select(c =>
        {
            var sanitizedColumn = c switch
            {
                EnumColumnModel enumCol => enumCol with
                {
                    SchemaName = GenerationUtilities.SanitizeName(enumCol.SchemaName),
                    OptionsetName = GenerationUtilities.SanitizeName(enumCol.OptionsetName),
                },
                _ => c with
                {
                    SchemaName = GenerationUtilities.SanitizeName(c.SchemaName),
                },
            };

            var defaultName = sanitizedColumn.SchemaName;

            // Ensure the final name is unique (handle edge case where _1 suffix also conflicts)
            var candidateName = defaultName;
            var suffix = 0;
            while (usedNames.Contains(candidateName))
            {
                suffix++;
                candidateName = $"{defaultName}_{suffix}";
            }

            usedNames.Add(candidateName);

            return sanitizedColumn with
            {
                SchemaName = candidateName,
                CSharpType = TypeSignatureHelper.GetPropertyTypeSignature(sanitizedColumn, nullable),
                GetterSuffix = GetGetterSuffix(sanitizedColumn, nullable),
            };
        });
    }

    /// <summary>
    /// Maps alternate keys to template models. A constructor is only emitted for a key when its parameter type
    /// signature is unique among the keys and does not clash with the existing <c>(Guid id)</c> constructor.
    /// </summary>
    private static List<object> MapKeys(IEnumerable<AlternateKeyModel> keys)
    {
        var mapped = keys
            .Select(k => new
            {
                SchemaName = GenerationUtilities.SanitizeName(k.SchemaName),
                k.DisplayName,
                Parameters = k.KeyAttributes.Select(a =>
                {
                    var name = GenerationUtilities.SanitizeName(a.SchemaName);
                    return new
                    {
                        Name = name,
                        a.LogicalName,
                        Type = TypeSignatureHelper.GetKeyParameterTypeSignature(a),
                        Value = TypeSignatureHelper.GetKeyValueExpression(a, name),
                    };
                }).ToList(),
            })
            .Where(k => k.Parameters.Count > 0)
            .ToList();

        var signatureCounts = mapped
            .GroupBy(k => string.Join(',', k.Parameters.Select(p => p.Type)), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);

        return mapped.Select(k =>
        {
            var signature = string.Join(',', k.Parameters.Select(p => p.Type));
            var hasConstructor = signatureCounts[signature] == 1 && !string.Equals(signature, "Guid", StringComparison.Ordinal);
            return (object)new
            {
                k.SchemaName,
                k.DisplayName,
                k.Parameters,
                HasConstructor = hasConstructor,
            };
        }).ToList();
    }

    private static string GetGetterSuffix(ColumnModel column, bool nullable)
    {
        if (nullable)
            return string.Empty;

        return column switch
        {
            MoneyColumnModel => " ?? default",
            EnumColumnModel { IsMultiSelect: false } => " ?? default",
            _ => string.Empty,
        };
    }
}