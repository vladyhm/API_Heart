-- Aplicar solo tras revertir API Q021 y cotejar el objeto con la migración revisada.
-- No ejecutar automáticamente ni borrar otro procedimiento con ese nombre.
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51950, N'Solo DEV.', 1;
IF OBJECT_ID(N'MARVIRTUAL.Chat_ListEntities',N'P') IS NULL THROW 51952, N'Catalog procedure is absent; nothing was dropped.', 1;
DECLARE @Definition NVARCHAR(MAX)=OBJECT_DEFINITION(OBJECT_ID(N'MARVIRTUAL.Chat_ListEntities'));
IF @Definition IS NULL OR @Definition NOT LIKE N'%SPEC006_Q021_GENERAL_CATALOGS_V1%'
    OR @Definition NOT LIKE N'%CREATE TABLE #Catalog%'
    THROW 51953, N'Procedure does not match Q021 marker; review manually.', 1;
DROP PROCEDURE MARVIRTUAL.Chat_ListEntities;
GO
