using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation;
using DataverseProxyGenerator.Core.Generation.Utilities;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Xrm.Sdk;
using System.Runtime.Loader;

namespace DataverseProxyGenerator.Tests;

public sealed class NullabilityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ValueTypeColumns_RemainNullable(bool nullableTypes)
    {
        foreach (var column in CreateColumns())
        {
            var expectedType = column.SchemaName switch
            {
                "Count" => "int?",
                "BigCount" => "long?",
                "IsActive" => "bool?",
                "CreatedOn" => "DateTime?",
                "Amount" or "Revenue" => "decimal?",
                "Ratio" => "double?",
                "TestEntityId" or "RelatedId" => "Guid?",
                "Status" => "StatusSet?",
                "ManagedDateTime" => "ManagedProperty<DateTime?>",
                _ => null,
            };

            if (expectedType != null)
            {
                Assert.Equal(expectedType, TypeSignatureHelper.GetPropertyTypeSignature(column, nullableTypes));
            }
        }
    }

    [Theory]
    [InlineData("Count", "int")]
    [InlineData("CreatedOn", "DateTime")]
    [InlineData("Amount", "decimal")]
    [InlineData("Status", "StatusSet")]
    [InlineData("Name", "string")]
    [InlineData("ContactId", "Guid")]
    [InlineData("TestEntityId", "Guid")]
    [InlineData("RelatedId", "Guid")]
    public void AlternateKeyParameters_RemainNonNullable(string schemaName, string expectedType)
    {
        var column = CreateColumns().Single(c => c.SchemaName == schemaName);

        Assert.Equal(expectedType, TypeSignatureHelper.GetKeyParameterTypeSignature(column));
    }

    [Theory]
    [InlineData(true, true, "string?")]
    [InlineData(true, false, "string?")]
    [InlineData(false, true, "string")]
    [InlineData(false, false, "string")]
    public async Task PrimaryNameColumn_FollowsNullableTypes(bool nullableTypes, bool singleFile, string expectedType)
    {
        var files = await Generate(CreateTable(), nullableTypes, singleFile, includeInterface: false);
        var content = string.Join("\n", files.Select(f => f.Content));

        Assert.Contains($"public {expectedType} PrimaryNameColumn {{", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task GeneratedAlternateKeyParameters_RemainNonNullable(bool nullableTypes, bool singleFile)
    {
        var table = CreateTable();
        table = table with
        {
            Keys = new[]
            {
                new AlternateKeyModel
                {
                    SchemaName = "TypedKey",
                    DisplayName = "Typed Key",
                    KeyAttributes = table.Columns.Where(c => c.SchemaName is "Count" or "CreatedOn" or "Amount" or "Status" or "Name" or "ContactId").ToList(),
                },
            },
        };
        var files = await Generate(table, nullableTypes, singleFile, includeInterface: false);
        var content = string.Join("\n", files.Select(f => f.Content));
        const string parameters = "int Count, DateTime CreatedOn, decimal Amount, StatusSet Status, string Name, Guid ContactId";

        Assert.Contains($"public TestEntity AltKey_TypedKey({parameters})", content, StringComparison.Ordinal);
        Assert.Contains($"public static TestEntity Retrieve_TypedKey(IOrganizationService service, {parameters}, params Expression<Func<TestEntity, object?>>[] columns)", content, StringComparison.Ordinal);
        Assert.Contains("public int? Count", content, StringComparison.Ordinal);
        Assert.Contains("public DateTime? CreatedOn", content, StringComparison.Ordinal);
        Assert.Contains("public decimal? Amount", content, StringComparison.Ordinal);
        Assert.Contains("public StatusSet? Status", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "string?", "EntityReference?", "ManagedProperty<EntityReference?>")]
    [InlineData(false, "string", "EntityReference", "ManagedProperty<EntityReference>")]
    public void NullableTypes_OnlyControlsReferenceTypeAnnotations(bool nullableTypes, string stringType, string lookupType, string managedLookupType)
    {
        var columns = CreateColumns();
        Assert.Equal(stringType, TypeSignatureHelper.GetPropertyTypeSignature(columns.Single(c => c.SchemaName == "Name"), nullableTypes));
        Assert.Equal(lookupType, TypeSignatureHelper.GetPropertyTypeSignature(columns.Single(c => c.SchemaName == "ContactId"), nullableTypes));
        Assert.Equal(managedLookupType, TypeSignatureHelper.GetPropertyTypeSignature(columns.Single(c => c.SchemaName == "ManagedLookup"), nullableTypes));
        Assert.Equal("IEnumerable<StatusSet>", TypeSignatureHelper.GetPropertyTypeSignature(columns.Single(c => c.SchemaName == "Statuses"), nullableTypes));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task GeneratedColumns_AndInterfaces_PreserveNullableValues(bool nullableTypes, bool singleFile)
    {
        var table = CreateTable();
        var files = await Generate(table, nullableTypes, singleFile, includeInterface: true);
        var content = string.Join("\n", files.Select(f => f.Content));

        Assert.Contains("public override Guid Id", content, StringComparison.Ordinal);
        Assert.Contains("public Guid? TestEntityId", content, StringComparison.Ordinal);
        Assert.Contains("GetAttributeValue<Guid?>(\"testentityid\")", content, StringComparison.Ordinal);
        Assert.Contains("set => SetId(\"testentityid\", value);", content, StringComparison.Ordinal);
        Assert.Contains("public StatusSet? Status", content, StringComparison.Ordinal);
        Assert.Contains("public decimal? Revenue", content, StringComparison.Ordinal);
        Assert.Contains("public ManagedProperty<DateTime?> ManagedDateTime", content, StringComparison.Ordinal);
        Assert.DoesNotContain("?? default", content, StringComparison.Ordinal);

        var interfaceContent = singleFile ? content : files.Single(f => f.Filename.EndsWith("ITestEntity.cs", StringComparison.Ordinal)).Content;
        Assert.Contains("Guid? TestEntityId { get; set; }", interfaceContent, StringComparison.Ordinal);
        Assert.Contains("StatusSet? Status { get; set; }", interfaceContent, StringComparison.Ordinal);
        Assert.Contains("decimal? Revenue { get; set; }", interfaceContent, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task ExpressionHelpers_ConsistentlyAcceptNullableObject(bool nullableTypes, bool singleFile)
    {
        var files = await Generate(CreateTable(), nullableTypes, singleFile, includeInterface: false);
        var content = string.Join("\n", files.Select(f => f.Content));

        Assert.Contains("GetColumnName<T>(Expression<Func<T, object?>> lambda)", content, StringComparison.Ordinal);
        Assert.Contains("ContainsAttributes<T>(this T entity, params Expression<Func<T, object?>>[] attrGetters)", content, StringComparison.Ordinal);
        Assert.Contains("RemoveAttributes<T>(this T entity, params Expression<Func<T, object?>>[] attrGetters)", content, StringComparison.Ordinal);
        Assert.Contains("Retrieve<T>(this IOrganizationService service, Guid id, params Expression<Func<T, object?>>[] attrs)", content, StringComparison.Ordinal);
        Assert.Contains("Retrieve<T>(this IOrganizationService service, EntityReference keyedEntityReference, params Expression<Func<T, object?>>[] attrs)", content, StringComparison.Ordinal);
        Assert.Contains("GetColumnName(Expression<Func<TestEntity, object?>> column)", content, StringComparison.Ordinal);
        Assert.Contains("Retrieve(IOrganizationService service, Guid id, params Expression<Func<TestEntity, object?>>[] columns)", content, StringComparison.Ordinal);
        Assert.Contains("Retrieve_ByName(IOrganizationService service, string Name, params Expression<Func<TestEntity, object?>>[] columns)", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Expression<Func<T, object>>", content, StringComparison.Ordinal);
        Assert.DoesNotContain("Expression<Func<TestEntity, object>>", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task NativeManyToManyTable_GuidColumnsRemainNullable(bool nullableTypes, bool singleFile)
    {
        var files = await Generate(CreateNativeTable(), nullableTypes, singleFile, includeInterface: false);
        var content = string.Join("\n", files.Select(f => f.Content));

        Assert.Contains("public Guid? NativeRelationId", content, StringComparison.Ordinal);
        Assert.Contains("public Guid? LeftId", content, StringComparison.Ordinal);
        Assert.Contains("public Guid? RightId", content, StringComparison.Ordinal);
        Assert.Contains("get => GetAttributeValue<Guid?>(\"leftid\");", content, StringComparison.Ordinal);
        Assert.Contains("get => GetAttributeValue<Guid?>(\"rightid\");", content, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task GeneratedCode_CompilesAndPreservesMissingAttributeSemantics(bool nullableTypes, bool singleFile)
    {
        var files = await Generate(CreateTable(), nullableTypes, singleFile, includeInterface: true);
        var trees = files.Select(f => CSharpSyntaxTree.ParseText("#nullable enable\n" + f.Content, path: f.Filename)).ToList();
        trees.Add(CSharpSyntaxTree.ParseText("global using System; global using System.Collections.Generic; global using System.Linq;"));
        var nativeFiles = await Generate(CreateNativeTable(), nullableTypes, singleFile: false, includeInterface: false);
        var nativeTable = nativeFiles.Single(f => f.Filename.EndsWith("NativeRelation.cs", StringComparison.Ordinal));
        trees.Add(CSharpSyntaxTree.ParseText("#nullable enable\n" + nativeTable.Content, path: nativeTable.Filename));
        trees.Add(CSharpSyntaxTree.ParseText(
            """
            #nullable enable
            using System;
            using Microsoft.Xrm.Sdk;
            using TestNamespace;

            public static class GeneratedCodeChecks
            {
                public static bool CheckMissingAttributes()
                {
                    var relation = new NativeRelation();
                    if (relation.Id != Guid.Empty || relation.NativeRelationId != null
                        || relation.LeftId != null || relation.RightId != null || relation.PrimaryNameColumn != null)
                        return false;
                    relation.LeftId = Guid.NewGuid();
                    relation.LeftId = null;
                    if (relation.LeftId != null)
                        return false;

                    var entity = new TestEntity();
                    if (entity.Id != Guid.Empty || entity.TestEntityId != null || entity.RelatedId != null
                        || entity.Count != null || entity.BigCount != null || entity.IsActive != null
                        || entity.CreatedOn != null || entity.Amount != null || entity.Ratio != null
                        || entity.Revenue != null || entity.Status != null || entity.PrimaryNameColumn != null)
                        return false;

                    entity.Name = "Sample name";
                    if (entity.PrimaryNameColumn != "Sample name")
                        return false;
                    entity.Name = null;
                    if (entity.PrimaryNameColumn != null)
                        return false;

                    var id = Guid.NewGuid();
                    entity.TestEntityId = id;
                    if (entity.Id != id || entity.TestEntityId != id)
                        return false;
                    entity.TestEntityId = null;
                    if (entity.Id != Guid.Empty || entity.TestEntityId != null)
                        return false;

                    entity.Id = id;
                    if (entity.TestEntityId != id)
                        return false;
                    entity.Revenue = 42m;
                    entity.Status = StatusSet.Active;
                    if (entity.Revenue != 42m || entity.Status != StatusSet.Active)
                        return false;
                    entity.Revenue = null;
                    entity.Status = null;
                    return entity.Revenue == null && entity.Status == null
                        && entity.ContainsAttributes(x => x.Revenue, x => x.Status)
                        && entity.RemoveAttributes(x => x.Revenue);
                }

                public static void CompileSelectors(IOrganizationService service)
                {
                    TestEntity.GetColumnName(x => x.Count);
                    TestEntity.Retrieve(service, Guid.Empty, x => x.Count, x => x.Name);
                    TestEntity.Retrieve_ByName(service, "name", x => x.Status);
                    service.Retrieve<TestEntity>(Guid.Empty, x => x.TestEntityId);
                    service.Retrieve<TestEntity>(new EntityReference("testentity", Guid.Empty), x => x.RelatedId);
                }
            }
            """));

        var platformAssemblies = (string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!;
        var references = platformAssemblies.Split(Path.PathSeparator)
            .Append(typeof(Entity).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => MetadataReference.CreateFromFile(path));
        var compilation = CSharpCompilation.Create(
            "NullabilityRegression_" + Guid.NewGuid().ToString("N"),
            trees,
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

        var diagnostics = compilation.GetDiagnostics();
        Assert.DoesNotContain(diagnostics, d => d.Severity == DiagnosticSeverity.Error || d.Id is "CS8619" or "CS8620" or "CS8622");
        using var stream = new MemoryStream();
        var result = compilation.Emit(stream);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        stream.Position = 0;
        var loadContext = new AssemblyLoadContext(compilation.AssemblyName, isCollectible: true);
        try
        {
            var assembly = loadContext.LoadFromStream(stream);
            var checks = assembly.GetType("GeneratedCodeChecks", throwOnError: true)!;
            var method = checks.GetMethod("CheckMissingAttributes")!;
            Assert.True(Assert.IsType<bool>(method.Invoke(null, null)));
        }
        finally
        {
            loadContext.Unload();
        }
    }

    private static Task<List<GeneratedFile>> Generate(TableModel table, bool nullableTypes, bool singleFile, bool includeInterface)
    {
        var mapping = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (includeInterface)
        {
            mapping.Add("ITestEntity", new[] { table.LogicalName });
        }

        var config = new XrmGenerationConfig("Output", "TestNamespace", "TestContext", mapping, SingleFile: singleFile, NullableTypes: nullableTypes);
        return new CSharpProxyGenerator().GenerateCodeAsync(new[] { table }, Array.Empty<CustomApiModel>(), config).ToListAsync().AsTask();
    }

    private static TableModel CreateTable()
    {
        var columns = CreateColumns();
        return new TableModel
        {
            SchemaName = "TestEntity",
            LogicalName = "testentity",
            DisplayName = "Test Entity",
            PrimaryIdAttribute = "testentityid",
            PrimaryNameAttribute = "name",
            IsIntersect = false,
            Columns = columns,
            Keys = new List<AlternateKeyModel>
            {
                new() { SchemaName = "ByName", DisplayName = "Name", KeyAttributes = new[] { columns.Single(c => c.SchemaName == "Name") } },
            },
        };
    }

    private static TableModel CreateNativeTable() => new()
    {
        SchemaName = "NativeRelation",
        LogicalName = "nativerelation",
        DisplayName = "Native Relation",
        PrimaryIdAttribute = "nativerelationid",
        IsIntersect = true,
        Columns = new List<ColumnModel>
        {
            new PrimaryIdColumnModel { LogicalName = "nativerelationid", SchemaName = "NativeRelationId", DisplayName = "ID" },
            new UniqueIdentifierColumnModel { LogicalName = "leftid", SchemaName = "LeftId", DisplayName = "Left ID" },
            new UniqueIdentifierColumnModel { LogicalName = "rightid", SchemaName = "RightId", DisplayName = "Right ID" },
        },
    };

    private static List<ColumnModel> CreateColumns() => new()
    {
        new PrimaryIdColumnModel { LogicalName = "testentityid", SchemaName = "TestEntityId", DisplayName = "ID" },
        new UniqueIdentifierColumnModel { LogicalName = "relatedid", SchemaName = "RelatedId", DisplayName = "Related ID" },
        new IntegerColumnModel { LogicalName = "count", SchemaName = "Count", DisplayName = "Count" },
        new BigIntColumnModel { LogicalName = "bigcount", SchemaName = "BigCount", DisplayName = "Big Count" },
        new BooleanColumnModel { LogicalName = "isactive", SchemaName = "IsActive", DisplayName = "Active" },
        new DateTimeColumnModel { LogicalName = "createdon", SchemaName = "CreatedOn", DisplayName = "Created On" },
        new DecimalColumnModel { LogicalName = "amount", SchemaName = "Amount", DisplayName = "Amount" },
        new DoubleColumnModel { LogicalName = "ratio", SchemaName = "Ratio", DisplayName = "Ratio" },
        new MoneyColumnModel { LogicalName = "revenue", SchemaName = "Revenue", DisplayName = "Revenue" },
        new EnumColumnModel { LogicalName = "status", SchemaName = "Status", DisplayName = "Status", OptionsetName = "StatusSet", OptionsetValues = new Dictionary<int, string> { { 1, "Active" } } },
        new EnumColumnModel { LogicalName = "statuses", SchemaName = "Statuses", DisplayName = "Statuses", OptionsetName = "StatusSet", IsMultiSelect = true, OptionsetValues = new Dictionary<int, string> { { 1, "Active" } } },
        new ManagedColumnModel("DateTime", IsNullable: true) { LogicalName = "manageddatetime", SchemaName = "ManagedDateTime", DisplayName = "Managed DateTime" },
        new ManagedColumnModel("EntityReference", IsNullable: true) { LogicalName = "managedlookup", SchemaName = "ManagedLookup", DisplayName = "Managed Lookup" },
        new StringColumnModel { LogicalName = "name", SchemaName = "Name", DisplayName = "Name" },
        new LookupColumnModel { LogicalName = "contactid", SchemaName = "ContactId", DisplayName = "Contact" },
    };
}