using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation;

namespace DataverseProxyGenerator.Tests;

public sealed class RetrieveMethodTests
{
    [Fact]
    public async Task EntityClass_ShouldGenerateStaticRetrieveMethod()
    {
        // Arrange
        var table = new TableModel
        {
            SchemaName = "Account",
            LogicalName = "account",
            DisplayName = "Account",
            Description = "Business account",
            EntityTypeCode = 1,
            PrimaryNameAttribute = "name",
            PrimaryIdAttribute = "accountid",
            IsIntersect = false,
            Columns = new ColumnModel[]
            {
                new StringColumnModel
                {
                    SchemaName = "Name",
                    LogicalName = "name",
                    DisplayName = "Name",
                    MaxLength = 100,
                },
            },
            Relationships = new List<RelationshipModel>(),
        };

        var generator = new CSharpProxyGenerator();

        // Act
        var files = generator.GenerateCodeAsync(
            [table],
            [],
            new XrmGenerationConfig("Output", "TestNamespace", "TestContextName", new Dictionary<string, IReadOnlyList<string>>(StringComparer.InvariantCulture).AsReadOnly()));
        var file = await files.FirstOrDefaultAsync(f => f.Filename.EndsWith("Account.cs", StringComparison.InvariantCulture));

        // Assert
        file.Should().NotBeNull();
        file!.Content.Should().Contain("using System.Linq.Expressions;");
        file.Content.Should().Contain("public static Account Retrieve(IOrganizationService service, Guid id, params Expression<Func<Account, object?>>[] columns)");
        file.Content.Should().Contain("return service.Retrieve(id, columns);");
    }

    [Fact]
    public async Task EntityClass_ShouldGenerateStaticGetColumnNameMethod()
    {
        // Arrange
        var table = new TableModel
        {
            SchemaName = "Account",
            LogicalName = "account",
            DisplayName = "Account",
            Description = "This is an Account",
            EntityTypeCode = 1,
            PrimaryNameAttribute = "name",
            PrimaryIdAttribute = "accountid",
            IsIntersect = false,
            Columns = new ColumnModel[]
            {
                new StringColumnModel
                {
                    SchemaName = "Name",
                    LogicalName = "name",
                    DisplayName = "Name",
                    MaxLength = 100,
                },
            },
            Relationships = new List<RelationshipModel>(),
        };

        var generator = new CSharpProxyGenerator();

        // Act
        var files = generator.GenerateCodeAsync(
            new[] { table },
            Enumerable.Empty<CustomApiModel>(),
            new XrmGenerationConfig("Output", "TestNamespace", "TestContextName", new Dictionary<string, IReadOnlyList<string>>(StringComparer.InvariantCulture).AsReadOnly()));
        var file = await files.FirstOrDefaultAsync(f => f.Filename.EndsWith("Account.cs", StringComparison.InvariantCulture));

        // Assert
        file.Should().NotBeNull();
        file!.Content.Should().Contain("using System.Linq.Expressions;");
        file.Content.Should().Contain("/// <summary>");
        file.Content.Should().Contain("/// Gets the logical column name for a property on the Account entity, using the AttributeLogicalNameAttribute if present.");
        file.Content.Should().Contain("/// </summary>");
        file.Content.Should().Contain("/// <param name=\"columns\">Expressions that specify columns to retrieve</param>");
        file.Content.Should().Contain("/// <returns>Name of column</returns>");
        file.Content.Should().Contain("/// <exception cref=\"ArgumentNullException\">If no expression is provided</exception>");
        file.Content.Should().Contain("/// <exception cref=\"ArgumentException\">If the expression is not x => x.column</exception>");
        file.Content.Should().Contain("public static string GetColumnName(Expression<Func<Account, object?>> column)");
        file.Content.Should().Contain("return TableAttributeHelpers.GetColumnName(column);");
    }

    [Fact]
    public async Task TableAttributeHelpers_ShouldGenerateRetrieveExtensionMethod()
    {
        // Arrange
        var table = new TableModel
        {
            SchemaName = "TestEntity",
            LogicalName = "testentity",
            DisplayName = "Test Entity",
            Description = "Test entity",
            EntityTypeCode = 1,
            PrimaryNameAttribute = "name",
            PrimaryIdAttribute = "testentityid",
            IsIntersect = false,
            Columns = new ColumnModel[]
            {
                new StringColumnModel
                {
                    SchemaName = "Name",
                    LogicalName = "name",
                    DisplayName = "Name",
                    MaxLength = 100,
                },
            },
            Relationships = new List<RelationshipModel>(),
        };

        var generator = new CSharpProxyGenerator();

        // Act
        var files = generator.GenerateCodeAsync(
            new[] { table },
            Enumerable.Empty<CustomApiModel>(),
            new XrmGenerationConfig("Output", "TestNamespace", "TestContextName", new Dictionary<string, IReadOnlyList<string>>(StringComparer.InvariantCulture).AsReadOnly()));
        var file = await files.FirstOrDefaultAsync(f => f.Filename.EndsWith("TableAttributeHelpers.cs", StringComparison.InvariantCulture));

        // Assert
        file.Should().NotBeNull();
        file!.Content.Should().Contain("using Microsoft.Xrm.Sdk.Query;");
        file.Content.Should().Contain("public static T Retrieve<T>(this IOrganizationService service, Guid id, params Expression<Func<T, object?>>[] attrs)");
        file.Content.Should().Contain("where T : Entity, new()");
        file.Content.Should().Contain("var columnNames = attrs.Select(attr => GetColumnName(attr)).ToArray();");
        file.Content.Should().Contain("return service.Retrieve(entityLogicalName, id, columnSet).ToEntity<T>();");
    }

