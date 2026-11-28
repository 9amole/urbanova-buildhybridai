using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Renders pipeline contract enums as string schemas carrying the exact contract values
/// (<c>JsonStringEnumMemberNameAttribute</c> names, e.g. <c>HIGH</c>/<c>MEDIUM</c>/<c>LOW</c>)
/// instead of the CLR member names. Only enums that declare the attribute on every member are
/// touched — Domain enums and any other enum keep their generated schema, and this filter does
/// not change global serialization behavior.
/// </summary>
public sealed class PipelineEnumSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        ArgumentNullException.ThrowIfNull(schema);
        ArgumentNullException.ThrowIfNull(context);

        var values = GetStringEnumValues(context.Type);

        if (values is null)
        {
            return;
        }

        schema.Type = "string";
        schema.Format = null;
        schema.Enum = values.Select(value => (IOpenApiAny)new OpenApiString(value)).ToList();
    }

    /// <summary>
    /// Contract string values for a pipeline contract enum, or <c>null</c> when the type is not an
    /// enum, lives outside the pipeline contract namespace, or has any member without a
    /// JSON string name. Pure and testable without a schema context.
    /// </summary>
    public static IReadOnlyList<string>? GetStringEnumValues(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        if (!type.IsEnum
            || type.Namespace is null
            || !type.Namespace.StartsWith("Urbanova.Application.PipelineIntegration", StringComparison.Ordinal))
        {
            return null;
        }

        var names = Enum.GetNames(type);
        var values = new List<string>(names.Length);

        foreach (var name in names)
        {
            var attribute = type.GetMember(name).Single().GetCustomAttribute<JsonStringEnumMemberNameAttribute>();

            if (attribute is null || string.IsNullOrWhiteSpace(attribute.Name))
            {
                return null;
            }

            values.Add(attribute.Name);
        }

        return values;
    }
}
