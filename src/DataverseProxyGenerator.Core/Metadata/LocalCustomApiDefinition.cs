using DataverseProxyGenerator.Core.Domain;

namespace DataverseProxyGenerator.Core.Metadata;

public sealed record LocalCustomApiDefinition(CustomApiModel Api, string SourceLocation);