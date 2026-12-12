using Mantarraya.Auth.Api.Models.HinebaCatalog;
using Microsoft.OpenApi.Any;
using Microsoft.OpenApi.Models;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Mantarraya.Auth.Api;

public sealed class HinebaInventoryAdjustmentOperationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (!string.Equals(context.ApiDescription.RelativePath?.TrimEnd('/'),
                "api/hineba/catalogo/existencias/ajustar", StringComparison.OrdinalIgnoreCase)
            || !string.Equals(context.ApiDescription.HttpMethod, "POST", StringComparison.OrdinalIgnoreCase))
            return;

        operation.RequestBody = new OpenApiRequestBody
        {
            Required = true,
            Content =
            {
                ["multipart/form-data"] = new OpenApiMediaType
                {
                    Schema = new OpenApiSchema
                    {
                        Type = "object",
                        Required = new HashSet<string>(["action"]),
                        Properties =
                        {
                            ["action"] = new OpenApiSchema { Type = "string", Enum = [new OpenApiString("save"), new OpenApiString("status"), new OpenApiString("photo")] },
                            ["operationId"] = new OpenApiSchema { Type = "string", Format = "uuid" },
                            ["productId"] = new OpenApiSchema { Type = "integer", Format = "int32" },
                            ["expectedOnHandQuantity"] = new OpenApiSchema { Type = "number", Format = "decimal" },
                            ["targetOnHandQuantity"] = new OpenApiSchema { Type = "number", Format = "decimal" },
                            ["photo"] = new OpenApiSchema { Type = "string", Format = "binary" }
                        }
                    }
                },
                ["application/json"] = new OpenApiMediaType
                {
                    Schema = context.SchemaGenerator.GenerateSchema(typeof(CatalogStockBalanceUpdateRequest), context.SchemaRepository)
                }
            }
        };

        if (operation.Responses.TryGetValue("200", out var success))
        {
            success.Content.Clear();
            var webSchema = context.SchemaGenerator.GenerateSchema(
                typeof(CatalogStockBalanceUpdateResponse), context.SchemaRepository);
            var mobileSchema = context.SchemaGenerator.GenerateSchema(
                typeof(CatalogInventoryMobileResponse), context.SchemaRepository);
            success.Content["application/json"] = new OpenApiMediaType
            {
                Schema = new OpenApiSchema { OneOf = [webSchema, mobileSchema] }
            };
            success.Content["image/jpeg"] = new OpenApiMediaType
            {
                Schema = new OpenApiSchema { Type = "string", Format = "binary" }
            };
        }

        operation.Responses["204"] = new OpenApiResponse { Description = "El producto no tiene fotografía guardada." };

        foreach (var statusCode in new[] { "400", "403", "404", "409", "503" })
        {
            if (!operation.Responses.TryGetValue(statusCode, out var errorResponse))
            {
                errorResponse = new OpenApiResponse { Description = "Error de la operación." };
                operation.Responses[statusCode] = errorResponse;
            }
            errorResponse.Content.Clear();
            errorResponse.Content["application/json"] = new OpenApiMediaType
            {
                Schema = context.SchemaGenerator.GenerateSchema(typeof(CatalogApiError), context.SchemaRepository)
            };
        }
    }
}
