using System.Globalization;
using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation;
using DataverseProxyGenerator.Core.Generation.Generators;
using DataverseProxyGenerator.Core.Metadata;
using DataverseProxyGenerator.Core.Templates;
using DataverseProxyGenerator.Tool.Configuration;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.Configuration;

namespace DataverseProxyGenerator.Tests;

public class LocalCustomApiTests
{
    [Fact]
    public void Configuration_Binds_Project_Array_And_Defaults_To_Empty()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["XrmContext:LocalCustomApiProjects:0"] = "./src/Plugins/Plugins.csproj",
            ["XrmContext:LocalCustomApiProjects:1"] = "./src/Other/Other.csproj",
        }).Build();
        var config = SimpleXrmContextConfigBuilder.BuildFromConfiguration(configuration);
        Assert.Equal(["./src/Plugins/Plugins.csproj", "./src/Other/Other.csproj"], config.Fetch.LocalCustomApiProjects);
        Assert.Empty(SimpleXrmContextConfigBuilder.BuildFromConfiguration(new ConfigurationBuilder().Build()).Fetch.LocalCustomApiProjects);
    }

    [Fact]
    public void Reads_Constants_Nameof_Named_Arguments_And_Descriptions()
    {
        var definition = Assert.Single(Parse("""
            RegisterAPI(name: ApiName, action: Handle)
                .SetDescription("A < B & C")
                .MakeFunction()
                .AddRequestParameter(type: CustomApiParameterType.Integer, uniqueName: ParameterName, isOptional: true, description: "Input count")
                .AddResponseProperty(nameof(TestApi), CustomApiParameterType.String, displayName: "Result", logicalEntityName: "account");
            """));
        Assert.Equal("prefix_Test", definition.Api.UniqueName);
        Assert.True(definition.Api.IsFunction);
        Assert.Equal("A < B & C", definition.Api.Description);
        var input = Assert.Single(definition.Api.RequestParameters);
        Assert.Equal("Count", input.UniqueName);
        Assert.Equal("prefix_Test-In-Count", input.Name);
        Assert.Equal(input.Name, input.DisplayName);
        Assert.Equal("Input count", input.Description);
        Assert.True(input.IsOptional);
        Assert.Equal(CustomApiParameterType.IntegerType, input.Type);
        var output = Assert.Single(definition.Api.ResponseProperties);
        Assert.Equal("TestApi", output.UniqueName);
        Assert.Equal("Result", output.DisplayName);
        Assert.Equal("account", output.LogicalEntityName);
        Assert.False(output.IsOptional);
        Assert.StartsWith("Api.cs(", definition.SourceLocation, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("RegisterAPI<Service>(ApiName, nameof(Service.Handle))")]
    [InlineData("this.RegisterAPI<Service>(ApiName, nameof(Service.Handle))")]
    [InlineData("RegisterAPI<Service>(ApiName, service => service.Handle())")]
    public void Reads_Typed_And_Generic_Action_Overloads_Without_Generated_Types(string registration)
    {
        var source = LocalCustomApiTestSource.Plugin(registration + ".AddRequestParameter(\"Count\", CustomApiParameterType.Integer);") + """
            public class Service
            {
                public MissingResponse Handle(MissingRequest request) => null;
                public void Handle() { }
            }
            """;
        var compilation = Compile(source);
        Assert.Contains(compilation.GetDiagnostics(), diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
        Assert.Equal("prefix_Test", Assert.Single(XrmPluginCoreCustomApiParser.Parse(compilation)).Api.UniqueName);
    }

    [Fact]
    public void Reads_Local_Builder_Variable_And_Separate_Configuration_Calls()
    {
        var api = Assert.Single(Parse("""
            var api = RegisterAPI(ApiName, Handle);
            api.AddRequestParameter("Count", CustomApiParameterType.Integer);
            api.AddResponseProperty("Message", CustomApiParameterType.String);
            api.MakeFunction();
            """)).Api;
        Assert.Single(api.RequestParameters);
        Assert.Single(api.ResponseProperties);
        Assert.True(api.IsFunction);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    [InlineData(11)]
    [InlineData(12)]
    public void Reads_All_Parameter_Types(int value)
    {
        var registration = string.Create(CultureInfo.InvariantCulture, $"RegisterAPI(ApiName, Handle).AddRequestParameter(\"Input\", (CustomApiParameterType){value}).AddResponseProperty(\"Output\", (CustomApiParameterType){value});");
        var api = Assert.Single(Parse(registration)).Api;
        Assert.Equal((CustomApiParameterType)value, Assert.Single(api.RequestParameters).Type);
        Assert.Equal((CustomApiParameterType)value, Assert.Single(api.ResponseProperties).Type);
    }

    [Theory]
    [InlineData("RegisterAPI(Guid.NewGuid().ToString(), Handle);", "compile-time constant")]
    [InlineData("RegisterAPI(ApiName, Handle).AddRequestParameter(\"Count\", (CustomApiParameterType)99);", "supported CustomApiParameterType")]
    [InlineData("RegisterAPI(ApiName, Handle).AddRequestParameter(\"Count\", CustomApiParameterType.Integer, isOptional: DateTime.Now.Day == 1);", "compile-time constant")]
    [InlineData("if (DateTime.Now.Day == 1) RegisterAPI(ApiName, Handle);", "conditional or dynamic")]
    [InlineData("var api = RegisterAPI(ApiName, Handle); if (DateTime.Now.Day == 1) api.MakeFunction();", "conditional or dynamic")]
    [InlineData("var api = RegisterAPI(ApiName, Handle); Configure(api);", "helper calls")]
    [InlineData("var api = RegisterAPI(ApiName, Handle); api = RegisterAPI(\"other\", Handle);", "assignments")]
    [InlineData("RegisterAPI(ApiName, Handle).AddRequestParameter(\"Count\", CustomApiParameterType.Integer).AddRequestParameter(\"count\", CustomApiParameterType.String);", "Duplicate request parameter")]
    [InlineData("RegisterAPI(ApiName, Handle); RegisterAPI(\"other\", Handle);", "Only one")]
    public void Rejects_Unsupported_Or_Ambiguous_Registration(string registration, string expected)
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Parse(registration));
        Assert.Contains(expected, exception.Message, StringComparison.Ordinal);
        Assert.Contains("Api.cs(", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_Registration_In_Helper_Method()
    {
        const string source = """
            public class Api : XrmPluginCore.Plugin
            {
                public Api() { Configure(); }
                private void Configure() { RegisterAPI("prefix_Test", _ => { }); }
            }
            """;
        Assert.Contains("parameterless plug-in constructor", Assert.Throws<InvalidOperationException>(() => XrmPluginCoreCustomApiParser.Parse(Compile(source))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Ignores_Unrelated_RegisterApi_Methods()
    {
        const string source = """
            public class NotAPlugin
            {
                public NotAPlugin() { RegisterAPI("unrelated"); }
                private void RegisterAPI(string name) { }
            }
            """;
        Assert.Empty(XrmPluginCoreCustomApiParser.Parse(Compile(source)));
    }

    [Fact]
    public void Merge_Replaces_Entire_Definition_And_Includes_Undeployed_Apis()
    {
        var old = new CustomApiModel
        {
            Id = Guid.NewGuid(),
            UniqueName = "prefix_Test",
            RequestParameters = [new() { UniqueName = "Removed", Type = CustomApiParameterType.StringType }],
            ResponseProperties = [new() { UniqueName = "OldResult" }],
        };
        var local = Assert.Single(Parse("RegisterAPI(ApiName, Handle).AddRequestParameter(\"Added\", CustomApiParameterType.Integer);")).Api;
        var deployedOnly = new CustomApiModel { UniqueName = "prefix_Deployed" };
        var localOnly = new CustomApiModel { UniqueName = "prefix_New" };
        var result = CustomApiMetadataMerger.Merge([old, deployedOnly, deployedOnly], [local, localOnly]);
        Assert.Equal(3, result.Count);
        Assert.Same(local, result.Single(api => api.UniqueName == "prefix_Test"));
        Assert.Empty(local.ResponseProperties);
        Assert.Equal("Added", Assert.Single(local.RequestParameters).UniqueName);
        Assert.Contains(deployedOnly, result);
        Assert.Contains(localOnly, result);
    }

    [Fact]
    public void Merge_Rejects_Duplicate_Local_Names_Case_Insensitively()
    {
        Assert.Throws<InvalidOperationException>(() => CustomApiMetadataMerger.Merge([], [new() { UniqueName = "prefix_Test" }, new() { UniqueName = "PREFIX_TEST" }]));
    }

    [Fact]
    public void Merge_Local_Overrides_Environment_Name_Case_Insensitively()
    {
        var local = new CustomApiModel { UniqueName = "prefix_Test" };
        Assert.Same(local, Assert.Single(CustomApiMetadataMerger.Merge([new() { UniqueName = "PREFIX_TEST" }], [local])));
    }

    [Theory]
    [InlineData("Entity", true)]
    [InlineData("EntityCollection", false)]
    public async Task Reads_Binding_And_Generates_Implicit_Target_For_Entity_Bound_Apis(string bindingType, bool hasTarget)
    {
        var source = LocalCustomApiTestSource.Plugin($"RegisterAPI(ApiName, Handle).Bind<Account>(BindingType.{bindingType});") + "public class Account { public const string EntityLogicalName = \"account\"; }";
        var api = Assert.Single(XrmPluginCoreCustomApiParser.Parse(Compile(source))).Api;
        Assert.Equal("account", api.BoundEntityLogicalName);
        var context = new GenerationContext { Namespace = "Test", Templates = new EmbeddedTemplateProvider(), Version = "1.0" };
        var files = await new CustomApiGenerator().GenerateAsync(api, context).ToListAsync();
        var request = files.Single(file => file.Filename.EndsWith("Request.cs", StringComparison.Ordinal));
        Assert.Equal(hasTarget, request.Content.Contains("EntityReference Target", StringComparison.Ordinal));
    }

    [Fact]
    public async Task New_Local_Definition_Generates_Sdk_Request_And_Response()
    {
        var api = Assert.Single(Parse("RegisterAPI(ApiName, Handle).AddRequestParameter(\"Count\", CustomApiParameterType.Integer, isOptional: true).AddResponseProperty(\"Message\", CustomApiParameterType.String);")).Api;
        var context = new GenerationContext { Namespace = "Test", Templates = new EmbeddedTemplateProvider(), Version = "1.0", NullableTypes = true };
        var files = await new CustomApiGenerator().GenerateAsync(api, context).ToListAsync();
        Assert.Contains(files, file => file.Content.Contains("int? Count", StringComparison.Ordinal) && file.Content.Contains("OrganizationRequest", StringComparison.Ordinal));
        Assert.Contains(files, file => file.Content.Contains("string Message", StringComparison.Ordinal) && file.Content.Contains("OrganizationResponse", StringComparison.Ordinal));
    }

    [Fact]
    public void Disabled_Generation_Does_Not_Validate_Local_Project_Paths()
    {
        var config = SimpleXrmContextConfigBuilder.BuildFromConfiguration(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["XrmContext:OutputDirectory"] = "output",
            ["XrmContext:Entities:0"] = "account",
            ["XrmContext:GenerateCustomApis"] = "false",
            ["XrmContext:LocalCustomApiProjects:0"] = "missing.csproj",
        }).Build());
        Assert.True(new XrmContextConfigValidator().Validate(config).IsValid);
        Assert.False(new XrmContextConfigValidator().Validate(config with { Generation = config.Generation with { GenerateCustomApis = true } }).IsValid);
    }

    [Fact]
    public void Reads_Registration_From_Partial_Class_With_Constants_In_Another_File()
    {
        var compilation = Compile("""
            public partial class Api : XrmPluginCore.Plugin
            {
                public const string ApiName = "prefix_Partial";
            }
            """).AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
            public partial class Api
            {
                public Api() { RegisterAPI(ApiName, _ => { }); }
            }
            """));
        Assert.Equal("prefix_Partial", Assert.Single(XrmPluginCoreCustomApiParser.Parse(compilation)).Api.UniqueName);
    }

    [Fact]
    public void Rejects_Unresolved_Registration_Instead_Of_Returning_Empty_Metadata()
    {
        var compilation = CSharpCompilation.Create("Unresolved", [CSharpSyntaxTree.ParseText(LocalCustomApiTestSource.Plugin("RegisterAPI(ApiName, Handle);"))]);
        Assert.Throws<InvalidOperationException>(() => XrmPluginCoreCustomApiParser.Parse(compilation));
    }

    [Fact]
    public void Rejects_Conflicting_Generated_Class_Names()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => CustomApiMetadataMerger.Merge(
            [new() { UniqueName = "prefix_Do-Something" }],
            [new() { UniqueName = "prefix_DoSomething" }]));
        Assert.Contains("same generated class name", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Bound_Request_Does_Not_Duplicate_Explicit_Target()
    {
        var api = new CustomApiModel
        {
            UniqueName = "prefix_Bound",
            BindingType = CustomApiBindingType.Entity,
            RequestParameters = [new() { UniqueName = "Target", Type = CustomApiParameterType.EntityReferenceType }],
        };
        var context = new GenerationContext { Namespace = "Test", Templates = new EmbeddedTemplateProvider(), Version = "1.0" };
        var files = await new CustomApiGenerator().GenerateAsync(api, context).ToListAsync();
        var request = files.Single(file => file.Filename.EndsWith("Request.cs", StringComparison.Ordinal));
        Assert.Equal(2, request.Content.Split("EntityReference Target", StringSplitOptions.None).Length);
    }

    [Fact]
    public void Reads_Binding_From_Entity_Logical_Name_Attribute()
    {
        var source = LocalCustomApiTestSource.Plugin("RegisterAPI(ApiName, Handle).Bind<Account>(BindingType.Entity);") +
            "[Microsoft.Xrm.Sdk.Client.EntityLogicalName(\"account\")] public class Account { }";
        var assemblies = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(Microsoft.Xrm.Sdk.Entity).Assembly.Location).Distinct(StringComparer.Ordinal);
        var compilation = Compile(source).WithReferences(assemblies.Select(path => MetadataReference.CreateFromFile(path)));
        var api = Assert.Single(XrmPluginCoreCustomApiParser.Parse(compilation)).Api;
        Assert.Equal("account", api.BoundEntityLogicalName);
        Assert.Equal(CustomApiBindingType.Entity, api.BindingType);
    }

    [Fact]
    public void Rejects_Binding_Without_Static_Entity_Logical_Name()
    {
        var source = LocalCustomApiTestSource.Plugin("RegisterAPI(ApiName, Handle).Bind<Account>(BindingType.Entity);") + "public class Account { }";
        Assert.Contains("bound entity type", Assert.Throws<InvalidOperationException>(() => XrmPluginCoreCustomApiParser.Parse(Compile(source))).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_Syntax_Errors_While_Allowing_Missing_Generated_Types()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => Parse("RegisterAPI(ApiName, Handle)"));
        Assert.Contains("C# syntax error", exception.Message, StringComparison.Ordinal);
        Assert.Contains("Api.cs(", exception.Message, StringComparison.Ordinal);
    }

    private static IReadOnlyList<LocalCustomApiDefinition> Parse(string registration) =>
        XrmPluginCoreCustomApiParser.Parse(Compile("using System;" + LocalCustomApiTestSource.Plugin(registration)));

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "LocalApis",
        [CSharpSyntaxTree.ParseText(LocalCustomApiTestSource.Framework, path: "Framework.cs"), CSharpSyntaxTree.ParseText(source, path: "Api.cs")],
        [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
}