SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'security.GeneralCompanies',N'U') IS NULL
   OR OBJECT_ID(N'security.Applications',N'U') IS NULL
   OR OBJECT_ID(N'security.CompanyApplications',N'U') IS NULL
    THROW 51300,'SPEC013: falta el esquema de catálogo requerido; no se crea un catálogo sustituto.',1;
IF COL_LENGTH(N'security.CompanyApplications',N'GeneralCompanyId') IS NULL
   OR COL_LENGTH(N'security.CompanyApplications',N'ApplicationId') IS NULL
   OR COL_LENGTH(N'security.CompanyApplications',N'IsActive') IS NULL
    THROW 51300,'SPEC013: security.CompanyApplications no cumple el contrato inspeccionado.',1;
IF OBJECT_ID(N'MARVIRTUAL.CompanyApplicationLink_v1') IS NOT NULL
   AND OBJECT_ID(N'MARVIRTUAL.CompanyApplicationLink_v1',N'P') IS NULL
    THROW 51300,'SPEC013: el nombre del procedimiento existe con un tipo incompatible.',1;
GO

CREATE OR ALTER PROCEDURE MARVIRTUAL.CompanyApplicationLink_v1
    @Action VARCHAR(24),
    @Query NVARCHAR(200)=NULL,
    @CompanyId UNIQUEIDENTIFIER=NULL,
    @ApplicationId UNIQUEIDENTIFIER=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Action IN('SEARCH_COMPANIES','SEARCH_APPLICATIONS')
    BEGIN
        IF @Query IS NULL OR LEN(LTRIM(RTRIM(@Query)))=0 OR LEN(@Query)>200
            THROW 51302,'SPEC013: búsqueda inválida.',1;
        IF @Action='SEARCH_COMPANIES'
        BEGIN
            SELECT TOP(50) Id AS CompanyId,Name,Code
            FROM security.GeneralCompanies
            WHERE IsActive=1 AND (CHARINDEX(LTRIM(RTRIM(@Query)),Name)>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),Code)>0)
            ORDER BY Name,Code,Id;
            RETURN;
        END;
        SELECT TOP(50) Id AS ApplicationId,Name,Code
        FROM security.Applications
        WHERE IsActive=1 AND (CHARINDEX(LTRIM(RTRIM(@Query)),Name)>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),Code)>0)
        ORDER BY Name,Code,Id;
        RETURN;
    END;

    IF @CompanyId IS NULL OR @CompanyId='00000000-0000-0000-0000-000000000000'
       OR @ApplicationId IS NULL OR @ApplicationId='00000000-0000-0000-0000-000000000000'
        THROW 51302,'SPEC013: los IDs de la pareja son obligatorios.',1;

    IF @Action NOT IN('STATUS','SAVE') THROW 51302,'SPEC013: acción inválida.',1;

    -- Status and Save must agree that both selected IDs refer to currently eligible catalog rows.
    IF NOT EXISTS(SELECT 1 FROM security.GeneralCompanies WHERE Id=@CompanyId AND IsActive=1)
       OR NOT EXISTS(SELECT 1 FROM security.Applications WHERE Id=@ApplicationId AND IsActive=1)
        THROW 51301,'SPEC013: extremos inexistentes o inactivos.',1;

    IF @Action='STATUS'
    BEGIN
        SELECT CASE WHEN ca.GeneralCompanyId IS NULL THEN 'MISSING'
                    WHEN ca.IsActive=1 THEN 'ACTIVE' ELSE 'INACTIVE' END AS State,
               @CompanyId AS CompanyId,@ApplicationId AS ApplicationId
        FROM (VALUES(1)) AS seed(n)
        LEFT JOIN security.CompanyApplications AS ca
          ON ca.GeneralCompanyId=@CompanyId AND ca.ApplicationId=@ApplicationId;
        RETURN;
    END;

    SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @State VARCHAR(24)=NULL;
        SELECT @State=CASE WHEN IsActive=1 THEN 'ALREADY_ACTIVE' ELSE 'INACTIVE' END
        FROM security.CompanyApplications WITH(UPDLOCK,HOLDLOCK)
        WHERE GeneralCompanyId=@CompanyId AND ApplicationId=@ApplicationId;

        IF @State IS NULL
        BEGIN
            INSERT security.CompanyApplications(GeneralCompanyId,ApplicationId,IsActive)
            VALUES(@CompanyId,@ApplicationId,1);
            SET @State='CREATED';
        END;
        COMMIT TRANSACTION;
        SELECT @State AS State,@CompanyId AS CompanyId,@ApplicationId AS ApplicationId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
