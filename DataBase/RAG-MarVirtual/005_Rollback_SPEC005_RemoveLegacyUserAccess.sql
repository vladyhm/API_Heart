SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev'
BEGIN
    ;THROW 51931, 'SPEC005 rollback: ejecutar sólo en MarVirtualDb_Dev.', 1;
END;
GO
IF OBJECT_ID(N'MARVIRTUAL.Chat_QueryUserAccess', N'P') IS NULL
BEGIN
    EXEC(N'
CREATE PROCEDURE MARVIRTUAL.Chat_QueryUserAccess
    @OperatorUserId UNIQUEIDENTIFIER,
    @OperatorApplicationId UNIQUEIDENTIFIER,
    @Intent VARCHAR(32),
    @ApplicationCode NVARCHAR(50),
    @SubjectQuery NVARCHAR(100)=NULL,
    @ScreenQuery NVARCHAR(100)=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;

    IF @Intent NOT IN (''listar_pantallas'',''diagnosticar_acceso'')
        THROW 51602, ''Unsupported chat intent.'', 1;
    IF NULLIF(LTRIM(RTRIM(@ApplicationCode)),N'''') IS NULL
        THROW 51603, ''Application code is required.'', 1;
    IF LEN(@ApplicationCode)>50 OR LEN(@SubjectQuery)>100 OR LEN(@ScreenQuery)>100
        THROW 51604, ''Chat query exceeds allowed length.'', 1;

    DECLARE @AppId UNIQUEIDENTIFIER,@AppCode NVARCHAR(50);
    SELECT TOP (1) @AppId=Id,@AppCode=Code
    FROM security.Applications WHERE UPPER(Code)=UPPER(LTRIM(RTRIM(@ApplicationCode)));
    IF @AppId IS NULL
    BEGIN
        SELECT CAST(''APPLICATION_NOT_FOUND'' AS VARCHAR(32)) Outcome,LTRIM(RTRIM(@ApplicationCode)) ApplicationCode,0 MatchCount,
               CAST(NULL AS VARCHAR(32)) AccessReason,CAST(NULL AS NVARCHAR(80)) ScreenCode,
               CAST(NULL AS NVARCHAR(120)) ScreenTitle,CAST(NULL AS NVARCHAR(200)) ScreenRoute,CAST(NULL AS BIT) ScreenIsActive;
        RETURN;
    END;

    DECLARE @Subject NVARCHAR(100)=NULLIF(LTRIM(RTRIM(@SubjectQuery)),N''''),@Pattern NVARCHAR(210)=NULL;
    IF @Subject IS NOT NULL SET @Pattern=N''%'' + REPLACE(REPLACE(REPLACE(REPLACE(@Subject,N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['') + N''%'';

    CREATE TABLE #Candidates
    (
        UserId UNIQUEIDENTIFIER PRIMARY KEY, Name NVARCHAR(200) NULL, UserName NVARCHAR(100) NOT NULL,
        IsActive BIT NOT NULL, IsBlocked BIT NOT NULL, IsDeleted BIT NOT NULL, EmailActivated BIT NOT NULL,
        SalesActivationStatus BIT NULL, IsApplicationMember BIT NOT NULL, IsMembershipActive BIT NOT NULL
    );
    INSERT INTO #Candidates
    SELECT u.Id,u.Name,u.UserName,u.IsActive,u.IsBlocked,u.IsDeleted,u.EmailActivated,u.SalesActivationStatus,
           CAST(CASE WHEN au.UserId IS NULL THEN 0 ELSE 1 END AS BIT),
           CAST(CASE WHEN au.IsActive=1 THEN 1 ELSE 0 END AS BIT)
    FROM security.Users u
    LEFT JOIN security.ApplicationUsers au ON au.UserId=u.Id AND au.ApplicationId=@AppId
    WHERE (@Subject IS NULL AND au.UserId IS NOT NULL)
       OR (@Subject IS NOT NULL AND (u.Name LIKE @Pattern ESCAPE N''~'' OR u.UserName LIKE @Pattern ESCAPE N''~'' OR u.Email LIKE @Pattern ESCAPE N''~''));

    DECLARE @Count INT=(SELECT COUNT(*) FROM #Candidates);
    DECLARE @Outcome VARCHAR(32)=CASE
        WHEN @Intent=''diagnosticar_acceso'' AND @Subject IS NULL THEN ''CLARIFY_USER''
        WHEN @Count=0 THEN ''NO_MATCH''
        WHEN @Subject IS NOT NULL AND @Count>1 THEN ''MULTIPLE_USERS''
        ELSE ''OK'' END;

    DECLARE @ScreenId INT=NULL,@ScreenCount INT=0,@ScreenCode NVARCHAR(80)=NULL,
            @ScreenTitle NVARCHAR(120)=NULL,@ScreenRoute NVARCHAR(200)=NULL,@ScreenActive BIT=NULL;
    IF @Outcome=''OK'' AND @Intent=''diagnosticar_acceso''
    BEGIN
        IF NULLIF(LTRIM(RTRIM(@ScreenQuery)),N'''') IS NULL SET @Outcome=''CLARIFY_SCREEN'';
        ELSE
        BEGIN
            DECLARE @ScreenPattern NVARCHAR(210)=N''%'' + REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(@ScreenQuery)),N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['') + N''%'';
            SELECT @ScreenCount=COUNT(*) FROM security.Screens s
            WHERE s.ApplicationId=@AppId AND (s.Code LIKE @ScreenPattern ESCAPE N''~''
                OR COALESCE(s.Title,N'''') LIKE @ScreenPattern ESCAPE N''~'' OR s.Route LIKE @ScreenPattern ESCAPE N''~'');
            IF @ScreenCount=0 SET @Outcome=''SCREEN_NOT_FOUND'';
            ELSE IF @ScreenCount>1 SET @Outcome=''MULTIPLE_SCREENS'';
            ELSE SELECT TOP (1) @ScreenId=Id,@ScreenCode=Code,@ScreenTitle=Title,@ScreenRoute=Route,@ScreenActive=IsActive
                 FROM security.Screens WHERE ApplicationId=@AppId
                 AND (Code LIKE @ScreenPattern ESCAPE N''~'' OR COALESCE(Title,N'''') LIKE @ScreenPattern ESCAPE N''~'' OR Route LIKE @ScreenPattern ESCAPE N''~'');
        END;
    END;

    DECLARE @Reason VARCHAR(32)=NULL;
    IF @Outcome=''OK'' AND @Intent=''diagnosticar_acceso''
    BEGIN
        DECLARE @TargetUser UNIQUEIDENTIFIER=(SELECT TOP (1) UserId FROM #Candidates);
        DECLARE @Granted BIT=CASE WHEN EXISTS
        (
            SELECT 1 FROM security.UserRoles ur JOIN security.RoleScreens rs ON rs.RoleId=ur.RoleId
            WHERE ur.UserId=@TargetUser AND ur.ApplicationId=@AppId AND rs.ScreenId=@ScreenId
        ) THEN 1 ELSE 0 END;
        SELECT @Reason=CASE
            WHEN IsDeleted=1 THEN ''USER_DELETED'' WHEN IsBlocked=1 THEN ''USER_BLOCKED''
            WHEN IsActive=0 THEN ''USER_INACTIVE'' WHEN EmailActivated=0 THEN ''EMAIL_NOT_ACTIVATED''
            WHEN SalesActivationStatus IS NULL THEN ''SALES_ACTIVATION_PENDING''
            WHEN SalesActivationStatus=0 THEN ''SALES_NOT_ACTIVATED''
            WHEN IsApplicationMember=0 THEN ''NO_APPLICATION_MEMBERSHIP''
            WHEN IsMembershipActive=0 THEN ''APPLICATION_MEMBERSHIP_INACTIVE''
            WHEN @ScreenActive=0 THEN ''SCREEN_INACTIVE''
            WHEN @Granted=0 THEN ''ROLE_NOT_GRANTED'' ELSE ''HAS_ACCESS'' END
        FROM #Candidates WHERE UserId=@TargetUser;
    END;

    SELECT @Outcome Outcome,@AppCode ApplicationCode,@Count MatchCount,@Reason AccessReason,
           @ScreenCode ScreenCode,@ScreenTitle ScreenTitle,@ScreenRoute ScreenRoute,@ScreenActive ScreenIsActive;

    IF @Outcome=''MULTIPLE_USERS''
    BEGIN
        SELECT COALESCE(NULLIF(Name,N''''),UserName) Name,UserName FROM #Candidates ORDER BY Name,UserName;
        RETURN;
    END;
    IF @Outcome=''MULTIPLE_SCREENS''
    BEGIN
        DECLARE @AmbiguousPattern NVARCHAR(210)=N''%'' + REPLACE(REPLACE(REPLACE(REPLACE(LTRIM(RTRIM(@ScreenQuery)),N''~'',N''~~''),N''%'',N''~%''),N''_'',N''~_''),N''['',N''~['') + N''%'';
        SELECT Code ScreenCode,Title ScreenTitle,Route ScreenRoute FROM security.Screens
        WHERE ApplicationId=@AppId AND (Code LIKE @AmbiguousPattern ESCAPE N''~''
            OR COALESCE(Title,N'''') LIKE @AmbiguousPattern ESCAPE N''~'' OR Route LIKE @AmbiguousPattern ESCAPE N''~'')
        ORDER BY SortOrder,Code;
        RETURN;
    END;
    IF @Outcome<>''OK'' RETURN;

    IF @Intent=''listar_pantallas''
    BEGIN
        SELECT c.UserId,c.Name,c.UserName,c.IsActive,c.IsBlocked,c.IsDeleted,c.EmailActivated,c.SalesActivationStatus,
               c.IsApplicationMember,c.IsMembershipActive,r.Name RoleName,s.Code ScreenCode,s.Title ScreenTitle,s.Route ScreenRoute,
               s.IsActive ScreenIsActive,CAST(CASE WHEN rs.ScreenId IS NULL THEN 0 ELSE 1 END AS BIT) HasRoleGrant,
               CAST(CASE WHEN rs.ScreenId IS NOT NULL AND s.IsActive=1 AND c.IsActive=1 AND c.IsBlocked=0 AND c.IsDeleted=0
                         AND c.EmailActivated=1 AND c.SalesActivationStatus=1 AND c.IsApplicationMember=1 AND c.IsMembershipActive=1
                    THEN 1 ELSE 0 END AS BIT) HasEffectiveAccess,
               CAST(NULL AS VARCHAR(32)) AccessReason
        FROM #Candidates c
        LEFT JOIN security.UserRoles ur ON ur.UserId=c.UserId AND ur.ApplicationId=@AppId
        LEFT JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=@AppId
        LEFT JOIN security.RoleScreens rs ON rs.RoleId=r.Id
        LEFT JOIN security.Screens s ON s.Id=rs.ScreenId AND s.ApplicationId=@AppId
        ORDER BY COALESCE(NULLIF(c.Name,N''''),c.UserName),c.UserName,r.Name,s.SortOrder,s.Code;
        RETURN;
    END;

    SELECT c.UserId,c.Name,c.UserName,c.IsActive,c.IsBlocked,c.IsDeleted,c.EmailActivated,c.SalesActivationStatus,
           c.IsApplicationMember,c.IsMembershipActive,r.Name RoleName,@ScreenCode ScreenCode,@ScreenTitle ScreenTitle,
           @ScreenRoute ScreenRoute,@ScreenActive ScreenIsActive,
           CAST(CASE WHEN EXISTS
             (SELECT 1 FROM security.UserRoles ur JOIN security.RoleScreens rs ON rs.RoleId=ur.RoleId
              WHERE ur.UserId=c.UserId AND ur.ApplicationId=@AppId AND rs.ScreenId=@ScreenId) THEN 1 ELSE 0 END AS BIT) HasRoleGrant,
           CAST(CASE WHEN @Reason=''HAS_ACCESS'' THEN 1 ELSE 0 END AS BIT) HasEffectiveAccess,
           @Reason AccessReason
    FROM #Candidates c
    LEFT JOIN security.UserRoles ur ON ur.UserId=c.UserId AND ur.ApplicationId=@AppId
    LEFT JOIN security.Roles r ON r.Id=ur.RoleId AND r.ApplicationId=@AppId
    WHERE c.UserId=(SELECT TOP (1) UserId FROM #Candidates)
    ORDER BY r.Name;
END;
    ');
END;
GO
