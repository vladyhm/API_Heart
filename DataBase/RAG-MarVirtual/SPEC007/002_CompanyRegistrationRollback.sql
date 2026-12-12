SET XACT_ABORT ON;
SET NOCOUNT ON;

IF NOT
(
    DB_NAME()=N'MarVirtualDb_Dev'
    OR (CONVERT(INT,SERVERPROPERTY('IsLocalDB'))=1 AND DB_NAME() LIKE N'FaroSpec007[_]%' AND LEN(DB_NAME())=44)
)
    THROW 51600,'SPEC007 rollback: destino no autorizado.',1;
GO

IF OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationSchemaVersion',N'U') IS NULL
    THROW 51800,'SPEC007 rollback: no se encontró el marcador de versión esperado.',1;
IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.CompanyRegistrationSchemaVersion
              WHERE VersionKey=N'v1' AND Signature=N'SPEC007-COMPANY-REGISTRATION-V1-20261207')
    THROW 51800,'SPEC007 rollback: la firma de versión no coincide.',1;
GO

BEGIN TRANSACTION;
DECLARE @LockResult INT;
EXEC @LockResult=sys.sp_getapplock @Resource=N'SPEC007:CompanyRegistration:Migration',
  @LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
IF @LockResult<0 THROW 51703,'SPEC007 rollback: no fue posible bloquear la migración.',1;

IF OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationOperations',N'U') IS NOT NULL
   AND EXISTS(SELECT 1 FROM MARVIRTUAL.CompanyRegistrationOperations)
    THROW 51801,'SPEC007 rollback cancelado: hay resultados/operaciones que se deben conservar.',1;
IF OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationViews',N'U') IS NOT NULL
   AND EXISTS(SELECT 1 FROM MARVIRTUAL.CompanyRegistrationViews)
    THROW 51801,'SPEC007 rollback cancelado: hay vistas operativas que requieren retención.',1;

IF OBJECT_ID(N'MARVIRTUAL.Chat_CompanyRegistration',N'P') IS NOT NULL
    DROP PROCEDURE MARVIRTUAL.Chat_CompanyRegistration;
IF OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationOperations',N'U') IS NOT NULL
    DROP TABLE MARVIRTUAL.CompanyRegistrationOperations;
IF OBJECT_ID(N'MARVIRTUAL.CompanyRegistrationViews',N'U') IS NOT NULL
    DROP TABLE MARVIRTUAL.CompanyRegistrationViews;
IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND name=N'UX_GeneralCompanies_FaroCodeKey')
    DROP INDEX UX_GeneralCompanies_FaroCodeKey ON security.GeneralCompanies;
IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'security.GeneralCompanies') AND name=N'UX_GeneralCompanies_FaroNameKey')
    DROP INDEX UX_GeneralCompanies_FaroNameKey ON security.GeneralCompanies;
IF COL_LENGTH(N'security.GeneralCompanies',N'FaroCodeKey') IS NOT NULL
    ALTER TABLE security.GeneralCompanies DROP COLUMN FaroCodeKey;
IF COL_LENGTH(N'security.GeneralCompanies',N'FaroNameKey') IS NOT NULL
    ALTER TABLE security.GeneralCompanies DROP COLUMN FaroNameKey;
DROP TABLE MARVIRTUAL.CompanyRegistrationSchemaVersion;
COMMIT TRANSACTION;
GO
