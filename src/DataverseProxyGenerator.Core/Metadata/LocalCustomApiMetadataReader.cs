using DataverseProxyGenerator.Core.Domain;
using Microsoft.Build.Locator;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.MSBuild;

namespace DataverseProxyGenerator.Core.Metadata;

public sealed class LocalCustomApiMetadataReader : ILocalCustomApiMetadataReader
{
    private static readonly object RegistrationLock = new();

    public async Task<IReadOnlyList<CustomApiModel>> ReadAsync(IReadOnlyList<string> projects, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projects);
        if (projects.Count == 0)
        {
            return [];
        }

        var paths = projects.Select(ValidateProjectPath).ToList();
        lock (RegistrationLock)
        {
            if (!MSBuildLocator.IsRegistered)
            {
                MSBuildLocator.RegisterDefaults();
            }
        }

        var definitions = new Dictionary<string, LocalCustomApiDefinition>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths.Distinct(StringComparer.Ordinal))
        {
            using var workspace = MSBuildWorkspace.Create();
            workspace.LoadMetadataForReferencedProjects = false;
            var project = await workspace.OpenProjectAsync(path, cancellationToken: cancellationToken);
            var solution = workspace.CurrentSolution;
            foreach (var loadedProject in solution.Projects)
            {
                solution = solution.WithProjectAnalyzerReferences(loadedProject.Id, []);
            }

            var compilation = await solution.GetProject(project.Id)!.GetCompilationAsync(cancellationToken);
            var failures = workspace.Diagnostics.Where(diagnostic => diagnostic.Kind == WorkspaceDiagnosticKind.Failure)
                .Select(diagnostic => diagnostic.Message).ToList();
            if (failures.Count > 0 || compilation is null)
            {
                throw new InvalidOperationException($"Unable to read local Custom API project '{path}'. Restore its dependencies first. {string.Join(Environment.NewLine, failures)}");
            }

            // No assembly emit, source-generator execution, or plug-in instantiation is required.
            foreach (var definition in XrmPluginCoreCustomApiParser.Parse(compilation, cancellationToken))
            {
                if (definitions.TryGetValue(definition.Api.UniqueName, out var previous))
                {
                    throw new InvalidOperationException($"Duplicate local Custom API '{definition.Api.UniqueName}' at {previous.SourceLocation} and {definition.SourceLocation}.");
                }

                definitions.Add(definition.Api.UniqueName, definition);
            }
        }

        return definitions.Values.Select(definition => definition.Api).ToList();
    }

    private static string ValidateProjectPath(string project)
    {
        if (string.IsNullOrWhiteSpace(project) ||
            !string.Equals(Path.GetExtension(project), ".csproj", StringComparison.OrdinalIgnoreCase) || !File.Exists(project))
        {
            throw new ArgumentException($"LocalCustomApiProjects must contain existing .csproj paths: '{project}'", nameof(project));
        }

        return Path.GetFullPath(project);
    }
}