using DataverseProxyGenerator.Core.Domain;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace DataverseProxyGenerator.Core.Metadata;

/// <summary>
/// Reads declarative XrmPluginCore registrations without compiling or executing plug-ins.
/// Unsupported builder usage fails rather than falling back to stale deployed metadata.
/// </summary>
public static class XrmPluginCoreCustomApiParser
{
    public static IReadOnlyList<LocalCustomApiDefinition> Parse(Compilation compilation, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(compilation);
        var result = new List<LocalCustomApiDefinition>();
        foreach (var tree in compilation.SyntaxTrees)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var syntaxError = tree.GetDiagnostics(cancellationToken).FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error);
            if (syntaxError is not null)
            {
                throw new InvalidOperationException($"Local Custom API source has a C# syntax error: {syntaxError}");
            }

            var semanticModel = compilation.GetSemanticModel(tree);
            foreach (var declaration in tree.GetRoot(cancellationToken).DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var symbol = semanticModel.GetDeclaredSymbol(declaration, cancellationToken) as INamedTypeSymbol;
                if (!InheritsFromPlugin(symbol))
                {
                    RejectUnresolvedRegistration(declaration, semanticModel);
                    continue;
                }

                var reader = new ConstructorReader(semanticModel);
                foreach (var member in declaration.Members)
                {
                    if (member is ConstructorDeclarationSyntax { ParameterList.Parameters.Count: 0 } constructor)
                    {
                        reader.Read(constructor);
                    }
                    else if (member is not TypeDeclarationSyntax)
                    {
                        RejectRegistrationOutsideConstructor(member, semanticModel);
                    }
                }

                result.AddRange(reader.Definitions);
            }
        }

        return result;
    }

    private static void RejectRegistrationOutsideConstructor(MemberDeclarationSyntax member, SemanticModel semanticModel)
    {
        foreach (var invocation in member.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(IsRegisterApi))
        {
            var info = semanticModel.GetSymbolInfo(invocation);
            if (info.Symbol is not IMethodSymbol method || method.ContainingType.ToDisplayString() == "XrmPluginCore.Plugin")
            {
                throw Error(invocation, "RegisterAPI must be declared directly in the parameterless plug-in constructor.");
            }
        }
    }

    private static void RejectUnresolvedRegistration(ClassDeclarationSyntax declaration, SemanticModel semanticModel)
    {
        foreach (var invocation in declaration.DescendantNodes().OfType<InvocationExpressionSyntax>().Where(IsRegisterApi))
        {
            var info = semanticModel.GetSymbolInfo(invocation);
            if (info.Symbol is null && info.CandidateSymbols.Length == 0)
            {
                throw Error(invocation, "Cannot resolve RegisterAPI or its declaring plug-in type. Ensure project references and NuGet dependencies are restored.");
            }
        }
    }

    private static bool InheritsFromPlugin(INamedTypeSymbol? type)
    {
        for (var current = type?.BaseType; current is not null; current = current.BaseType)
        {
            if (current.ToDisplayString() == "XrmPluginCore.Plugin")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRegisterApi(InvocationExpressionSyntax invocation) => MethodName(invocation) == "RegisterAPI";

    private static string MethodName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        SimpleNameSyntax name => name.Identifier.ValueText,
        MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
        _ => string.Empty,
    };

    private static string SourceLocation(SyntaxNode node)
    {
        var span = node.GetLocation().GetLineSpan();
        return $"{span.Path}({span.StartLinePosition.Line + 1},{span.StartLinePosition.Character + 1})";
    }

    private static InvalidOperationException Error(SyntaxNode node, string message) =>
        new($"{SourceLocation(node)}: {message} Local Custom API metadata cannot be safely inferred; use declarative, constant-valued registration calls.");

    private sealed class ConstructorReader(SemanticModel semanticModel)
    {
        private readonly Dictionary<string, ApiBuilder> variables = new(StringComparer.Ordinal);
        private readonly List<ApiBuilder> registrations = [];

        public IEnumerable<LocalCustomApiDefinition> Definitions => registrations.Select(builder => new LocalCustomApiDefinition(builder.Model, builder.Location));

        public void Read(ConstructorDeclarationSyntax constructor)
        {
            if (constructor.ExpressionBody is not null)
            {
                Evaluate(constructor.ExpressionBody.Expression);
            }

            if (constructor.Body is not null)
            {
                foreach (var statement in constructor.Body.Statements)
                {
                    switch (statement)
                    {
                        case ExpressionStatementSyntax expression:
                            Evaluate(expression.Expression);
                            break;
                        case LocalDeclarationStatementSyntax local:
                            foreach (var variable in local.Declaration.Variables)
                            {
                                var builder = variable.Initializer is null ? null : Evaluate(variable.Initializer.Value);
                                if (builder is not null)
                                {
                                    variables.Add(variable.Identifier.ValueText, builder);
                                }
                            }

                            break;
                        default:
                            RejectBuilderUsage(statement);
                            break;
                    }
                }
            }

            if (registrations.Count > 1)
            {
                throw Error(constructor, "Only one Custom API registration per plug-in class is supported by XrmPluginCore.");
            }
        }

        private ApiBuilder? Evaluate(ExpressionSyntax expression)
        {
            if (expression is ParenthesizedExpressionSyntax parenthesized)
            {
                return Evaluate(parenthesized.Expression);
            }

            if (expression is IdentifierNameSyntax identifier)
            {
                return variables.GetValueOrDefault(identifier.Identifier.ValueText);
            }

            if (expression is not InvocationExpressionSyntax invocation)
            {
                RejectBuilderUsage(expression);
                return null;
            }

            if (IsRegisterApi(invocation))
            {
                var method = ResolveMethod(invocation);
                if (method.ContainingType.ToDisplayString() != "XrmPluginCore.Plugin")
                {
                    return null;
                }

                var name = GetString(invocation, "name", required: true);
                var builder = new ApiBuilder(
                    new CustomApiModel
                    {
                        UniqueName = name,
                        DisplayName = name,
                        Description = $"CustomAPI Definition for {name}",
                    },
                    SourceLocation(invocation));
                registrations.Add(builder);
                return builder;
            }

            var receiver = invocation.Expression is MemberAccessExpressionSyntax access ? Evaluate(access.Expression) : null;
            if (receiver is null)
            {
                RejectBuilderUsage(invocation);
                return null;
            }

            Apply(invocation, receiver);
            return receiver;
        }

        private void Apply(InvocationExpressionSyntax invocation, ApiBuilder builder)
        {
            if (ResolveMethod(invocation).ContainingType.ToDisplayString() != "XrmPluginCore.CustomApis.CustomApiConfigBuilder")
            {
                throw Error(invocation, "Custom registration extension/helper methods are not supported.");
            }

            switch (MethodName(invocation))
            {
                case "AddRequestParameter":
                    AddParameter(invocation, builder, request: true);
                    break;
                case "AddResponseProperty":
                    AddParameter(invocation, builder, request: false);
                    break;
                case "SetDescription":
                    builder.Model = builder.Model with { Description = GetString(invocation, "description") };
                    break;
                case "MakeFunction":
                    builder.Model = builder.Model with { IsFunction = true };
                    break;
                case "Bind":
                    Bind(invocation, builder);
                    break;
                case "AllowCustomProcessingStep":
                case "MakePrivate":
                case "EnableForWorkFlow":
                case "EnableCustomization":
                case "SetOwner":
                case "WithExecutePrivilegeName":
                case "WithExecutePrivilege":
                    // Deployment-only settings do not affect the SDK request/response classes.
                    break;
                default:
                    throw Error(invocation, $"Unsupported CustomApiConfigBuilder method '{MethodName(invocation)}'.");
            }
        }

        private void AddParameter(InvocationExpressionSyntax invocation, ApiBuilder builder, bool request)
        {
            var uniqueName = GetString(invocation, "uniqueName", required: true);
            var parameters = request ? builder.Model.RequestParameters : builder.Model.ResponseProperties;
            if (parameters.Any(parameter => string.Equals(parameter.UniqueName, uniqueName, StringComparison.OrdinalIgnoreCase)))
            {
                throw Error(invocation, $"Duplicate {(request ? "request parameter" : "response property")} '{uniqueName}'.");
            }

            var value = GetConstant(invocation, "type", required: true);
            if (value is not int number || !Enum.IsDefined(typeof(CustomApiParameterType), number))
            {
                throw Error(invocation, "The parameter type must be a supported CustomApiParameterType constant.");
            }

            var name = $"{builder.Model.UniqueName}-{(request ? "In" : "Out")}-{uniqueName}";
            parameters.Add(new CustomApiParameterModel
            {
                Name = name,
                UniqueName = uniqueName,
                DisplayName = GetConstant(invocation, "displayName") as string ?? name,
                Description = GetString(invocation, "description"),
                Type = (CustomApiParameterType)number,
                IsOptional = request && GetConstant(invocation, "isOptional") is true,
                LogicalEntityName = GetConstant(invocation, "logicalEntityName") as string,
            });
        }

        private void Bind(InvocationExpressionSyntax invocation, ApiBuilder builder)
        {
            if (GetConstant(invocation, "bindingType", required: true) is not int value ||
                !Enum.IsDefined(typeof(CustomApiBindingType), value))
            {
                throw Error(invocation, "Binding type must be a supported BindingType constant.");
            }

            var method = ResolveMethod(invocation);
            var type = method.TypeArguments.SingleOrDefault() as INamedTypeSymbol;
            var logicalName = type?.GetAttributes()
                .FirstOrDefault(attribute => attribute.AttributeClass?.ToDisplayString() == "Microsoft.Xrm.Sdk.Client.EntityLogicalNameAttribute")
                ?.ConstructorArguments.FirstOrDefault().Value as string;
            logicalName ??= type?.GetMembers("EntityLogicalName").OfType<IFieldSymbol>()
                .FirstOrDefault(field => field.IsConst)?.ConstantValue as string;
            if (string.IsNullOrWhiteSpace(logicalName))
            {
                throw Error(invocation, "The bound entity type must expose EntityLogicalNameAttribute or a constant EntityLogicalName.");
            }

            builder.Model = builder.Model with { BindingType = (CustomApiBindingType)value, BoundEntityLogicalName = logicalName };
        }

        private string GetString(InvocationExpressionSyntax invocation, string parameter, bool required = false)
        {
            var value = GetConstant(invocation, parameter, required);
            if (value is null && !required)
            {
                return string.Empty;
            }

            if (value is string text && (!required || !string.IsNullOrWhiteSpace(text)))
            {
                return text;
            }

            var qualifier = required ? "non-empty " : string.Empty;
            throw Error(invocation, $"'{parameter}' must be a constant {qualifier}string.");
        }

        private object? GetConstant(InvocationExpressionSyntax invocation, string parameter, bool required = false)
        {
            var method = ResolveMethod(invocation);
            var position = -1;
            for (var i = 0; i < method.Parameters.Length; i++)
            {
                if (method.Parameters[i].Name == parameter)
                {
                    position = i;
                    break;
                }
            }

            if (position < 0)
            {
                if (required)
                {
                    throw Error(invocation, $"Unsupported overload: missing '{parameter}' argument.");
                }

                return null;
            }

            var argument = invocation.ArgumentList.Arguments.FirstOrDefault(arg => arg.NameColon?.Name.Identifier.ValueText == parameter);
            if (argument is null && position < invocation.ArgumentList.Arguments.Count && invocation.ArgumentList.Arguments[position].NameColon is null)
            {
                argument = invocation.ArgumentList.Arguments[position];
            }

            if (argument is null)
            {
                var symbol = method.Parameters[position];
                if (symbol.HasExplicitDefaultValue)
                {
                    return symbol.ExplicitDefaultValue;
                }

                throw Error(invocation, $"Missing '{parameter}' argument.");
            }

            var constant = semanticModel.GetConstantValue(argument.Expression);
            return constant.HasValue ? constant.Value : throw Error(argument, $"'{parameter}' must be a compile-time constant.");
        }

        private IMethodSymbol ResolveMethod(InvocationExpressionSyntax invocation)
        {
            var info = semanticModel.GetSymbolInfo(invocation);
            if (info.Symbol is IMethodSymbol method)
            {
                return method;
            }

            // Missing generated handler types can prevent overload resolution, but registration
            // metadata remains readable when all candidate overloads expose the same arguments.
            var candidates = info.CandidateSymbols.OfType<IMethodSymbol>().ToList();
            if (candidates.Count > 0 && candidates.TrueForAll(candidate => candidate.ContainingType.ToDisplayString() == "XrmPluginCore.Plugin"))
            {
                return candidates[0];
            }

            throw Error(invocation, "Cannot resolve XrmPluginCore registration method. Ensure project references and NuGet dependencies are restored.");
        }

        private void RejectBuilderUsage(SyntaxNode node)
        {
            if (node.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(IsRegisterApi) ||
                node.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(identifier => variables.ContainsKey(identifier.Identifier.ValueText)))
            {
                throw Error(node, "Registration helper calls, assignments, and conditional or dynamic builder usage are not supported.");
            }
        }

        private sealed class ApiBuilder(CustomApiModel model, string location)
        {
            public CustomApiModel Model { get; set; } = model;

            public string Location { get; } = location;
        }
    }
}