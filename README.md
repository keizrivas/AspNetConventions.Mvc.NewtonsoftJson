# AspNetConventions.Mvc.NewtonsoftJson

[![License](https://img.shields.io/github/license/keizrivas/AspNetConventions.Mvc.NewtonsoftJson?label=License&labelColor=383f47)](https://github.com/keizrivas/AspNetConventions.Mvc.NewtonsoftJson?tab=MIT-1-ov-file)
[![Build Status](https://github.com/keizrivas/AspNetConventions.Mvc.NewtonsoftJson/actions/workflows/build.yml/badge.svg)](https://github.com/keizrivas/AspNetConventions.Mvc.NewtonsoftJson/actions/workflows/build.yml)
[![NuGet Version](https://img.shields.io/nuget/v/AspNetConventions.Mvc.NewtonsoftJson.svg?color=00a6f4&logo=nuget&logoColor=959da5&label=NuGet&labelColor=383f47)](https://www.nuget.org/packages/AspNetConventions.Mvc.NewtonsoftJson)

**Newtonsoft.Json serialization for [AspNetConventions](https://www.nuget.org/packages/AspNetConventions)** — keeps every convention you already configured, and swaps the serializer underneath for Json.NET.

## Why?

Plenty of codebases are still tied to Newtonsoft.Json: `JObject` payloads, `JsonConverter` implementations, `[JsonProperty]` attributes, `TypeNameHandling`, or a third-party library that only understands Json.NET. This package lets those applications adopt AspNetConventions without rewriting their serialization layer.

The adapter reads the exact same `JsonSerializationOptions` as the built-in System.Text.Json one, so casing, property ordering, ignore conditions, converters and hooks all keep behaving the same.

## Installation

```bash
dotnet add package AspNetConventions.Mvc.NewtonsoftJson
```

## Usage

Chain it after `AddAspNetConventions()`:

```csharp
builder.Services
    .AddControllers()
    .AddAspNetConventions(options =>
    {
        options.Json.CaseStyle = CasingStyle.SnakeCase;
        options.Json.IgnoreCondition = IgnoreCondition.WhenWritingNull;
    })
    .AddNewtonsoftJsonConventions();
```

Need something only Json.NET can express? The optional delegate runs last, after every convention has been applied:

```csharp
.AddNewtonsoftJsonConventions(settings =>
{
    settings.DateFormatString = "yyyy-MM-dd";
    settings.ReferenceLoopHandling = ReferenceLoopHandling.Ignore;
});
```

## Scope

This is an MVC-side adapter — it registers on `IMvcBuilder`, so it needs an application that calls `AddControllers()`, `AddControllersWithViews()` or `AddRazorPages()`:

| Endpoint type | Serializer |
| --- | --- |
| MVC controllers | Newtonsoft.Json |
| Razor Pages | Newtonsoft.Json |
| Global exception handler | Newtonsoft.Json |
| Minimal APIs | System.Text.Json |

Minimal API endpoints are not covered. `Results.Json` and `WriteAsJsonAsync` are hard-wired to `Microsoft.AspNetCore.Http.Json.JsonOptions`, whose `SerializerOptions` is a concrete `System.Text.Json.JsonSerializerOptions` — there is no seam for Json.NET. Those endpoints keep being written by System.Text.Json, still following the conventions you configured.

## Option mapping

| `JsonSerializationOptions` | Json.NET |
| --- | --- |
| `CaseStyle` / `CaseConverter` | `NamingStrategy` on the contract resolver |
| `PreserveDictionaryKeys` | `ProcessDictionaryKeys` on the naming strategy |
| `ConfigureTypes` / `ScanAssemblies` | `ConventionContractResolver` |
| `IgnoreCondition` | `NullValueHandling` + `DefaultValueHandling`, applied only when writing |
| `WriteIndented` | `Formatting` |
| `MaxDepth` | `MaxDepth` |
| `UseStringEnumConverter` | `StringEnumConverter` |
| `Converters` | `JsonSerializerSettings.Converters` (entries implementing Json.NET's `JsonConverter`) |
| `NumberHandling.WriteAsString` | bundled `NumberAsStringConverter` |
| `NumberHandling.AllowNamedFloatingPointLiterals` | `FloatFormatHandling.String` (`"NaN"`, `"Infinity"`), used with every value |
| `Hooks` | applied by the contract resolver |

Two options have no Json.NET counterpart and are ignored:

- **`CaseInsensitive`** — Json.NET always matches property names case-insensitively when reading.
- **`AllowTrailingCommas`** — not configurable on `JsonSerializerSettings`.

`IgnoreCondition.Always` has no global equivalent either (System.Text.Json rejects it as a default too); it degrades to ignoring nulls and defaults. Use `ConfigureTypes` to drop specific properties or types outright.

Dictionary keys follow the casing style too, so different keys can end up with the same name. When keys are data, set `options.Json.PreserveDictionaryKeys = true` to write them unchanged. `Metadata` and validation error keys always follow the casing style.

## Documentation

Visit the full documentation at: **[keizrivas.github.io/AspNetConventions](https://keizrivas.github.io/AspNetConventions/)**

## Contributing

[Contributions](https://github.com/keizrivas/AspNetConventions.Mvc.NewtonsoftJson), [issues](https://github.com/keizrivas/AspNetConventions.Mvc.NewtonsoftJson/issues), and [feature requests](https://github.com/keizrivas/AspNetConventions.Mvc.NewtonsoftJson/pulls) are welcome!

## License

This project is licensed under the MIT License. See [LICENSE](https://github.com/keizrivas/AspNetConventions.Mvc.NewtonsoftJson/blob/main/LICENSE) for details.
