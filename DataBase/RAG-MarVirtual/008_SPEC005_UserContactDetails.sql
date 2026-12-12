-- SPEC005: añade consultas explícitas de Email/Phone de usuario. Solo DEV.
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51940, N'Solo DEV.', 1;
GO
IF OBJECT_ID(N'MARVIRTUAL.Chat_ExploreAccess',N'P') IS NULL THROW 51941, N'Ejecuta primero los scripts base de SPEC005.', 1;
GO
ALTER PROCEDURE MARVIRTUAL.Chat_ExploreAccess
 @OperatorUserId UNIQUEIDENTIFIER,
 @OperatorApplicationId UNIQUEIDENTIFIER,
 @RelationCode VARCHAR(32),
 @DirectionCode VARCHAR(32),
 @SubjectQuery NVARCHAR(100)=NULL,
 @CompanyQuery NVARCHAR(100)=NULL,
 @ApplicationQuery NVARCHAR(100)=NULL, @IncludePresentation BIT=0
AS
BEGIN
 SET NOCOUNT ON;
 EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;
 IF @RelationCode IS NULL OR @RelationCode NOT IN ('COMPANY_APPLICATION','APPLICATION_SCREEN','SCREEN_ROLE','ROLE_USER','APPLICATION_USER','USER_DEVICE','USER_VISIBLE_SCREENS','ROLE_DESCRIPTION','USER_EMAIL','USER_PHONE') THROW 51602,'Unsupported explorer relation.',1;
 IF @DirectionCode IS NULL OR @DirectionCode NOT IN ('LEFT_TO_RIGHT','RIGHT_TO_LEFT') THROW 51603,'Unsupported explorer direction.',1;
 IF @RelationCode IN ('USER_EMAIL','USER_PHONE') AND @DirectionCode<>'LEFT_TO_RIGHT' THROW 51609,'User contact lookup only supports LEFT_TO_RIGHT.',1;
 IF LEN(@SubjectQuery)>100 OR LEN(@CompanyQuery)>100 OR LEN(@ApplicationQuery)>100 THROW 51604,'Explorer filter exceeds allowed length.',1;
 DECLARE @q NVARCHAR(100)=NULLIF(LTRIM(RTRIM(@SubjectQuery)),N''), @c NVARCHAR(100)=NULLIF(LTRIM(RTRIM(@CompanyQuery)),N''), @a NVARCHAR(100)=NULLIF(LTRIM(RTRIM(@ApplicationQuery)),N'');
 DECLARE @p NVARCHAR(205)=CASE WHEN @q IS NULL THEN NULL ELSE N'%'+REPLACE(REPLACE(REPLACE(@q,N'[',N'[[]'),N'%',N'[%]'),N'_',N'[_]')+N'%' END;
 DECLARE @cp NVARCHAR(205)=CASE WHEN @c IS NULL THEN NULL ELSE N'%'+REPLACE(REPLACE(REPLACE(@c,N'[',N'[[]'),N'%',N'[%]'),N'_',N'[_]')+N'%' END;
 CREATE TABLE #R(LeftName NVARCHAR(200),LeftCode NVARCHAR(100),RightName NVARCHAR(200),RightCode NVARCHAR(100),LeftStatus NVARCHAR(32),RightStatus NVARCHAR(32),Detail NVARCHAR(300),LastSeen DATETIME2(7) NULL, LeftIdentity NVARCHAR(100), RightIdentity NVARCHAR(100), AppName NVARCHAR(200));
 IF @RelationCode='COMPANY_APPLICATION'
  INSERT #R SELECT gc.Name,gc.Code,a.Name,a.Code,IIF(gc.IsActive=1,N'Activa',N'Inactiva'),IIF(a.IsActive=1,N'Activa',N'Inactiva'),NULL,NULL,gc.Id,a.Id,NULL FROM security.CompanyApplications ca JOIN security.GeneralCompanies gc ON gc.Id=ca.GeneralCompanyId JOIN security.Applications a ON a.Id=ca.ApplicationId WHERE ca.IsActive=1 AND gc.IsActive=1 AND a.IsActive=1 AND (@cp IS NULL OR gc.Name LIKE @cp OR gc.Code LIKE @cp) AND (@a IS NULL OR a.Name=@a OR a.Code=@a);
 IF @RelationCode='APPLICATION_SCREEN'
  INSERT #R SELECT a.Name,a.Code,COALESCE(s.Title,s.Code),s.Code,IIF(a.IsActive=1,N'Activa',N'Inactiva'),IIF(s.IsActive=1,N'Activa',N'Inactiva'),s.Route,NULL,a.Id,s.Id,NULL FROM security.Applications a JOIN security.Screens s ON s.ApplicationId=a.Id WHERE a.IsActive=1 AND s.IsActive=1 AND (@a IS NULL OR a.Name=@a OR a.Code=@a) AND (@p IS NULL OR s.Code LIKE @p OR s.Title LIKE @p OR s.Route LIKE @p);
 IF @RelationCode='SCREEN_ROLE'
  INSERT #R SELECT COALESCE(s.Title,s.Code),s.Code,r.Name,CONVERT(NVARCHAR(100),r.Id),N'Activa',CAST(NULL AS NVARCHAR(32)),r.Description,NULL,s.Id,r.Id,a.Name FROM security.Screens s JOIN security.RoleScreens rs ON rs.ScreenId=s.Id JOIN security.Roles r ON r.Id=rs.RoleId AND r.ApplicationId=s.ApplicationId JOIN security.Applications a ON a.Id=s.ApplicationId WHERE s.IsActive=1 AND a.IsActive=1 AND (@a IS NULL OR a.Code=@a OR a.Name=@a) AND (@p IS NULL OR s.Code LIKE @p OR s.Title LIKE @p OR r.Name LIKE @p);
 IF @RelationCode='ROLE_USER'
  INSERT #R SELECT r.Name,CONVERT(NVARCHAR(100),r.Id),COALESCE(NULLIF(u.Name,N''),u.UserName),u.UserName,CAST(NULL AS NVARCHAR(32)),N'Activa',r.Description,NULL,r.Id,u.Id,a.Name FROM security.UserRoles ur JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=ur.ApplicationId JOIN security.Users u ON u.Id=ur.UserId JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.ApplicationId=ur.ApplicationId AND au.IsActive=1 JOIN security.Applications a ON a.Id=ur.ApplicationId WHERE u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND a.IsActive=1 AND (@a IS NULL OR a.Code=@a OR a.Name=@a) AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p OR r.Name LIKE @p);
 IF @RelationCode='USER_EMAIL'
  INSERT #R SELECT COALESCE(NULLIF(u.Name,N''),u.UserName),u.UserName,N'Correo electrónico',N'Email',N'Activa',CAST(NULL AS NVARCHAR(32)),u.Email,NULL,u.Id,CAST(NULL AS NVARCHAR(100)),NULL FROM security.Users u WHERE u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p);
 IF @RelationCode='USER_PHONE'
  INSERT #R SELECT COALESCE(NULLIF(u.Name,N''),u.UserName),u.UserName,N'Teléfono',N'Phone',N'Activa',CAST(NULL AS NVARCHAR(32)),u.Phone,NULL,u.Id,CAST(NULL AS NVARCHAR(100)),NULL FROM security.Users u WHERE u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p); IF @RelationCode='ROLE_DESCRIPTION'
  INSERT #R SELECT r.Name,CONVERT(NVARCHAR(100),r.Id),CAST(NULL AS NVARCHAR(200)),CAST(NULL AS NVARCHAR(100)),CAST(NULL AS NVARCHAR(32)),CAST(NULL AS NVARCHAR(32)),r.Description,NULL,CONVERT(NVARCHAR(100),r.Id),CAST(NULL AS NVARCHAR(100)),a.Name FROM security.Roles r JOIN security.Applications a ON a.Id=r.ApplicationId WHERE a.IsActive=1 AND (@a IS NULL OR a.Code=@a OR a.Name=@a) AND (@p IS NULL OR r.Name LIKE @p OR r.Description LIKE @p);
 IF @RelationCode='APPLICATION_USER'
  INSERT #R SELECT a.Name,a.Code,COALESCE(NULLIF(u.Name,N''),u.UserName),u.UserName,N'Activa',N'Activa',NULL,NULL,a.Id,u.Id,NULL FROM security.ApplicationUsers au JOIN security.Applications a ON a.Id=au.ApplicationId JOIN security.Users u ON u.Id=au.UserId WHERE au.IsActive=1 AND a.IsActive=1 AND u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND (@a IS NULL OR a.Code=@a OR a.Name=@a) AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p);
 IF @RelationCode='USER_VISIBLE_SCREENS'
  INSERT #R SELECT DISTINCT COALESCE(NULLIF(u.Name,N''),u.UserName),u.UserName,COALESCE(s.Title,s.Code),s.Code,N'Activa',N'Activa',CONCAT(N'Aplicación ',a.Code),NULL,u.Id,s.Id,a.Name FROM security.Users u JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.IsActive=1 JOIN security.Applications a ON a.Id=au.ApplicationId AND a.IsActive=1 JOIN security.UserRoles ur ON ur.UserId=u.Id AND ur.ApplicationId=a.Id JOIN security.RoleScreens rs ON rs.RoleId=ur.RoleId JOIN security.Screens s ON s.Id=rs.ScreenId AND s.ApplicationId=a.Id AND s.IsActive=1 WHERE u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND u.EmailActivated=1 AND u.SalesActivationStatus=1 AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p) AND (@a IS NULL OR a.Code=@a OR a.Name=@a);
 IF @RelationCode='USER_DEVICE'
  INSERT #R SELECT COALESCE(NULLIF(u.Name,N''),u.UserName),u.UserName,CONCAT(N'Registro de dispositivo (',COALESCE(dr.Platform,N'plataforma no indicada'),N')'),NULL,N'Activa',N'Registro activo',CONCAT(N'Versión registrada ',COALESCE(dr.AppVersion,N'no indicada')),dr.LastSeen,u.Id,dr.Id,NULL FROM security.DeviceRegistrations dr JOIN security.Users u ON u.Id=dr.UserId WHERE dr.IsActive=1 AND u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p OR dr.AppVersion LIKE @p);
 IF @IncludePresentation=1 BEGIN
 IF @DirectionCode='LEFT_TO_RIGHT' SELECT LeftName,LeftCode,RightName,RightCode,LeftStatus,RightStatus,Detail,LastSeen,LeftIdentity,RightIdentity,AppName FROM #R ORDER BY LeftName,RightName;
 ELSE SELECT RightName AS LeftName,RightCode AS LeftCode,LeftName AS RightName,LeftCode AS RightCode,RightStatus AS LeftStatus,LeftStatus AS RightStatus,Detail,LastSeen,RightIdentity AS LeftIdentity,LeftIdentity AS RightIdentity,AppName FROM #R ORDER BY RightName,LeftName;
 RETURN; END;
 IF @DirectionCode='LEFT_TO_RIGHT' SELECT LeftName,LeftCode,RightName,RightCode,LeftStatus,RightStatus,Detail,LastSeen FROM #R ORDER BY LeftName,RightName;
 ELSE SELECT RightName AS LeftName,RightCode AS LeftCode,LeftName AS RightName,LeftCode AS RightCode,RightStatus AS LeftStatus,LeftStatus AS RightStatus,Detail,LastSeen FROM #R ORDER BY RightName,LeftName;
END;
GO
