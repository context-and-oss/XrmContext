# XrmContext [![NuGet version](https://badge.fury.io/nu/XrmContext.svg)](https://badge.fury.io/nu/XrmContext)

XrmContext generates early-bound .NET classes for Microsoft Dynamics 365/Dataverse entities. It's similar to CrmSvcUtil or pac modelbuilder but with enhanced features including smaller code files, filtering options, strongly-typed option sets, and helper methods.

## Installation

Install XrmContext as a local dotnet tool for your project:

```bash
# Initialize tool manifest (if not already done)
dotnet new tool-manifest

# Install XrmContext locally
dotnet tool install xrmcontext

# Other team members can restore the tool with:
dotnet tool restore
```

## Configuration

Create an `appsettings.json` file in the root of your repository with your XrmContext configuration:

```json
{
  "XrmContext": {
    "OutputDirectory": "./src/Dataverse",
    "NamespaceSetting": "MyCompany.Dataverse",
    "ServiceContextName": "DataverseContext",
    "Solutions": ["MySolution"],
    "Entities": ["account", "contact", "opportunity"],
    "DeprecatedPrefix": "ZZ_",
    "SingleFile": false,
    "GenerateCustomApis": true,
    "NullableTypes": true,
    "IntersectMapping": {
      "ICustomer": ["account", "contact"]
    },
    "LabelMapping": {
      "\u2714\uFE0F": "checkmark"
    }
  }
}
```

You'll also need to configure your Dataverse connection in the same file. See the [DataverseConnection documentation](https://www.nuget.org/packages/DataverseConnection/) for connection configuration options.

## Usage

Run the tool from your repository root:

```bash
dotnet xrmcontext
```

Override configuration with command-line arguments:

```bash
# Generate specific entities
dotnet xrmcontext --entities account,contact,opportunity

# Output to different directory
dotnet xrmcontext --output ./generated

# Filter by solution
dotnet xrmcontext --solutions MySolution,AnotherSolution

# Use a different namespace
dotnet xrmcontext --namespace MyCompany.CRM
```

## Configuration Options

| Option | Type | Description | Required |
|--------|------|-------------|----------|
| `OutputDirectory` | `string` | Directory where generated files are written | Yes |
| `NamespaceSetting` | `string` | Namespace for generated classes | No (default: "DataverseContext") |
| `ServiceContextName` | `string` | Name of the service context class | No (default: "Xrm") |
| `Solutions` | `string[]` | Array of solution names. Entities and custom APIs are fetched from the solution | No |
| `Entities` | `string[]` | Array of entity logical names to generate. Additional entities beyond those in Solutions | No |
| `DeprecatedPrefix` | `string` | Prefix for marking deprecated attributes | No |
| `SingleFile` | `bool` | Output all classes to a single file | No (default: false) |
| `GenerateCustomApis` | `bool` | Generate custom API classes | No (default: true) |
| `LocalCustomApiProjects` | `string[]` | Plug-in `.csproj` paths. Local API definitions override deployed metadata | No (default: empty) |
| `NullableTypes` | `bool` | Emit nullable reference type annotations in properties and helpers. Set to false for legacy nullability syntax; value type columns (including GUIDs and single-value enums) remain nullable | No (default: true) |
| `IntersectMapping` | `object` | Map interface names to arrays of entity logical names | No |
| `LabelMapping` | `object` | Map unicode characters to readable strings in labels | No |

Each generated C# file starts with `#nullable enable annotations` (`NullableTypes: true`) or `#nullable disable annotations` (`NullableTypes: false`). This keeps the generated reference types annotated or oblivious regardless of the consuming project’s nullable settings, without changing its warning policy.

Generated value-type column properties, including the endpoint GUIDs in native many-to-many (N:N) relationship tables, remain nullable even when `NullableTypes` is `false`, because an SDK entity may omit columns that were not requested. Here, `null` can mean "not loaded into this object"; it does not imply that a persisted relationship can have a missing endpoint.

With `NullableTypes` enabled, file, image, and managed property columns can be `null` when omitted.

**Compatibility note:** In both modes, reading a missing or null required reference-type custom API input or output throws `InvalidOperationException`. Previously, `NullableTypes: false` returned `null` in this case. Set required inputs before reading them. Optional parameters still return `null` when absent.

In either mode, alternate-key `Retrieve` throws `InvalidOperationException` if the service response does not contain an entity.

## Local Custom APIs

Generate API classes from XrmPluginCore registrations before synchronization:

```json
{
  "XrmContext": {
    "LocalCustomApiProjects": ["./src/MyCompany.Plugins/MyCompany.Plugins.csproj"]
  }
}
```

Local definitions replace matching deployed APIs; new APIs are included and deployed-only APIs remain.

- Paths are relative to the working directory. An empty list disables local discovery; `GenerateCustomApis: false` skips all APIs.
- Restore project dependencies first. A compatible .NET SDK is required; a built plug-in DLL is not.
- Use constant-valued `RegisterAPI` calls in parameterless constructors, with fluent calls or local builder variables. Dynamic/helper registrations are unsupported.
- Table metadata still comes from Dataverse. Undeployed APIs can only be tested locally.
- Keep generated proxies in a separate namespace from XrmPluginCore DTOs. The output directory is cleared; keep registration source files outside it.

## Features

- **Smaller code files** - More efficient code generation compared to CrmSvcUtil
- **Flexible filtering** - Filter by solution or specific entities
- **Strongly-typed option sets** - Option sets generated as enums
- **Simplified attributes** - Direct access without `OptionSetValue` wrappers
- **Helper methods** - Additional utility methods for entities and context
- **Deprecation support** - Mark deprecated attributes with custom prefix
- **Interface mapping** - Group entities under common interfaces
- **DebuggerDisplay** - Better debugging experience with display attributes

## Option Set Name Collisions

Tables and option sets are generated into the same namespace. When an option set has the same name as a table (compared case-insensitively), `_Enum` is appended to the enum name. If that name is also taken, a number is added (`_Enum2`, `_Enum3`, ...). Option sets without a collision keep their name.

For example, a table `prefix_ticket` and a global option set `prefix_ticket` generate:

``` CSharp
public partial class prefix_ticket : ExtendedEntity { ... }
public enum prefix_ticket_Enum { ... }
```

Adding a table later can therefore rename an existing enum.
