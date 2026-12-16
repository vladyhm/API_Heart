SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

IF OBJECT_ID(N'security.Roles',N'U') IS NULL
   OR OBJECT_ID(N'security.Screens',N'U') IS NULL
   OR OBJECT_ID(N'security.Applications',N'U') IS NULL
   OR OBJECT_ID(N'security.RoleScreens',N'U') IS NULL
    THROW 51400,'SPEC014: falta el esquema de catálogos requerido; no se crea un catálogo sustituto.',1;
IF COL_LENGTH(N'security.Roles',N'Id') IS NULL
   OR COL_LENGTH(N'security.Roles',N'ApplicationId') IS NULL
   OR COL_LENGTH(N'security.Roles',N'Name') IS NULL
   OR COL_LENGTH(N'security.Screens',N'Id') IS NULL
   OR COL_LENGTH(N'security.Screens',N'ApplicationId') IS NULL
   OR COL_LENGTH(N'security.Screens',N'IsActive') IS NULL
   OR COL_LENGTH(N'security.Applications',N'Id') IS NULL
   OR COL_LENGTH(N'security.Applications',N'IsActive') IS NULL
   OR COL_LENGTH(N'security.RoleScreens',N'RoleId') IS NULL
   OR COL_LENGTH(N'security.RoleScreens',N'ScreenId') IS NULL
   OR COL_LENGTH(N'security.RoleScreens',N'GrantedAt') IS NULL
    THROW 51400,'SPEC014: los objetos DEV no cumplen el contrato inspeccionado.',1;
IF OBJECT_ID(N'MARVIRTUAL.RoleScreenLink_v1') IS NOT NULL
   AND OBJECT_ID(N'MARVIRTUAL.RoleScreenLink_v1',N'P') IS NULL
    THROW 51400,'SPEC014: el nombre del procedimiento existe con un tipo incompatible.',1;
GO

