using Mantarraya.Auth.Api.Models.HinebaCatalog;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Mantarraya.Auth.Api;

public sealed class HinebaCatalogRequestSchemaFilter : ISchemaFilter
{
    public void Apply(OpenApiSchema schema, SchemaFilterContext context)
    {
        if (context.Type == typeof(CatalogSearchRequest))
        {
            schema.AdditionalPropertiesAllowed = false;
            if (schema.Properties.TryGetValue("modoConsulta", out var mode))
                mode.Enum = [new OpenApiString("inicial"), new OpenApiString("texto"), new OpenApiString("filtros")];
        }

        if (context.Type == typeof(CatalogProductDeactivationRequest))
            schema.AdditionalPropertiesAllowed = false;
    }
}
