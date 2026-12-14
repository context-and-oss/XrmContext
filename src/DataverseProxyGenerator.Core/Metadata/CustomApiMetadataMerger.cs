using DataverseProxyGenerator.Core.Domain;
using DataverseProxyGenerator.Core.Generation.Utilities;

namespace DataverseProxyGenerator.Core.Metadata;

public static class CustomApiMetadataMerger
{
    public static IReadOnlyList<CustomApiModel> Merge(IEnumerable<CustomApiModel> deployedApis, IEnumerable<CustomApiModel> localApis)
    {
        ArgumentNullException.ThrowIfNull(deployedApis);
        ArgumentNullException.ThrowIfNull(localApis);

        var result = new Dictionary<string, CustomApiModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var api in deployedApis)
        {
            // The same deployed API can be included in multiple configured solutions.
            result.TryAdd(api.UniqueName, api);
        }

        var localNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var api in localApis)
        {
            if (!localNames.Add(api.UniqueName))
            {
                throw new InvalidOperationException($"Duplicate local Custom API '{api.UniqueName}'.");
            }

            // Replace, do not union: deleted parameters must disappear from generated code.
            result[api.UniqueName] = api;
        }

        var generatedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var uniqueName in result.Values.Select(api => api.UniqueName))
        {
            var name = GenerationUtilities.SanitizeName(uniqueName);
            if (generatedNames.TryGetValue(name, out var previous))
            {
                throw new InvalidOperationException($"Custom APIs '{previous}' and '{uniqueName}' produce the same generated class name '{name}'.");
            }

            generatedNames.Add(name, uniqueName);
        }

        return result.Values.OrderBy(api => api.UniqueName, StringComparer.Ordinal).ToList();
    }
}