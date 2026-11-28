using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Urbanova.Api.Swagger;

/// <summary>
/// Enriches Domain enums with informative descriptions listing integer values and their member names.
/// </summary>
public sealed class DomainEnumSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (!context.Type.IsEnum || context.Type.Namespace != "Urbanova.Domain")
            return;

        var names = Enum.GetNames(context.Type);
        var values = Enum.GetValues(context.Type).Cast<int>().ToArray();

        var descriptions = names.Zip(values, (name, val) => $"{val} = {name}");
        schema.Description = string.IsNullOrWhiteSpace(schema.Description)
            ? $"Values: {string.Join(", ", descriptions)}"
            : $"{schema.Description} (Values: {string.Join(", ", descriptions)})";

        var enumNamesArray = new OpenApiArray();
        foreach (var name in names)
        {
            enumNamesArray.Add(new OpenApiString(name));
        }
        schema.Extensions["x-enumNames"] = enumNamesArray;
    }
}