    [Fact]
    public async Task EntityClass_ShouldGenerateAlternateKeyRetrieveMethods()
    {
        // Arrange
        var table = new TableModel
        {
            SchemaName = "Account",
            LogicalName = "account",
            DisplayName = "Account",
            Description = "Business account",
            EntityTypeCode = 1,
            PrimaryNameAttribute = "name",
            PrimaryIdAttribute = "accountid",
            IsIntersect = false,
            Columns = new ColumnModel[]
            {
                new StringColumnModel
                {
                    SchemaName = "Name",
                    LogicalName = "name",
                    DisplayName = "Name",
                    MaxLength = 100,
                },
                new IntegerColumnModel
                {
                    SchemaName = "AccountNumber",
                    LogicalName = "new_accountnumber",
                    DisplayName = "Account Number",
                    Min = 0,
                    Max = 999999,
                },
            },
            Relationships = new List<RelationshipModel>(),
            Keys = new List<AlternateKeyModel>
            {
                new AlternateKeyModel
                {
                    SchemaName = "ThisKey",
                    DisplayName = "This Key",
                    KeyAttributes = new List<ColumnModel>
                    {
                        new StringColumnModel
                        {
                            SchemaName = "Name",
                            LogicalName = "name",
                            DisplayName = "Name",
                            MaxLength = 100,
                        },
                        new IntegerColumnModel
                        {
                            SchemaName = "AccountNumber",
                            LogicalName = "new_accountnumber",
                            DisplayName = "Account Number",
                            Min = 0,
                            Max = 999999,
                        },
                    },
                },
            },
        };

        var generator = new CSharpProxyGenerator();

        // Act
        var files = generator.GenerateCodeAsync(
            new[] { table },
            Enumerable.Empty<CustomApiModel>(),
            new XrmGenerationConfig("Output", "TestNamespace", "TestContextName", new Dictionary<string, IReadOnlyList<string>>(StringComparer.InvariantCulture).AsReadOnly()));
        var file = await files.FirstOrDefaultAsync(f => f.Filename.EndsWith("Account.cs", StringComparison.InvariantCulture));

        // Assert
        file.Should().NotBeNull();
        file!.Content.Should().Contain("public static Account Retrieve_ThisKey(IOrganizationService service, string Name, int AccountNumber, params Expression<Func<Account, object?>>[] columns)");
        file.Content.Should().Contain("var keyedEntityReference = new EntityReference(EntityLogicalName, new KeyAttributeCollection");
        file.Content.Should().Contain("[\"name\"] = Name,");
        file.Content.Should().Contain("[\"new_accountnumber\"] = AccountNumber");
        file.Content.Should().Contain("return service.Retrieve(keyedEntityReference, columns);");
    }

    [Fact]
    public async Task EntityClass_ShouldGenerateChainableAlternateKeySetter()
    {
        // Arrange
        var name = new StringColumnModel { SchemaName = "Name", LogicalName = "name", DisplayName = "Name", MaxLength = 100 };
        var category = new EnumColumnModel { SchemaName = "Category", LogicalName = "category", DisplayName = "Category", OptionsetName = "account_category" };
        var table = CreateAccount([name, category], new AlternateKeyModel { SchemaName = "NameCategoryKey", DisplayName = "Name Category", KeyAttributes = [name, category] });

        // Act
        var content = await GenerateAccountAsync(table);

        // Assert
        content.Should().Contain("public Account AltKey_NameCategoryKey(string Name, account_category Category)");
        content.Should().Contain("KeyAttributes.Clear();");
        content.Should().Contain("KeyAttributes[\"name\"] = Name;");
        content.Should().Contain("KeyAttributes[\"category\"] = new OptionSetValue((int)Category);");
        content.Should().Contain("return this;");
        content.Should().Contain("[\"category\"] = new OptionSetValue((int)Category),");
        content.Should().NotContain("public Account(string Name");
    }

