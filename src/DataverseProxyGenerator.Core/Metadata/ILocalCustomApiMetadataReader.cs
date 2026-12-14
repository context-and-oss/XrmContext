using DataverseProxyGenerator.Core.Domain;

namespace DataverseProxyGenerator.Core.Metadata;

public interface ILocalCustomApiMetadataReader
{
    Task<IReadOnlyList<CustomApiModel>> ReadAsync(IReadOnlyList<string> projects, CancellationToken cancellationToken = default);
}