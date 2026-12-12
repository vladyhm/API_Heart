/* SPEC005 — script preparado, NO aplicado a TEST/producción.
   Revisión real: no existe este SP; Applications tiene Id GUID único,
   Code nvarchar(50) único e IsActive bit.
   Desplegar antes de la API; comprobar EXECUTE de la identidad de API.
   No cambia catálogo, usuarios, roles ni permisos.
*/
SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE [security].[Auth_GetApplicationCodeById]
    @ApplicationId UNIQUEIDENTIFIER
AS
BEGIN
    SET NOCOUNT ON;
    SELECT [Code]
    FROM [security].[Applications]
    WHERE [Id] = @ApplicationId AND [IsActive] = 1;
END;
GO
