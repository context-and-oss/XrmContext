using System.Reflection;
using DataverseProxyGenerator.Core;
using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation;
using DataverseProxyGenerator.Core.Metadata;
using DataverseProxyGenerator.Core.Output;
using DataverseProxyGenerator.Tool;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace DataverseProxyGenerator.Tests;

public class LocalCustomApiWorkflowTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Disabled_Or_Empty_Local_Projects_Do_Not_Resolve_The_Reader(bool generateCustomApis)
    {
        var fetcher = CreateFetcher([]);
        var writer = Substitute.For<IOutputWriter>();
        using var host = CreateHost(fetcher, writer);
        var config = CreateConfig(generateCustomApis, generateCustomApis ? [] : ["invalid.csproj"]);
        await RunWorkflowAsync(host, config);
        await writer.Received(1).WriteFilesAsync(Arg.Any<IAsyncEnumerable<GeneratedFile>>(), "output");
        if (generateCustomApis)
        {
            await fetcher.Received(1).FetchCustomApisAsync();
        }
        else
        {
            await fetcher.DidNotReceive().FetchCustomApisAsync();
        }
    }

    [Fact]
    public async Task Workflow_Generates_Local_Replacement_And_Undeployed_Api()
    {
        var deployed = new CustomApiModel
        {
            UniqueName = "prefix_Test",
            RequestParameters = [new() { UniqueName = "Removed", Type = CustomApiParameterType.StringType }],
        };
        var local = new CustomApiModel
        {
            UniqueName = "prefix_Test",
            RequestParameters = [new() { UniqueName = "Added", Type = CustomApiParameterType.IntegerType }],
        };
        var reader = Substitute.For<ILocalCustomApiMetadataReader>();
        reader.ReadAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<CustomApiModel>>([local, new() { UniqueName = "prefix_New" }]));
        var writer = Substitute.For<IOutputWriter>();
        IReadOnlyList<GeneratedFile> written = [];
        writer.WriteFilesAsync(Arg.Any<IAsyncEnumerable<GeneratedFile>>(), Arg.Any<string>()).Returns(async call =>
        {
            written = await call.Arg<IAsyncEnumerable<GeneratedFile>>().ToListAsync();
        });
        using var host = CreateHost(CreateFetcher([deployed]), writer, reader);
        await RunWorkflowAsync(host, CreateConfig(generateCustomApis: true, ["Plugins.csproj"]));
        await reader.Received(1).ReadAsync(Arg.Is<IReadOnlyList<string>>(projects => projects.Single() == "Plugins.csproj"), Arg.Any<CancellationToken>());
        var request = written.Single(file => file.Filename.EndsWith("prefix_TestRequest.cs", StringComparison.Ordinal));
        Assert.Contains("int Added", request.Content, StringComparison.Ordinal);
        Assert.DoesNotContain("Removed", request.Content, StringComparison.Ordinal);
        Assert.Contains(written, file => file.Filename.EndsWith("prefix_NewRequest.cs", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Invalid_Local_Source_Fails_Before_Remote_Fetch_Or_Output_Cleanup()
    {
        var fetcher = CreateFetcher([]);
        var writer = Substitute.For<IOutputWriter>();
        var reader = Substitute.For<ILocalCustomApiMetadataReader>();
        reader.ReadAsync(Arg.Any<IReadOnlyList<string>>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<IReadOnlyList<CustomApiModel>>(new InvalidOperationException("Invalid local registration")));
        using var host = CreateHost(fetcher, writer, reader);
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => RunWorkflowAsync(host, CreateConfig(generateCustomApis: true, ["Plugins.csproj"])));
        Assert.Contains("Invalid local registration", exception.InnerException!.Message, StringComparison.Ordinal);
        await fetcher.DidNotReceive().FetchMetadataAsync();
        await fetcher.DidNotReceive().FetchCustomApisAsync();
        await writer.DidNotReceive().WriteFilesAsync(Arg.Any<IAsyncEnumerable<GeneratedFile>>(), Arg.Any<string>());
    }

    private static IDataverseMetadataFetcher CreateFetcher(IEnumerable<CustomApiModel> deployedApis)
    {
        var fetcher = Substitute.For<IDataverseMetadataFetcher>();
        fetcher.FetchMetadataAsync().Returns(Task.FromResult<IEnumerable<TableModel>>([]));
        fetcher.FetchCustomApisAsync().Returns(Task.FromResult(deployedApis));
        return fetcher;
    }

    private static IHost CreateHost(IDataverseMetadataFetcher fetcher, IOutputWriter writer, ILocalCustomApiMetadataReader? reader = null)
    {
        var factory = Substitute.For<IMetadataSourceFactory>();
        factory.CreateFetcher(MetadataSourceType.Dataverse, Arg.Any<XrmFetchConfig>()).Returns(fetcher);
        return new HostBuilder().ConfigureServices(services =>
        {
            services.AddLogging();
            services.AddSingleton(factory);
            services.AddSingleton(writer);
            services.AddSingleton<ICodeGenerator, CSharpProxyGenerator>();
            if (reader is not null)
            {
                services.AddSingleton(reader);
            }
        }).Build();
    }

    private static XrmContextConfig CreateConfig(bool generateCustomApis, IReadOnlyList<string> projects) => new(
        new XrmFetchConfig([], ["account"], string.Empty, new Dictionary<string, string>(StringComparer.Ordinal)) { LocalCustomApiProjects = projects },
        new XrmGenerationConfig("output", "Test", "Xrm", new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal), GenerateCustomApis: generateCustomApis));

    private static Task RunWorkflowAsync(IHost host, XrmContextConfig config)
    {
        var program = typeof(CommandLineParser).Assembly.GetType("DataverseProxyGenerator.Tool.Program", throwOnError: true)!;
        var workflow = program.GetMethod("RunWorkflowAsync", BindingFlags.Static | BindingFlags.NonPublic)!;
        return (Task)workflow.Invoke(null, [host, config])!;
    }
}