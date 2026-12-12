using Mantarraya.Auth.Api.Models.HinebaCatalog;

namespace Mantarraya.Auth.Api.Data;

/// <summary>Maps known procedure error numbers to stable API errors without leaking SQL details.</summary>
public static class HinebaCatalogSqlErrorMapper
{
    public static HinebaCatalogOperationException? Map(int number)
    {
        var (code, message, status) = number switch
        {
            51020 or 51023 or 51031 or 51038 => ("NOT_FOUND", "El catálogo no está disponible.", 404),
            50883 or 50884 or 50885 or 50886 => ("FORBIDDEN", "No tiene permiso para esta operación.", 403),
            51021 or 51024 or 51032 or 51039 or 51042 or 51043 => ("FORBIDDEN", "No tiene permiso para esta operación.", 403),
            51022 or 51025 or 51030 or 51033 or 51037 => ("INVALID_REQUEST", "Los datos de la solicitud no son válidos.", 400),
            51034 or 51035 or 51040 or 51041 => ("CONFLICT", "El registro cambió o no cumple las condiciones actuales.", 409),
            51036 => ("CONFLICT", "Ya existe un registro con ese nombre en la empresa.", 409),
            51130 => ("CONFLICT", "OperationId ya fue utilizado con otro producto o payload.", 409),
            51131 => ("CONFLICT", "El saldo cambió desde la lectura. Actualice el detalle e inténtelo de nuevo.", 409),
            51132 => ("UNAVAILABLE", "El catálogo no está disponible temporalmente.", 503),
            51133 or 51134 => ("FORBIDDEN", "La operación no está autorizada para este ámbito.", 403),
            51135 => ("INVALID_REQUEST", "Los datos de saldo u OperationId no son válidos.", 400),
            51136 => ("NOT_FOUND", "El producto no está disponible en este catálogo.", 404),
            53030 or 53031 => ("FORBIDDEN", "La operación no está autorizada para este ámbito.", 403),
            53032 or 53033 or 53034 or 53037 or 53042 or 53044 or 53048 or 53050 or 53053 =>
                ("INVALID_REQUEST", "Los datos de la solicitud no son válidos.", 400),
            53035 or 53036 => ("NOT_FOUND", "El producto u operación no está disponible.", 404),
            53038 or 53041 => ("UNAVAILABLE", "El inventario no está disponible temporalmente.", 503),
            53039 or 53040 or 53043 or 53045 or 53046 or 53047 or 53049 or 53051 or 53052 or 53054 =>
                ("CONFLICT", "La operación cambió o requiere conciliación.", 409),
            2601 or 2627 => ("CONFLICT", "El registro entra en conflicto con una operación existente.", 409),
            50912 or 50932 => ("INVALID_REQUEST", "Los datos de la solicitud no son válidos.", 400),
            50910 or 50911 or 50930 or 50931 or 50950 or 50951 => ("FORBIDDEN", "La operación no está autorizada para este ámbito.", 403),
            50915 or 50916 or 50934 or 50938 or 50952 => ("NOT_FOUND", "La familia, marca o referencia no está disponible.", 404),
            >= 50913 and <= 50918 or >= 50933 and <= 50942 => ("CONFLICT", "El registro cambió o no cumple las condiciones actuales.", 409),
            50722 or 50723 or 50742 or 50762 or 50922 => ("INVALID_REQUEST", "Los datos de la solicitud no son válidos.", 400),
            50720 or 50730 or 50740 or 50760 or 50920 => ("FORBIDDEN", "La operación no está autorizada para este ámbito.", 403),
            50721 or 50731 or 50741 or 50761 or 50921 => ("FORBIDDEN", "Se requiere permiso para esta operación.", 403),
            50744 or 50763 or 50765 or 50923 => ("NOT_FOUND", "El producto, marca o contexto no está disponible.", 404),
            50743 or (>= 50745 and <= 50749) or 50764 or 50924 => ("CONFLICT", "El registro cambió o no cumple las condiciones actuales.", 409),
            51710 or 51711 => ("FORBIDDEN", "La operación no está autorizada para este ámbito.", 403),
            51712 or 51713 => ("INVALID_REQUEST", "Los datos de la solicitud no son válidos.", 400),
            51714 => ("NOT_FOUND", "La referencia no está disponible.", 404),
            52210 or 52220 => ("FORBIDDEN", "No tiene permiso para esta operación.", 403),
            52211 or 52221 => ("INVALID_REQUEST", "Los datos de la solicitud no son válidos.", 400),
            52212 or 52223 => ("NOT_FOUND", "La referencia no está disponible.", 404),
            52213 => ("CONFLICT", "El código ya está asignado a otra referencia.", 409),
            52214 or 52222 => ("CONFLICT", "El registro cambió; actualice la consulta e inténtelo de nuevo.", 409),
            _ => (string.Empty, string.Empty, 0)
        };
        return status == 0 ? null : new HinebaCatalogOperationException(code, message, status);
    }
}