    [Fact]
    public async Task EntityClass_ShouldGenerateAlternateKeySetterForEveryKey_WhenSignaturesOverlap()
    {
        // Arrange
        var name = new StringColumnModel { SchemaName = "Name", LogicalName = "name", DisplayName = "Name", MaxLength = 100 };
        var code = new StringColumnModel { SchemaName = "Code", LogicalName = "code", DisplayName = "Code", MaxLength = 100 };
        var externalId = new LookupColumnModel { SchemaName = "ExternalId", LogicalName = "externalid", DisplayName = "External Id", TargetTable = "contact" };
        var table = CreateAccount(
            [name, code, externalId],
            new AlternateKeyModel { SchemaName = "NameKey", DisplayName = "Name", KeyAttributes = [name] },
            new AlternateKeyModel { SchemaName = "CodeKey", DisplayName = "Code", KeyAttributes = [code] },
            new AlternateKeyModel { SchemaName = "ExternalIdKey", DisplayName = "External Id", KeyAttributes = [externalId] });

        // Act
        var content = await GenerateAccountAsync(table);

        // Assert
        content.Should().Contain("public Account AltKey_NameKey(string Name)");
        content.Should().Contain("public Account AltKey_CodeKey(string Code)");
        content.Should().Contain("public Account AltKey_ExternalIdKey(Guid ExternalId)");
    }

    [Fact]
    public async Task EntityClass_ShouldUseGuidParameter_ForUniqueIdentifierKeyColumn()
    {
        // Arrange
        var objectId = new UniqueIdentifierColumnModel { SchemaName = "AzureActiveDirectoryObjectId", LogicalName = "azureactivedirectoryobjectid", DisplayName = "Azure AD Object ID" };
        var table = CreateAccount([objectId], new AlternateKeyModel { SchemaName = "aadobjectid", DisplayName = "AAD ObjectId", KeyAttributes = [objectId] });

        // Act
        var content = await GenerateAccountAsync(table);

        // Assert
        content.Should().Contain("public Account AltKey_aadobjectid(Guid AzureActiveDirectoryObjectId)");
        content.Should().Contain("KeyAttributes[\"azureactivedirectoryobjectid\"] = AzureActiveDirectoryObjectId;");
        content.Should().Contain("public static Account Retrieve_aadobjectid(IOrganizationService service, Guid AzureActiveDirectoryObjectId, params Expression<Func<Account, object?>>[] columns)");
        content.Should().NotContain("object AzureActiveDirectoryObjectId");
    }

    [Fact]
    public async Task EntityClass_ShouldUseGuidParameter_ForPrimaryIdKeyColumn()
    {
        // Arrange
        var primaryId = new PrimaryIdColumnModel { SchemaName = "AccountId", LogicalName = "accountid", DisplayName = "Account" };
        var partitionId = new StringColumnModel { SchemaName = "PartitionId", LogicalName = "partitionid", DisplayName = "Partition Id", MaxLength = 100 };
        var table = CreateAccount([primaryId, partitionId], new AlternateKeyModel { SchemaName = "KeyForNoSqlEntityWithPKPartitionId", DisplayName = "Entity key for NoSql Entity that contains PrimaryKey and PartitionId attributes", KeyAttributes = [primaryId, partitionId] });

        // Act
        var content = await GenerateAccountAsync(table);

        // Assert
        content.Should().Contain("public Account AltKey_KeyForNoSqlEntityWithPKPartitionId(Guid AccountId, string PartitionId)");
        content.Should().Contain("KeyAttributes[\"accountid\"] = AccountId;");
        content.Should().Contain("public static Account Retrieve_KeyForNoSqlEntityWithPKPartitionId(IOrganizationService service, Guid AccountId, string PartitionId, params Expression<Func<Account, object?>>[] columns)");
        content.Should().NotContain("object AccountId");
    }

    private static TableModel CreateAccount(ColumnModel[] columns, params AlternateKeyModel[] keys) => new()
    {
        SchemaName = "Account",
        LogicalName = "account",
        DisplayName = "Account",
        EntityTypeCode = 1,
        PrimaryNameAttribute = "name",
        PrimaryIdAttribute = "accountid",
        Columns = columns,
        Keys = keys,
    };

    private static async Task<string> GenerateAccountAsync(TableModel table)
    {
        var files = new CSharpProxyGenerator().GenerateCodeAsync(
            [table],
            [],
            new XrmGenerationConfig("Output", "TestNamespace", "TestContextName", new Dictionary<string, IReadOnlyList<string>>(StringComparer.InvariantCulture).AsReadOnly()));
        var file = await files.FirstOrDefaultAsync(f => f.Filename.EndsWith("Account.cs", StringComparison.InvariantCulture));
        file.Should().NotBeNull();
        return file!.Content;
    }
}