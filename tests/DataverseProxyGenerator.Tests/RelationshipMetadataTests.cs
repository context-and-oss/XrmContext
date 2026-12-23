using DataverseProxyGenerator.Core.Generation;
using DataverseProxyGenerator.Tests.Localization;
using Microsoft.Xrm.Sdk.Metadata;

namespace DataverseProxyGenerator.Tests;

public sealed class RelationshipMetadataTests
{
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task GeneratesIntersectNameOnlyForManyToManyInBothDirections(bool singleFile, bool nullableTypes)
    {
        var sample = MetadataLocalizationTestHelper.CreateEntity();
        var team = MetadataLocalizationTestHelper.CreateEntity();
        team.LogicalName = "team";
        team.SchemaName = "Team";
        var membership = new ManyToManyRelationshipMetadata
        {
            SchemaName = "SampleTeams",
            Entity1LogicalName = "sample",
            Entity2LogicalName = "team",
            Entity1IntersectAttribute = "samplekey",
            Entity2IntersectAttribute = "teamkey",
            IntersectEntityName = "custom_membership",
        };
        var owner = new OneToManyRelationshipMetadata
        {
            SchemaName = "OwningTeam",
            ReferencedEntity = "team",
            ReferencedAttribute = "teamid",
            ReferencingEntity = "sample",
            ReferencingAttribute = "ownerid",
        };
        MetadataLocalizationTestHelper.SetProperty(sample, nameof(sample.ManyToManyRelationships), new[] { membership });
        MetadataLocalizationTestHelper.SetProperty(team, nameof(team.ManyToManyRelationships), new[] { membership });
        MetadataLocalizationTestHelper.SetProperty(sample, nameof(sample.ManyToOneRelationships), new[] { owner });
        MetadataLocalizationTestHelper.SetProperty(team, nameof(team.OneToManyRelationships), new[] { owner });

        var sampleTable = MetadataLocalizationTestHelper.BuildTable(sample, relatedEntity: team);
        var teamTable = MetadataLocalizationTestHelper.BuildTable(team, relatedEntity: sample);
        var config = new XrmGenerationConfig(
            "Output",
            "TestNamespace",
            "TestContext",
            new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal),
            SingleFile: singleFile,
            NullableTypes: nullableTypes);
        var files = await new CSharpProxyGenerator().GenerateCodeAsync([sampleTable, teamTable], [], config).ToListAsync();
        var output = string.Join('\n', files.Select(file => file.Content));

        var stringType = nullableTypes ? "string?" : "string";
        output.Should().Contain($"public {stringType} IntersectEntityName {{ get; }}")
            .And.Contain($"{stringType} intersectEntityName = null)")
            .And.Contain("IntersectEntityName = intersectEntityName;")
            .And.Contain("""[RelationshipMetadata("ManyToMany", "samplekey", "team", "teamkey", "Entity1", "custom_membership")]""")
            .And.Contain("""[RelationshipMetadata("ManyToMany", "teamkey", "sample", "samplekey", "Entity2", "custom_membership")]""")
            .And.Contain("""[RelationshipMetadata("ManyToOne", "ownerid", "team", "teamid", "Referencing")]""")
            .And.Contain("""[RelationshipMetadata("OneToMany", "teamid", "sample", "ownerid", "Referenced")]""");
    }
}
