-- NO EJECUTAR hasta guarda HTTP desplegada/acreditada y confirmación de destino.
-- Inserta un rol en catálogo existente: requiere confirmación bajo AUTH-012-009. No asigna cuentas.
SET XACT_ABORT ON;
DECLARE @ApplicationId uniqueidentifier;
SELECT @ApplicationId=Id FROM security.Applications WHERE Code=N'TURNNO' AND IsActive=1;
IF @ApplicationId IS NULL THROW 50141,'TURNNO active application required.',1;
BEGIN TRANSACTION;
IF NOT EXISTS(SELECT 1 FROM security.Roles WITH(UPDLOCK,HOLDLOCK) WHERE ApplicationId=@ApplicationId AND Name=N'SysAdmin')
    INSERT security.Roles(Name,Description,ApplicationId) VALUES(N'SysAdmin',N'Administración de dispositivos Kiosk TURNNO',@ApplicationId);
COMMIT;