CREATE OR ALTER PROCEDURE MARVIRTUAL.RoleScreenLink_v1
    @Action VARCHAR(24),
    @Query NVARCHAR(200)=NULL,
    @RoleId INT=NULL,
    @ScreenId INT=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF @Action IN('SEARCH_ROLES','SEARCH_SCREENS')
    BEGIN
        IF @Action='SEARCH_ROLES'
        BEGIN
            IF (@Query IS NULL OR LEN(LTRIM(RTRIM(@Query)))=0) AND @RoleId IS NULL
                OR @Query IS NOT NULL AND (LEN(LTRIM(RTRIM(@Query)))=0 OR LEN(@Query)>200)
                OR @RoleId IS NOT NULL AND @RoleId<=0
                THROW 51302,'SPEC014: búsqueda de rol inválida.',1;
            IF @ScreenId IS NOT NULL AND NOT EXISTS
            (
                SELECT 1 FROM security.Screens s
                JOIN security.Applications a ON a.Id=s.ApplicationId AND a.IsActive=1
                WHERE s.Id=@ScreenId AND s.IsActive=1
            ) THROW 51301,'SPEC014: pantalla inexistente o no elegible.',1;

            SELECT TOP(50) r.Id AS RoleId,r.Name,r.Description,a.Id AS ApplicationId,a.Name AS ApplicationName,a.Code AS ApplicationCode
            FROM security.Roles r
            JOIN security.Applications a ON a.Id=r.ApplicationId AND a.IsActive=1
            WHERE (@ScreenId IS NULL OR r.ApplicationId=(SELECT s.ApplicationId FROM security.Screens s WHERE s.Id=@ScreenId AND s.IsActive=1))
              AND (@RoleId IS NULL OR r.Id=@RoleId)
              AND (@RoleId IS NOT NULL OR CHARINDEX(LTRIM(RTRIM(@Query)),r.Name)>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),a.Code)>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),a.Name)>0
                   OR CHARINDEX(LTRIM(RTRIM(@Query)),CONCAT(r.Name,N'-',a.Name))>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),CONCAT(r.Name,N'-',a.Code))>0
                   OR CHARINDEX(LTRIM(RTRIM(@Query)),CONCAT(r.Name,N' · ',a.Name,N' (',a.Code,N')'))>0
                   OR NOT EXISTS (SELECT 1 FROM STRING_SPLIT(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(@Query)),N'-',N' '),N'(',N' '),N')',N' '),N'·',N' '),N',',N' '),N' ') q
                       WHERE NULLIF(LTRIM(RTRIM(q.value)),N'') IS NOT NULL AND CHARINDEX(LTRIM(RTRIM(q.value)),CONCAT(r.Name,N' ',a.Name,N' ',a.Code))=0))
            ORDER BY a.Name,r.Name,r.Id;
            RETURN;
        END;

        IF (@Query IS NULL OR LEN(LTRIM(RTRIM(@Query)))=0) AND @ScreenId IS NULL
            OR @Query IS NOT NULL AND (LEN(LTRIM(RTRIM(@Query)))=0 OR LEN(@Query)>200)
            OR @ScreenId IS NOT NULL AND @ScreenId<=0
            THROW 51302,'SPEC014: búsqueda de pantalla inválida.',1;
        IF @RoleId IS NOT NULL AND NOT EXISTS
        (
            SELECT 1 FROM security.Roles r
            JOIN security.Applications a ON a.Id=r.ApplicationId AND a.IsActive=1
            WHERE r.Id=@RoleId
        ) THROW 51301,'SPEC014: rol inexistente o no elegible.',1;

        SELECT TOP(50) s.Id AS ScreenId,s.Code,s.Title,s.Route,a.Id AS ApplicationId,a.Name AS ApplicationName,a.Code AS ApplicationCode
        FROM security.Screens s
        JOIN security.Applications a ON a.Id=s.ApplicationId AND a.IsActive=1
        WHERE s.IsActive=1
          AND (@ScreenId IS NULL OR s.Id=@ScreenId)
          AND (@RoleId IS NULL OR s.ApplicationId=(SELECT r.ApplicationId FROM security.Roles r WHERE r.Id=@RoleId))
          AND (@ScreenId IS NOT NULL OR CHARINDEX(LTRIM(RTRIM(@Query)),s.Code)>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),COALESCE(s.Title,N''))>0
               OR CHARINDEX(LTRIM(RTRIM(@Query)),s.Route)>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),a.Code)>0 OR CHARINDEX(LTRIM(RTRIM(@Query)),a.Name)>0
               OR CHARINDEX(LTRIM(RTRIM(@Query)),CONCAT(COALESCE(NULLIF(s.Title,N''),s.Code),N' (',s.Code,N') · ',a.Name,N' (',a.Code,N')'))>0
               OR CHARINDEX(LTRIM(RTRIM(@Query)),CONCAT(COALESCE(NULLIF(s.Title,N''),s.Code),N' · ',a.Name))>0
               OR NOT EXISTS (SELECT 1 FROM STRING_SPLIT(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(@Query)),N'-',N' '),N'(',N' '),N')',N' '),N'·',N' '),N',',N' '),N' ') q
                   WHERE NULLIF(LTRIM(RTRIM(q.value)),N'') IS NOT NULL AND CHARINDEX(LTRIM(RTRIM(q.value)),CONCAT(s.Code,N' ',COALESCE(s.Title,N''),N' ',s.Route,N' ',a.Name,N' ',a.Code))=0))
        ORDER BY a.Name,COALESCE(s.Title,s.Code),s.Code,s.Id;
        RETURN;
    END;

    IF @Query IS NOT NULL OR @RoleId IS NULL OR @RoleId<=0 OR @ScreenId IS NULL OR @ScreenId<=0
       OR @Action NOT IN('STATUS','SAVE')
        THROW 51302,'SPEC014: los IDs de la pareja son obligatorios o la acción es inválida.',1;

    IF @Action='STATUS'
    BEGIN
        DECLARE @StatusApplicationId UNIQUEIDENTIFIER;
        SELECT @StatusApplicationId=r.ApplicationId
        FROM security.Roles r
        JOIN security.Applications a ON a.Id=r.ApplicationId AND a.IsActive=1
        JOIN security.Screens s ON s.ApplicationId=r.ApplicationId AND s.Id=@ScreenId AND s.IsActive=1
        WHERE r.Id=@RoleId;
        IF @StatusApplicationId IS NULL THROW 51301,'SPEC014: rol y pantalla no son elegibles en la misma aplicación.',1;

        SELECT CASE WHEN EXISTS(SELECT 1 FROM security.RoleScreens rs WHERE rs.RoleId=@RoleId AND rs.ScreenId=@ScreenId)
                    THEN 'LINKED' ELSE 'MISSING' END AS State,
               @RoleId AS RoleId,@ScreenId AS ScreenId,@StatusApplicationId AS ApplicationId;
        RETURN;
    END;

    SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @ApplicationId UNIQUEIDENTIFIER;
        SELECT @ApplicationId=r.ApplicationId
        FROM security.Roles r WITH(HOLDLOCK)
        JOIN security.Applications a WITH(HOLDLOCK) ON a.Id=r.ApplicationId AND a.IsActive=1
        JOIN security.Screens s WITH(HOLDLOCK) ON s.ApplicationId=r.ApplicationId AND s.Id=@ScreenId AND s.IsActive=1
        WHERE r.Id=@RoleId;
        IF @ApplicationId IS NULL THROW 51301,'SPEC014: rol y pantalla no son elegibles en la misma aplicación.',1;

        DECLARE @State VARCHAR(24)=NULL;
        SELECT @State='ALREADY_LINKED'
        FROM security.RoleScreens WITH(UPDLOCK,HOLDLOCK)
        WHERE RoleId=@RoleId AND ScreenId=@ScreenId;

        IF @State IS NULL
        BEGIN
            INSERT security.RoleScreens(RoleId,ScreenId,GrantedAt)
            VALUES(@RoleId,@ScreenId,SYSUTCDATETIME());
            SET @State='CREATED';
        END;
        COMMIT TRANSACTION;
        SELECT @State AS State,@RoleId AS RoleId,@ScreenId AS ScreenId,@ApplicationId AS ApplicationId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
