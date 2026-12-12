SET XACT_ABORT ON; IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51940, N'Solo DEV.', 1;
BEGIN TRY BEGIN TRANSACTION;
IF COL_LENGTH(N'MARVIRTUAL.ChatMessages',N'PresentationJson') IS NULL ALTER TABLE MARVIRTUAL.ChatMessages ADD PresentationJson NVARCHAR(MAX) NULL;
EXEC sys.sp_executesql N'ALTER PROCEDURE MARVIRTUAL.Chat_ExploreAccess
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
 IF @RelationCode IS NULL OR @RelationCode NOT IN (''COMPANY_APPLICATION'',''APPLICATION_SCREEN'',''SCREEN_ROLE'',''ROLE_USER'',''APPLICATION_USER'',''USER_DEVICE'',''USER_VISIBLE_SCREENS'') THROW 51602,''Unsupported explorer relation.'',1;
 IF @DirectionCode IS NULL OR @DirectionCode NOT IN (''LEFT_TO_RIGHT'',''RIGHT_TO_LEFT'') THROW 51603,''Unsupported explorer direction.'',1;
 IF LEN(@SubjectQuery)>100 OR LEN(@CompanyQuery)>100 OR LEN(@ApplicationQuery)>100 THROW 51604,''Explorer filter exceeds allowed length.'',1;
 DECLARE @q NVARCHAR(100)=NULLIF(LTRIM(RTRIM(@SubjectQuery)),N''''), @c NVARCHAR(100)=NULLIF(LTRIM(RTRIM(@CompanyQuery)),N''''), @a NVARCHAR(100)=NULLIF(LTRIM(RTRIM(@ApplicationQuery)),N'''');
 DECLARE @p NVARCHAR(205)=CASE WHEN @q IS NULL THEN NULL ELSE N''%''+REPLACE(REPLACE(REPLACE(@q,N''['',N''[[]''),N''%'',N''[%]''),N''_'',N''[_]'')+N''%'' END;
 DECLARE @cp NVARCHAR(205)=CASE WHEN @c IS NULL THEN NULL ELSE N''%''+REPLACE(REPLACE(REPLACE(@c,N''['',N''[[]''),N''%'',N''[%]''),N''_'',N''[_]'')+N''%'' END;
 CREATE TABLE #R(LeftName NVARCHAR(200),LeftCode NVARCHAR(100),RightName NVARCHAR(200),RightCode NVARCHAR(100),LeftStatus NVARCHAR(32),RightStatus NVARCHAR(32),Detail NVARCHAR(300),LastSeen DATETIME2(7) NULL, LeftIdentity NVARCHAR(100), RightIdentity NVARCHAR(100), AppName NVARCHAR(200));
 IF @RelationCode=''COMPANY_APPLICATION''
  INSERT #R SELECT gc.Name,gc.Code,a.Name,a.Code,IIF(gc.IsActive=1,N''Activa'',N''Inactiva''),IIF(a.IsActive=1,N''Activa'',N''Inactiva''),NULL,NULL,gc.Id,a.Id,NULL FROM security.CompanyApplications ca JOIN security.GeneralCompanies gc ON gc.Id=ca.GeneralCompanyId JOIN security.Applications a ON a.Id=ca.ApplicationId WHERE ca.IsActive=1 AND gc.IsActive=1 AND a.IsActive=1 AND (@cp IS NULL OR gc.Name LIKE @cp OR gc.Code LIKE @cp) AND (@a IS NULL OR a.Name=@a OR a.Code=@a);
 IF @RelationCode=''APPLICATION_SCREEN''
  INSERT #R SELECT a.Name,a.Code,COALESCE(s.Title,s.Code),s.Code,IIF(a.IsActive=1,N''Activa'',N''Inactiva''),IIF(s.IsActive=1,N''Activa'',N''Inactiva''),s.Route,NULL,a.Id,s.Id,NULL FROM security.Applications a JOIN security.Screens s ON s.ApplicationId=a.Id WHERE a.IsActive=1 AND s.IsActive=1 AND (@a IS NULL OR a.Name=@a OR a.Code=@a) AND (@p IS NULL OR s.Code LIKE @p OR s.Title LIKE @p OR s.Route LIKE @p);
 IF @RelationCode=''SCREEN_ROLE''
  INSERT #R SELECT COALESCE(s.Title,s.Code),s.Code,r.Name,CONVERT(NVARCHAR(100),r.Id),N''Activa'',CAST(NULL AS NVARCHAR(32)),a.Code,NULL,s.Id,r.Id,a.Name FROM security.Screens s JOIN security.RoleScreens rs ON rs.ScreenId=s.Id JOIN security.Roles r ON r.Id=rs.RoleId AND r.ApplicationId=s.ApplicationId JOIN security.Applications a ON a.Id=s.ApplicationId WHERE s.IsActive=1 AND a.IsActive=1 AND (@a IS NULL OR a.Code=@a OR a.Name=@a) AND (@p IS NULL OR s.Code LIKE @p OR s.Title LIKE @p OR r.Name LIKE @p);
 IF @RelationCode=''ROLE_USER''
  INSERT #R SELECT r.Name,CONVERT(NVARCHAR(100),r.Id),COALESCE(NULLIF(u.Name,N''''),u.UserName),u.UserName,CAST(NULL AS NVARCHAR(32)),N''Activa'',a.Code,NULL,r.Id,u.Id,a.Name FROM security.UserRoles ur JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=ur.ApplicationId JOIN security.Users u ON u.Id=ur.UserId JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.ApplicationId=ur.ApplicationId AND au.IsActive=1 JOIN security.Applications a ON a.Id=ur.ApplicationId WHERE u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND a.IsActive=1 AND (@a IS NULL OR a.Code=@a OR a.Name=@a) AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p OR r.Name LIKE @p);
 IF @RelationCode=''APPLICATION_USER''
  INSERT #R SELECT a.Name,a.Code,COALESCE(NULLIF(u.Name,N''''),u.UserName),u.UserName,N''Activa'',N''Activa'',NULL,NULL,a.Id,u.Id,NULL FROM security.ApplicationUsers au JOIN security.Applications a ON a.Id=au.ApplicationId JOIN security.Users u ON u.Id=au.UserId WHERE au.IsActive=1 AND a.IsActive=1 AND u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND (@a IS NULL OR a.Code=@a OR a.Name=@a) AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p);
 IF @RelationCode=''USER_VISIBLE_SCREENS''
  INSERT #R SELECT DISTINCT COALESCE(NULLIF(u.Name,N''''),u.UserName),u.UserName,COALESCE(s.Title,s.Code),s.Code,N''Activa'',N''Activa'',CONCAT(N''Aplicación '',a.Code),NULL,u.Id,s.Id,a.Name FROM security.Users u JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.IsActive=1 JOIN security.Applications a ON a.Id=au.ApplicationId AND a.IsActive=1 JOIN security.UserRoles ur ON ur.UserId=u.Id AND ur.ApplicationId=a.Id JOIN security.RoleScreens rs ON rs.RoleId=ur.RoleId JOIN security.Screens s ON s.Id=rs.ScreenId AND s.ApplicationId=a.Id AND s.IsActive=1 WHERE u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND u.EmailActivated=1 AND u.SalesActivationStatus=1 AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p) AND (@a IS NULL OR a.Code=@a OR a.Name=@a);
 IF @RelationCode=''USER_DEVICE''
  INSERT #R SELECT COALESCE(NULLIF(u.Name,N''''),u.UserName),u.UserName,CONCAT(N''Registro de dispositivo ('',COALESCE(dr.Platform,N''plataforma no indicada''),N'')''),NULL,N''Activa'',N''Registro activo'',CONCAT(N''Versión registrada '',COALESCE(dr.AppVersion,N''no indicada'')),dr.LastSeen,u.Id,dr.Id,NULL FROM security.DeviceRegistrations dr JOIN security.Users u ON u.Id=dr.UserId WHERE dr.IsActive=1 AND u.IsActive=1 AND u.IsBlocked=0 AND u.IsDeleted=0 AND (@p IS NULL OR u.Name LIKE @p OR u.UserName LIKE @p OR u.Email LIKE @p OR dr.AppVersion LIKE @p);
 IF @IncludePresentation=1 BEGIN
 IF @DirectionCode=''LEFT_TO_RIGHT'' SELECT LeftName,LeftCode,RightName,RightCode,LeftStatus,RightStatus,Detail,LastSeen,LeftIdentity,RightIdentity,AppName FROM #R ORDER BY LeftName,RightName;
 ELSE SELECT RightName AS LeftName,RightCode AS LeftCode,LeftName AS RightName,LeftCode AS RightCode,RightStatus AS LeftStatus,LeftStatus AS RightStatus,Detail,LastSeen,RightIdentity AS LeftIdentity,LeftIdentity AS RightIdentity,AppName FROM #R ORDER BY RightName,LeftName;
 RETURN; END;
 IF @DirectionCode=''LEFT_TO_RIGHT'' SELECT LeftName,LeftCode,RightName,RightCode,LeftStatus,RightStatus,Detail,LastSeen FROM #R ORDER BY LeftName,RightName;
 ELSE SELECT RightName AS LeftName,RightCode AS LeftCode,LeftName AS RightName,LeftCode AS RightCode,RightStatus AS LeftStatus,LeftStatus AS RightStatus,Detail,LastSeen FROM #R ORDER BY RightName,LeftName;
END;';
EXEC sys.sp_executesql N'ALTER PROCEDURE MARVIRTUAL.Chat_GetConversation
    @OperatorUserId UNIQUEIDENTIFIER,@OperatorApplicationId UNIQUEIDENTIFIER,@ConversationId UNIQUEIDENTIFIER,@IncludePresentation BIT=0
AS
BEGIN
    SET NOCOUNT ON;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;
    SELECT ConversationId,Title,UpdatedAt FROM MARVIRTUAL.ChatConversations
    WHERE ConversationId=@ConversationId AND OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId;
    IF @IncludePresentation=1
    SELECT m.Role,m.Content,m.Intent,m.CreatedAt,m.PresentationJson FROM MARVIRTUAL.ChatMessages m
    JOIN MARVIRTUAL.ChatConversations c ON c.ConversationId=m.ConversationId
    WHERE c.ConversationId=@ConversationId AND c.OwnerUserId=@OperatorUserId AND c.OwnerApplicationId=@OperatorApplicationId
    ORDER BY m.Sequence;
    ELSE
    SELECT m.Role,m.Content,m.Intent,m.CreatedAt FROM MARVIRTUAL.ChatMessages m
    JOIN MARVIRTUAL.ChatConversations c ON c.ConversationId=m.ConversationId
    WHERE c.ConversationId=@ConversationId AND c.OwnerUserId=@OperatorUserId AND c.OwnerApplicationId=@OperatorApplicationId
    ORDER BY m.Sequence;
END;';
EXEC sys.sp_executesql N'ALTER PROCEDURE MARVIRTUAL.Chat_SaveConversationTurn
    @OperatorUserId UNIQUEIDENTIFIER,@OperatorApplicationId UNIQUEIDENTIFIER,@ConversationId UNIQUEIDENTIFIER=NULL,
    @Question NVARCHAR(2000),@Answer NVARCHAR(MAX),@Intent VARCHAR(32)=NULL,@PresentationJson NVARCHAR(MAX)=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;
    IF NULLIF(LTRIM(RTRIM(@Question)),N'''') IS NULL OR LEN(@Question)>2000 OR @Answer IS NULL
        THROW 51605,''Invalid chat turn.'',1;

    BEGIN TRANSACTION;
    DECLARE @LockResult INT,@LockResource NVARCHAR(255)=N''FaroChatConversation:''+CONVERT(NVARCHAR(36),@OperatorUserId);
    EXEC @LockResult=sys.sp_getapplock @Resource=@LockResource,@LockMode=''Exclusive'',@LockOwner=''Transaction'',@LockTimeout=5000;
    IF @LockResult<0 THROW 51607,''Could not lock Faro chat history.'',1;

    IF @ConversationId IS NULL
    BEGIN
        DECLARE @NewConversation TABLE(ConversationId UNIQUEIDENTIFIER);
        INSERT INTO MARVIRTUAL.ChatConversations(OwnerUserId,OwnerApplicationId,Title)
        OUTPUT inserted.ConversationId INTO @NewConversation
        VALUES(@OperatorUserId,@OperatorApplicationId,LEFT(LTRIM(RTRIM(@Question)),120));
        SELECT @ConversationId=ConversationId FROM @NewConversation;
    END
    ELSE IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.ChatConversations
                       WHERE ConversationId=@ConversationId AND OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId)
        THROW 51608,''Chat conversation is unavailable.'',1;

    DECLARE @Sequence INT=ISNULL((SELECT MAX(Sequence) FROM MARVIRTUAL.ChatMessages WITH(UPDLOCK,HOLDLOCK)
                                  WHERE ConversationId=@ConversationId),0)+1;
    INSERT INTO MARVIRTUAL.ChatMessages(ConversationId,Sequence,Role,Content,Intent,PresentationJson)
    VALUES(@ConversationId,@Sequence,''user'',@Question,NULL,NULL),(@ConversationId,@Sequence+1,''assistant'',@Answer,@Intent,@PresentationJson);
    UPDATE MARVIRTUAL.ChatConversations SET UpdatedAt=SYSUTCDATETIME()
    WHERE ConversationId=@ConversationId AND OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId;

    ;WITH Ranked AS
    (
        SELECT ConversationId,ROW_NUMBER() OVER(ORDER BY UpdatedAt DESC,ConversationId DESC) RowNumber
        FROM MARVIRTUAL.ChatConversations WHERE OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId
    )
    DELETE c FROM MARVIRTUAL.ChatConversations c JOIN Ranked r ON r.ConversationId=c.ConversationId WHERE r.RowNumber>3;

    COMMIT TRANSACTION;
    SELECT @ConversationId ConversationId;
END;';
COMMIT; END TRY BEGIN CATCH IF XACT_STATE() <> 0 ROLLBACK; THROW; END CATCH;