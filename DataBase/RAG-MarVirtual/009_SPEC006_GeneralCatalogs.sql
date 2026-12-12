-- Q021: operación aditiva de lectura. No ALTER de operaciones existentes ni grants.
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51950, N'Solo DEV.', 1;
IF OBJECT_ID(N'MARVIRTUAL.Chat_ListEntities') IS NOT NULL THROW 51951, N'Catalog procedure already exists; review without overwrite.', 1;
GO
CREATE PROCEDURE MARVIRTUAL.Chat_ListEntities
    @OperatorUserId UNIQUEIDENTIFIER,
    @OperatorApplicationId UNIQUEIDENTIFIER,
    @EntityType VARCHAR(16)
AS
BEGIN
    -- SPEC006_Q021_GENERAL_CATALOGS_V1
    SET NOCOUNT ON;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId, @OperatorApplicationId;
    IF @EntityType IS NULL OR @EntityType NOT IN ('COMPANY','APPLICATION','SCREEN','ROLE','USER','DEVICE')
        THROW 51610, N'Unsupported catalog entity.', 1;
    CREATE TABLE #Catalog(
        LeftName NVARCHAR(200), LeftCode NVARCHAR(256), RightName NVARCHAR(200), RightCode NVARCHAR(256),
        LeftStatus NVARCHAR(32), RightStatus NVARCHAR(32), Detail NVARCHAR(300), LastSeen DATETIME2(7),
        LeftIdentity NVARCHAR(100), RightIdentity NVARCHAR(100), AppName NVARCHAR(200));
    IF @EntityType='COMPANY'
        INSERT #Catalog(LeftName,LeftCode,LeftStatus,LeftIdentity)
        SELECT Name,Code,N'Activa',CONVERT(NVARCHAR(100),Id) FROM security.GeneralCompanies WHERE IsActive=1;
    IF @EntityType='APPLICATION'
        INSERT #Catalog(LeftName,LeftCode,LeftStatus,LeftIdentity)
        SELECT Name,Code,N'Activa',CONVERT(NVARCHAR(100),Id) FROM security.Applications WHERE IsActive=1;
    IF @EntityType='SCREEN'
        INSERT #Catalog(LeftName,LeftCode,LeftStatus,Detail,LeftIdentity,AppName)
        SELECT COALESCE(NULLIF(s.Title,N''),s.Code),s.Code,N'Activa',s.Route,CONVERT(NVARCHAR(100),s.Id),a.Code
        FROM security.Screens s JOIN security.Applications a ON a.Id=s.ApplicationId
        WHERE s.IsActive=1 AND a.IsActive=1;
    IF @EntityType='ROLE'
        INSERT #Catalog(LeftName,LeftCode,Detail,LeftIdentity,AppName)
        SELECT r.Name,r.Name,r.Description,CONVERT(NVARCHAR(100),r.Id),a.Code
        FROM security.Roles r JOIN security.Applications a ON a.Id=r.ApplicationId WHERE a.IsActive=1;
    IF @EntityType='USER'
        INSERT #Catalog(LeftName,LeftCode,LeftStatus,LeftIdentity)
        SELECT COALESCE(NULLIF(Name,N''),UserName),COALESCE(NULLIF(Email,N''),UserName),N'Activa',CONVERT(NVARCHAR(100),Id)
        FROM security.Users WHERE IsActive=1 AND IsBlocked=0 AND IsDeleted=0;
    IF @EntityType='DEVICE'
        INSERT #Catalog(LeftName,LeftStatus,Detail,LastSeen,LeftIdentity)
        SELECT CONCAT(N'Registro de dispositivo (',COALESCE(dr.Platform,N'plataforma no indicada'),N')'),N'Registro activo',
            CONCAT(N'Versión registrada ',COALESCE(dr.AppVersion,N'no indicada')),dr.LastSeen,CONVERT(NVARCHAR(100),dr.Id)
        FROM security.DeviceRegistrations dr JOIN security.Users u ON u.Id=dr.UserId
        WHERE dr.IsActive=1 AND u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0;
    SELECT LeftName,LeftCode,RightName,RightCode,LeftStatus,RightStatus,Detail,LastSeen,LeftIdentity,RightIdentity,AppName
    FROM #Catalog ORDER BY LeftName,AppName,LeftCode,LeftIdentity;
END;
GO
