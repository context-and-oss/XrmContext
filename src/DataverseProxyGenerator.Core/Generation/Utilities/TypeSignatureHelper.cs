using DataverseProxyGenerator.Core.Domain;

namespace DataverseProxyGenerator.Core.Generation.Utilities;

public static class TypeSignatureHelper
{
    /// <summary>
    /// Gets the C# type signature for a column model.
    /// </summary>
    /// <param name="column">The column model.</param>
    /// <param name="nullable">Whether nullable reference type annotations are emitted. Value type columns remain nullable regardless of this setting.</param>
    /// <returns>The C# type signature string.</returns>
    public static string GetPropertyTypeSignature(ColumnModel column, bool nullable = true)
    {
        ArgumentNullException.ThrowIfNull(column);

        return column switch
        {
            StringColumnModel or MemoColumnModel => nullable ? "string?" : "string",
            IntegerColumnModel => "int?",
            BigIntColumnModel => "long?",
            BooleanColumnModel => "bool?",
            DateTimeColumnModel => "DateTime?",
            DecimalColumnModel => "decimal?",
            DoubleColumnModel => "double?",
            MoneyColumnModel => "decimal?",
            EnumColumnModel enumColumnModel => GetEnumTypeSignature(enumColumnModel),
            LookupColumnModel => nullable ? "EntityReference?" : "EntityReference",
            PartyListColumnModel => "IEnumerable<ActivityParty>",
            FileColumnModel or ImageColumnModel => nullable ? "byte[]?" : "byte[]",
            PrimaryIdColumnModel => "Guid?",
            BooleanManagedColumnModel => nullable ? "BooleanManagedProperty?" : "BooleanManagedProperty",
            ManagedColumnModel managedColumnModel => GetManagedTypeSignature(managedColumnModel, nullable),
            UniqueIdentifierColumnModel => "Guid?",
            _ => nullable ? "object?" : "object",
        };
    }

    /// <summary>
    /// Gets the C# parameter type used when a column is part of an alternate key.
    /// Dataverse only allows decimal, whole number, single line of text, date time, lookup and choice columns in custom keys.
    /// System keys may also use unique identifier columns, e.g. the systemuser aadobjectid key,
    /// or the primary id column, e.g. the elastic table KeyForNoSqlEntityWithPKPartitionId key.
    /// </summary>
    /// <param name="column">The key column model.</param>
    /// <returns>The non-nullable C# type signature for the key parameter.</returns>
    public static string GetKeyParameterTypeSignature(ColumnModel column)
    {
        ArgumentNullException.ThrowIfNull(column);

        return column switch
        {
            LookupColumnModel => "Guid",
            EnumColumnModel { IsMultiSelect: false } enumColumn => NameSanitizer.SanitizeName(enumColumn.OptionsetName, "UnknownOptionSet"),
            StringColumnModel => "string",
            IntegerColumnModel => "int",
            DateTimeColumnModel => "DateTime",
            DecimalColumnModel => "decimal",
            UniqueIdentifierColumnModel => "Guid",
            PrimaryIdColumnModel => "Guid",
            _ => "object",
        };
    }

    /// <summary>
    /// Gets the C# expression that converts a key parameter to the value stored in a <c>KeyAttributeCollection</c>.
    /// </summary>
    /// <param name="column">The key column model.</param>
    /// <param name="parameterName">The name of the parameter holding the key value.</param>
    /// <returns>The C# value expression.</returns>
    public static string GetKeyValueExpression(ColumnModel column, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(column);

        return column switch
        {
            EnumColumnModel { IsMultiSelect: false } => $"new OptionSetValue((int){parameterName})",
            _ => parameterName,
        };
    }

    /// <summary>
    /// Gets the C# type signature for an enum column.
    /// </summary>
    /// <param name="enumColumn">The enum column model.</param>
    /// <returns>The C# enum type signature.</returns>
    private static string GetEnumTypeSignature(EnumColumnModel enumColumn)
    {
        var enumName = NameSanitizer.SanitizeName(enumColumn.OptionsetName, "UnknownOptionSet");
        if (enumColumn.IsMultiSelect)
            return $"IEnumerable<{enumName}>";
        return $"{enumName}?";
    }

    /// <summary>
    /// Gets the C# type signature for a managed property column.
    /// </summary>
    /// <param name="managedColumn">The managed column model.</param>
    /// <param name="nullable">Whether nullable reference type annotations are emitted for the wrapper and inner type. Nullable value types are unaffected.</param>
    /// <returns>The C# managed property type signature.</returns>
    private static string GetManagedTypeSignature(ManagedColumnModel managedColumn, bool nullable)
    {
        var innerType = managedColumn.IsNullable && managedColumn.ReturnType != "string"
            && (nullable || managedColumn.ReturnType != "EntityReference")
            ? managedColumn.ReturnType + "?"
            : managedColumn.ReturnType;
        return nullable ? $"ManagedProperty<{innerType}>?" : $"ManagedProperty<{innerType}>";
    }
}