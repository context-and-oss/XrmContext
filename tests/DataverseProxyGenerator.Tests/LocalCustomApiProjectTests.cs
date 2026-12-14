using System.Diagnostics;
using DataverseProxyGenerator.Core.Metadata;

namespace DataverseProxyGenerator.Tests;

public class LocalCustomApiProjectTests
{
    [Fact]
    public async Task Empty_Project_List_Is_Disabled_Without_Loading_MSBuild()
    {
        Assert.Empty(await new LocalCustomApiMetadataReader().ReadAsync([]));
    }

    [Theory]
    [InlineData("")]
    [InlineData("missing.csproj")]
    [InlineData("README.md")]
    public async Task Rejects_Invalid_Project_Paths(string project)
    {
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => new LocalCustomApiMetadataReader().ReadAsync([project]));
        Assert.Contains("LocalCustomApiProjects", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_Project_Compile_Items_References_And_Conditional_Symbols_Without_Building()
    {
        using var fixture = new ProjectFixture();
        var project = await fixture.CreateProjectAsync("Plugins", "prefix_First");
        var definitions = await new LocalCustomApiMetadataReader().ReadAsync([project, project]);
        var api = Assert.Single(definitions);
        Assert.Equal("prefix_First", api.UniqueName);
        Assert.Equal("Count", Assert.Single(api.RequestParameters).UniqueName);
        Assert.Equal("Message", Assert.Single(api.ResponseProperties).UniqueName);
        var binDirectory = Path.Combine(Path.GetDirectoryName(project)!, "bin");
        Assert.Empty(Directory.Exists(binDirectory) ? Directory.GetFiles(binDirectory, "*.dll", SearchOption.AllDirectories) : []);
        var frameworkProject = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(project))!, "Framework", "Framework.csproj");
        var explicitlyIncluded = await new LocalCustomApiMetadataReader().ReadAsync([project, frameworkProject]);
        Assert.Equal(2, explicitlyIncluded.Count);
        Assert.Contains(explicitlyIncluded, definition => definition.UniqueName == "prefix_Referenced");
    }

    [Fact]
    public async Task Reads_Multiple_Projects_And_Reports_Duplicate_Source_Locations()
    {
        using var fixture = new ProjectFixture();
        var first = await fixture.CreateProjectAsync("First", "prefix_First");
        var second = await fixture.CreateProjectAsync("Second", "prefix_Second");
        var reader = new LocalCustomApiMetadataReader();
        Assert.Equal(2, (await reader.ReadAsync([first, second])).Count);
        var secondSource = Path.Combine(Path.GetDirectoryName(second)!, "Api.cs");
        var source = await File.ReadAllTextAsync(secondSource);
        await File.WriteAllTextAsync(secondSource, source.Replace("prefix_Second", "prefix_First", StringComparison.Ordinal));
        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync([first, second]));
        Assert.Contains("Duplicate local Custom API 'prefix_First'", exception.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine("First", "Api.cs"), exception.Message, StringComparison.Ordinal);
        Assert.Contains(Path.Combine("Second", "Api.cs"), exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Supports_Relative_Project_Paths()
    {
        using var fixture = new ProjectFixture();
        var project = await fixture.CreateProjectAsync("Plugins", "prefix_First");
        var relativePath = Path.GetRelativePath(Directory.GetCurrentDirectory(), project);
        Assert.Single(await new LocalCustomApiMetadataReader().ReadAsync([relativePath]));
    }

    [Fact]
    public async Task Missing_Project_Reference_Does_Not_Silently_Fall_Back_To_Deployed_Metadata()
    {
        using var fixture = new ProjectFixture();
        var project = await fixture.CreateProjectAsync("Plugins", "prefix_First");
        var frameworkDirectory = Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(project))!, "Framework");
        Directory.Delete(frameworkDirectory, recursive: true);
        await Assert.ThrowsAsync<InvalidOperationException>(() => new LocalCustomApiMetadataReader().ReadAsync([project]));
    }

    private sealed class ProjectFixture : IDisposable
    {
        private readonly string directory = Path.Combine(Path.GetTempPath(), "LocalCustomApiTests", Guid.NewGuid().ToString("N"));

        public async Task<string> CreateProjectAsync(string name, string apiName)
        {
            var frameworkDirectory = Path.Combine(directory, "Framework");
            Directory.CreateDirectory(frameworkDirectory);
            await File.WriteAllTextAsync(Path.Combine(frameworkDirectory, "Framework.csproj"), "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
            const string referencedApi = """
                public class ReferencedApi : XrmPluginCore.Plugin
                {
                    public ReferencedApi() { RegisterAPI("prefix_Referenced", _ => { }); }
                }
                """;
            await File.WriteAllTextAsync(Path.Combine(frameworkDirectory, "Framework.cs"), LocalCustomApiTestSource.Framework + referencedApi);
            var projectDirectory = Path.Combine(directory, name);
            Directory.CreateDirectory(projectDirectory);
            var project = Path.Combine(projectDirectory, name + ".csproj");
            const string projectXml = """
                <Project Sdk="Microsoft.NET.Sdk">
                  <PropertyGroup>
                    <TargetFramework>net10.0</TargetFramework>
                    <DefineConstants>LOCAL_API</DefineConstants>
                  </PropertyGroup>
                  <ItemGroup>
                    <ProjectReference Include="../Framework/Framework.csproj" />
                    <Compile Remove="Excluded.cs" />
                    <Compile Include="../Linked.cs" Link="Linked.cs" />
                  </ItemGroup>
                </Project>
                """;
            await File.WriteAllTextAsync(project, projectXml);
            var registration = $"RegisterAPI<Service>(\"{apiName}\", nameof(Service.Handle)).AddRequestParameter(\"Count\", CustomApiParameterType.Integer).AddResponseProperty(Linked.ParameterName, CustomApiParameterType.String);";
            var source = LocalCustomApiTestSource.Plugin(registration) + """
                public class Service
                {
                    public MissingResponse Handle(MissingRequest request) => null;
                }
                """;
            await File.WriteAllTextAsync(Path.Combine(projectDirectory, "Api.cs"), source);
            await File.WriteAllTextAsync(Path.Combine(projectDirectory, "Excluded.cs"), LocalCustomApiTestSource.Plugin("RegisterAPI(\"must_not_be_discovered\", Handle);"));
            const string linkedSource = """
                public static class Linked
                {
                #if LOCAL_API
                    public const string ParameterName = "Message";
                #else
                    public const string ParameterName = "wrong_conditional_branch";
                #endif
                }
                """;
            await File.WriteAllTextAsync(Path.Combine(directory, "Linked.cs"), linkedSource);
            await RestoreAsync(project);
            return project;
        }

        public void Dispose()
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, recursive: true);
            }
        }

        private static async Task RestoreAsync(string project)
        {
            var startInfo = new ProcessStartInfo("dotnet") { RedirectStandardOutput = true, RedirectStandardError = true };
            startInfo.ArgumentList.Add("restore");
            startInfo.ArgumentList.Add(project);
            using var process = Process.Start(startInfo)!;
            var output = process.StandardOutput.ReadToEndAsync();
            var errors = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            await process.WaitForExitAsync(timeout.Token);
            Assert.True(process.ExitCode == 0, await output + await errors);
        }
    }
}