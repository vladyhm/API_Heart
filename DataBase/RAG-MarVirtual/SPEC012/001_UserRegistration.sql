SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO
SET NOCOUNT ON
SET XACT_ABORT ON
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51220, 'SPEC012: ejecutar únicamente en MarVirtualDb_Dev.', 1;
IF SCHEMA_ID(N'MARVIRTUAL') IS NULL THROW 51221, 'SPEC012: falta el esquema MARVIRTUAL.', 1;
IF OBJECT_ID(N'MARVIRTUAL.Chat_AssertFaroAdmin',N'P') IS NULL THROW 51222, 'SPEC012: falta la validación administrativa Faro.', 1;
IF OBJECT_ID(N'security.Users',N'U') IS NULL OR OBJECT_ID(N'security.ApplicationUsers',N'U') IS NULL
 OR OBJECT_ID(N'security.UserRoles',N'U') IS NULL OR OBJECT_ID(N'security.RoleScreens',N'U') IS NULL
 OR OBJECT_ID(N'security.Screens',N'U') IS NULL OR OBJECT_ID(N'security.Roles',N'U') IS NULL
 OR OBJECT_ID(N'security.Applications',N'U') IS NULL THROW 51223, 'SPEC012: faltan catálogos requeridos.', 1;
GO

IF OBJECT_ID(N'MARVIRTUAL.UserRegistrationOperations',N'U') IS NULL
BEGIN
    CREATE TABLE MARVIRTUAL.UserRegistrationOperations
    (
        OperationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_UserRegistrationOperations_Id DEFAULT NEWSEQUENTIALID(),
        CreationRequestId UNIQUEIDENTIFIER NOT NULL,
        OperatorUserId UNIQUEIDENTIFIER NOT NULL,
        OperatorApplicationId UNIQUEIDENTIFIER NOT NULL,
        ConversationId UNIQUEIDENTIFIER NOT NULL,
        ViewId UNIQUEIDENTIFIER NOT NULL,
        Revision INT NOT NULL CONSTRAINT DF_UserRegistrationOperations_Revision DEFAULT(1),
        Status VARCHAR(16) NOT NULL CONSTRAINT DF_UserRegistrationOperations_Status DEFAULT('PENDING'),
        CurrentStep VARCHAR(16) NOT NULL CONSTRAINT DF_UserRegistrationOperations_Step DEFAULT('EMAIL'),
        Email NVARCHAR(256) NULL,
        ExistingUser BIT NULL,
        TargetApplicationId UNIQUEIDENTIFIER NULL,
        TargetRoleId INT NULL,
        Name NVARCHAR(150) NULL,
        Phone NVARCHAR(30) NULL,
        ResultUserId UNIQUEIDENTIFIER NULL,
        ExpiresAtUtc DATETIME2(7) NOT NULL,
        CreatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_UserRegistrationOperations_Created DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_UserRegistrationOperations_Updated DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_UserRegistrationOperations PRIMARY KEY CLUSTERED(OperationId),
        CONSTRAINT UQ_UserRegistrationOperations_Request UNIQUE(OperatorUserId,OperatorApplicationId,CreationRequestId),
        CONSTRAINT CK_UserRegistrationOperations_Revision CHECK(Revision>0),
        CONSTRAINT CK_UserRegistrationOperations_Status CHECK(Status IN('PENDING','CANCELLED','COMMITTED','EXPIRED')),
        CONSTRAINT CK_UserRegistrationOperations_Step CHECK(CurrentStep IN('EMAIL','APPLICATION','ROLE','NAME','PHONE','REVIEW','DONE')),
        CONSTRAINT CK_UserRegistrationOperations_Commit CHECK((Status='COMMITTED' AND ResultUserId IS NOT NULL AND CurrentStep='DONE') OR (Status<>'COMMITTED' AND ResultUserId IS NULL))
    );
END;
GO

CREATE OR ALTER PROCEDURE MARVIRTUAL.Chat_UserRegistration
    @Action VARCHAR(16), @OperatorUserId UNIQUEIDENTIFIER, @OperatorApplicationId UNIQUEIDENTIFIER,
    @CreationRequestId UNIQUEIDENTIFIER=NULL, @ConversationId UNIQUEIDENTIFIER=NULL, @ViewId UNIQUEIDENTIFIER=NULL,
    @OperationId UNIQUEIDENTIFIER=NULL, @ExpectedRevision INT=NULL, @Field VARCHAR(16)=NULL,
    @Value NVARCHAR(MAX)=NULL, @TargetApplicationId UNIQUEIDENTIFIER=NULL,
    @PasswordHash VARBINARY(256)=NULL, @PasswordSalt VARBINARY(128)=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51220, 'SPEC012: destino no autorizado.', 1;
    IF @OperatorUserId IS NULL OR @OperatorApplicationId IS NULL THROW 51201, 'INVALID_REQUEST', 1;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;
    DECLARE @Now DATETIME2(7)=SYSUTCDATETIME(), @ClientRevision INT=@ExpectedRevision;

    IF @Action='ROLES'
    BEGIN
        IF @TargetApplicationId IS NULL THROW 51201, 'INVALID_REQUEST', 1;
        IF NOT EXISTS(SELECT 1 FROM security.Applications WITH(UPDLOCK,HOLDLOCK) WHERE Id=@TargetApplicationId AND IsActive=1)
            THROW 51205, 'APPLICATION_NOT_ELIGIBLE', 1;
        SELECT r.Id AS RoleId,r.Name,r.Description,s.Id AS ScreenId,s.Code AS ScreenCode,s.Title AS ScreenTitle,s.Route AS ScreenRoute
        FROM security.Roles r
        JOIN security.RoleScreens rs ON rs.RoleId=r.Id
        JOIN security.Screens s ON s.Id=rs.ScreenId AND s.ApplicationId=@TargetApplicationId AND s.IsActive=1
        WHERE r.ApplicationId=@TargetApplicationId
        ORDER BY r.Name,s.SortOrder,s.Id;
        RETURN;
    END;

    IF @Action='OPEN'
    BEGIN
        IF @CreationRequestId IS NULL OR @CreationRequestId='00000000-0000-0000-0000-000000000000' THROW 51201, 'INVALID_REQUEST', 1;
        BEGIN TRANSACTION;
        UPDATE MARVIRTUAL.UserRegistrationOperations SET Status='EXPIRED',CurrentStep='EMAIL',Email=NULL,ExistingUser=NULL,
            TargetApplicationId=NULL,TargetRoleId=NULL,Name=NULL,Phone=NULL,UpdatedAtUtc=@Now
        WHERE Status='PENDING' AND ExpiresAtUtc<=@Now;
        DELETE MARVIRTUAL.UserRegistrationOperations WHERE Status<>'PENDING' AND ExpiresAtUtc<DATEADD(DAY,-7,@Now);
        SELECT @OperationId=OperationId FROM MARVIRTUAL.UserRegistrationOperations WITH(UPDLOCK,HOLDLOCK)
        WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND CreationRequestId=@CreationRequestId;
        IF @OperationId IS NULL
        BEGIN
            SET @OperationId=NEWID(); SET @ConversationId=NEWID(); SET @ViewId=NEWID();
            INSERT MARVIRTUAL.UserRegistrationOperations(OperationId,CreationRequestId,OperatorUserId,OperatorApplicationId,ConversationId,ViewId,ExpiresAtUtc)
            VALUES(@OperationId,@CreationRequestId,@OperatorUserId,@OperatorApplicationId,@ConversationId,@ViewId,DATEADD(HOUR,1,@Now));
        END;
        COMMIT;
    END
    ELSE IF @Action IN('CAPTURE','VIEW','CANCEL')
    BEGIN
        IF @OperationId IS NULL OR @ConversationId IS NULL OR @ViewId IS NULL THROW 51201, 'INVALID_REQUEST', 1;
        IF @Action='CAPTURE' AND (@ExpectedRevision IS NULL OR @ExpectedRevision<=0) THROW 51201, 'INVALID_REQUEST', 1;
        BEGIN TRANSACTION;
        SELECT @ExpectedRevision=Revision FROM MARVIRTUAL.UserRegistrationOperations WITH(UPDLOCK,HOLDLOCK)
        WHERE OperationId=@OperationId AND ConversationId=@ConversationId AND ViewId=@ViewId
          AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51204, 'NOT_FOUND', 1; END;
        IF EXISTS(SELECT 1 FROM MARVIRTUAL.UserRegistrationOperations WHERE OperationId=@OperationId AND Status='PENDING' AND ExpiresAtUtc<=@Now)
            UPDATE MARVIRTUAL.UserRegistrationOperations SET Status='EXPIRED',CurrentStep='EMAIL',Email=NULL,ExistingUser=NULL,
                TargetApplicationId=NULL,TargetRoleId=NULL,Name=NULL,Phone=NULL,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
        IF @Action='CAPTURE'
        BEGIN
            IF @ClientRevision<>@ExpectedRevision BEGIN ROLLBACK; THROW 51208, 'REVISION_CONFLICT', 1; END;
            IF EXISTS(SELECT 1 FROM MARVIRTUAL.UserRegistrationOperations WHERE OperationId=@OperationId AND Status<>'PENDING')
                BEGIN ROLLBACK; THROW 51209, 'OPERATION_TERMINAL', 1; END;
            IF @Field='EMAIL'
            BEGIN
                DECLARE @Email NVARCHAR(256)=LTRIM(RTRIM(@Value)),@ExistingUserId UNIQUEIDENTIFIER,@ExistingActive BIT,@Blocked BIT,@Deleted BIT;
                IF NULLIF(@Email,N'') IS NULL OR DATALENGTH(@Email)>512 OR @Email LIKE N'% %' OR @Email NOT LIKE N'%_@_%._%'
                    BEGIN ROLLBACK; THROW 51201, 'INVALID_EMAIL', 1; END;
                SELECT @ExistingUserId=Id,@ExistingActive=IsActive,@Blocked=IsBlocked,@Deleted=IsDeleted
                FROM security.Users WITH(UPDLOCK,HOLDLOCK) WHERE Email=@Email;
                IF @ExistingUserId IS NOT NULL AND (@ExistingActive<>1 OR @Blocked=1 OR @Deleted=1)
                    BEGIN ROLLBACK; THROW 51204, 'ACCOUNT_UNAVAILABLE', 1; END;
                IF @ExistingUserId IS NULL AND LEN(@Email)>100
                    BEGIN ROLLBACK; THROW 51213, 'USERNAME_TOO_LONG', 1; END;
                IF @ExistingUserId IS NULL AND EXISTS(SELECT 1 FROM security.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserName=@Email)
                    BEGIN ROLLBACK; THROW 51203, 'USERNAME_CONFLICT', 1; END;
                UPDATE MARVIRTUAL.UserRegistrationOperations SET Email=@Email,ExistingUser=IIF(@ExistingUserId IS NULL,0,1),
                    CurrentStep='APPLICATION',Name=NULL,Phone=NULL,
                    TargetApplicationId=NULL,TargetRoleId=NULL,Revision=Revision+1,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
            END
            ELSE IF @Field='APPLICATION'
            BEGIN
                DECLARE @AppId UNIQUEIDENTIFIER=TRY_CONVERT(UNIQUEIDENTIFIER,@Value);
                IF @AppId IS NULL OR NOT EXISTS(SELECT 1 FROM security.Applications WITH(UPDLOCK,HOLDLOCK) WHERE Id=@AppId AND IsActive=1)
                    BEGIN ROLLBACK; THROW 51205, 'APPLICATION_NOT_ELIGIBLE', 1; END;
                UPDATE MARVIRTUAL.UserRegistrationOperations SET TargetApplicationId=@AppId,TargetRoleId=NULL,
                    CurrentStep='ROLE',Revision=Revision+1,UpdatedAtUtc=@Now WHERE OperationId=@OperationId AND CurrentStep IN('APPLICATION','ROLE','REVIEW') AND Email IS NOT NULL;
                IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51210, 'CAPTURE_ORDER_INVALID', 1; END;
            END
            ELSE IF @Field='ROLE'
            BEGIN
                DECLARE @RoleId INT=TRY_CONVERT(INT,@Value),@RoleApp UNIQUEIDENTIFIER;
                SELECT @RoleApp=r.ApplicationId FROM security.Roles r WITH(UPDLOCK,HOLDLOCK)
                WHERE r.Id=@RoleId AND r.ApplicationId=(SELECT TargetApplicationId FROM MARVIRTUAL.UserRegistrationOperations WHERE OperationId=@OperationId);
                IF @RoleApp IS NULL OR NOT EXISTS(SELECT 1 FROM security.RoleScreens rs JOIN security.Screens s ON s.Id=rs.ScreenId
                    WHERE rs.RoleId=@RoleId AND s.ApplicationId=@RoleApp AND s.IsActive=1)
                    BEGIN ROLLBACK; THROW 51206, 'ROLE_NOT_ELIGIBLE', 1; END;
                UPDATE MARVIRTUAL.UserRegistrationOperations SET TargetRoleId=@RoleId,
                    CurrentStep=CASE WHEN ExistingUser=1 OR (Name IS NOT NULL AND Phone IS NOT NULL) THEN 'REVIEW' ELSE 'NAME' END,Revision=Revision+1,UpdatedAtUtc=@Now
                WHERE OperationId=@OperationId AND CurrentStep IN('ROLE','REVIEW') AND TargetApplicationId=@RoleApp;
                IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51210, 'CAPTURE_ORDER_INVALID', 1; END;
            END
            ELSE IF @Field='NAME'
            BEGIN
                IF NULLIF(LTRIM(RTRIM(@Value)),N'') IS NULL OR DATALENGTH(@Value)>300 BEGIN ROLLBACK; THROW 51202, 'INVALID_NAME', 1; END;
                UPDATE MARVIRTUAL.UserRegistrationOperations SET Name=@Value,CurrentStep=CASE WHEN Phone IS NULL THEN 'PHONE' ELSE 'REVIEW' END,Revision=Revision+1,UpdatedAtUtc=@Now
                WHERE OperationId=@OperationId AND ExistingUser=0 AND CurrentStep IN('NAME','REVIEW') AND TargetRoleId IS NOT NULL;
                IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51210, 'CAPTURE_ORDER_INVALID', 1; END;
            END
            ELSE IF @Field='PHONE'
            BEGIN
                IF NULLIF(LTRIM(RTRIM(@Value)),N'') IS NULL OR DATALENGTH(@Value)>60 BEGIN ROLLBACK; THROW 51202, 'INVALID_PHONE', 1; END;
                UPDATE MARVIRTUAL.UserRegistrationOperations SET Phone=@Value,CurrentStep='REVIEW',Revision=Revision+1,UpdatedAtUtc=@Now
                WHERE OperationId=@OperationId AND ExistingUser=0 AND CurrentStep IN('PHONE','REVIEW') AND Name IS NOT NULL;
                IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51210, 'CAPTURE_ORDER_INVALID', 1; END;
            END
            ELSE BEGIN ROLLBACK; THROW 51201, 'INVALID_REQUEST', 1; END;
        END
        ELSE IF @Action='CANCEL'
        BEGIN
            UPDATE MARVIRTUAL.UserRegistrationOperations SET Status='CANCELLED',CurrentStep='EMAIL',Email=NULL,ExistingUser=NULL,
                TargetApplicationId=NULL,TargetRoleId=NULL,Name=NULL,Phone=NULL,UpdatedAtUtc=@Now
            WHERE OperationId=@OperationId AND Status='PENDING';
        END;
        COMMIT;
    END
    ELSE IF @Action IN('STATUS','CONFIRM')
    BEGIN
        IF @OperationId IS NULL THROW 51201, 'INVALID_REQUEST', 1;
        BEGIN TRANSACTION;
        DECLARE @StoredStatus VARCHAR(16),@CurrentRevision INT,@EmailCurrent NVARCHAR(256),@IsExisting BIT,
            @TargetApp UNIQUEIDENTIFIER,@TargetRole INT,@NameCurrent NVARCHAR(150),@PhoneCurrent NVARCHAR(30),@UserId UNIQUEIDENTIFIER;
        SELECT @ConversationId=ConversationId,@ViewId=ViewId,@CurrentRevision=Revision,@StoredStatus=Status,
            @EmailCurrent=Email,@IsExisting=ExistingUser,@TargetApp=TargetApplicationId,@TargetRole=TargetRoleId,
            @NameCurrent=Name,@PhoneCurrent=Phone,@UserId=ResultUserId
        FROM MARVIRTUAL.UserRegistrationOperations WITH(UPDLOCK,HOLDLOCK)
        WHERE OperationId=@OperationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51204, 'NOT_FOUND', 1; END;
        IF @StoredStatus='PENDING' AND EXISTS(SELECT 1 FROM MARVIRTUAL.UserRegistrationOperations WHERE OperationId=@OperationId AND ExpiresAtUtc<=@Now)
        BEGIN
            UPDATE MARVIRTUAL.UserRegistrationOperations SET Status='EXPIRED',CurrentStep='EMAIL',Email=NULL,ExistingUser=NULL,
                TargetApplicationId=NULL,TargetRoleId=NULL,Name=NULL,Phone=NULL,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
            COMMIT;
        END
        ELSE IF @Action='CONFIRM' AND @StoredStatus='COMMITTED' COMMIT;
        ELSE IF @Action='CONFIRM'
        BEGIN
            IF @StoredStatus<>'PENDING' BEGIN ROLLBACK; THROW 51209, 'OPERATION_TERMINAL', 1; END;
            IF @ClientRevision IS NULL OR @ClientRevision<>@CurrentRevision BEGIN ROLLBACK; THROW 51208, 'REVISION_CONFLICT', 1; END;
            IF @CurrentRevision<1 OR @EmailCurrent IS NULL OR @TargetApp IS NULL OR @TargetRole IS NULL OR
               EXISTS(SELECT 1 FROM MARVIRTUAL.UserRegistrationOperations WHERE OperationId=@OperationId AND CurrentStep<>'REVIEW') OR
               (@IsExisting=0 AND (@NameCurrent IS NULL OR @PhoneCurrent IS NULL OR @PasswordHash IS NULL OR @PasswordSalt IS NULL))
                BEGIN ROLLBACK; THROW 51210, 'CAPTURE_INCOMPLETE', 1; END;
            IF NOT EXISTS(SELECT 1 FROM security.Applications WITH(UPDLOCK,HOLDLOCK) WHERE Id=@TargetApp AND IsActive=1)
                BEGIN ROLLBACK; THROW 51205, 'APPLICATION_NOT_ELIGIBLE', 1; END;
            IF NOT EXISTS(SELECT 1 FROM security.Roles r WITH(UPDLOCK,HOLDLOCK) JOIN security.RoleScreens rs ON rs.RoleId=r.Id
                JOIN security.Screens s WITH(UPDLOCK,HOLDLOCK) ON s.Id=rs.ScreenId AND s.ApplicationId=@TargetApp AND s.IsActive=1
                WHERE r.Id=@TargetRole AND r.ApplicationId=@TargetApp)
                BEGIN ROLLBACK; THROW 51206, 'ROLE_NOT_ELIGIBLE', 1; END;
            DECLARE @LockResult INT,@LockResource NVARCHAR(255)=N'FaroUser:'+LOWER(@EmailCurrent);
            EXEC @LockResult=sys.sp_getapplock @Resource=@LockResource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
            IF @LockResult<0 BEGIN ROLLBACK; THROW 51211, 'RETRYABLE_CONFLICT', 1; END;
            SELECT @UserId=Id FROM security.Users WITH(UPDLOCK,HOLDLOCK) WHERE Email=@EmailCurrent;
            IF @IsExisting=0
            BEGIN
                IF @UserId IS NOT NULL BEGIN ROLLBACK; THROW 51212, 'EMAIL_CONFLICT', 1; END;
                IF LEN(@EmailCurrent)>100 BEGIN ROLLBACK; THROW 51213, 'USERNAME_TOO_LONG', 1; END;
                IF EXISTS(SELECT 1 FROM security.Users WITH(UPDLOCK,HOLDLOCK) WHERE UserName=@EmailCurrent) BEGIN ROLLBACK; THROW 51203, 'USERNAME_CONFLICT', 1; END;
                DECLARE @NewUser TABLE(Id UNIQUEIDENTIFIER);
                BEGIN TRY
                    INSERT security.Users(UserName,Email,Name,Phone,CompanyId,PasswordHash,PasswordSalt,IsActive,MustChangePass,
                        EmailActivated,EmailActivatedAt,SalesActivationStatus,IsBlocked,IsDeleted)
                    OUTPUT inserted.Id INTO @NewUser(Id)
                    VALUES(@EmailCurrent,@EmailCurrent,@NameCurrent,@PhoneCurrent,NULL,@PasswordHash,@PasswordSalt,1,0,1,@Now,1,0,0);
                END TRY
                BEGIN CATCH
                    IF ERROR_NUMBER() IN(2601,2627) BEGIN ROLLBACK; THROW 51212, 'EMAIL_CONFLICT', 1; END;
                    THROW;
                END CATCH;
                SELECT @UserId=Id FROM @NewUser;
            END
            ELSE
            BEGIN
                IF @UserId IS NULL OR NOT EXISTS(SELECT 1 FROM security.Users WITH(UPDLOCK,HOLDLOCK)
                    WHERE Id=@UserId AND IsActive=1 AND IsBlocked=0 AND IsDeleted=0)
                    BEGIN ROLLBACK; THROW 51204, 'ACCOUNT_UNAVAILABLE', 1; END;
            END;
            DECLARE @MembershipActive BIT;
            SELECT @MembershipActive=IsActive FROM security.ApplicationUsers WITH(UPDLOCK,HOLDLOCK)
            WHERE ApplicationId=@TargetApp AND UserId=@UserId;
            IF @MembershipActive=0 BEGIN ROLLBACK; THROW 51207, 'MEMBERSHIP_INACTIVE', 1; END;
            IF @MembershipActive IS NULL INSERT security.ApplicationUsers(ApplicationId,UserId,IsActive,JoinedAt)
                VALUES(@TargetApp,@UserId,1,SYSUTCDATETIME());
            IF NOT EXISTS(SELECT 1 FROM security.UserRoles WITH(UPDLOCK,HOLDLOCK)
                WHERE ApplicationId=@TargetApp AND UserId=@UserId AND RoleId=@TargetRole)
                INSERT security.UserRoles(ApplicationId,UserId,RoleId,AssignedAt) VALUES(@TargetApp,@UserId,@TargetRole,SYSUTCDATETIME());
            UPDATE MARVIRTUAL.UserRegistrationOperations SET Status='COMMITTED',CurrentStep='DONE',ResultUserId=@UserId,
                Email=NULL,ExistingUser=NULL,TargetApplicationId=NULL,TargetRoleId=NULL,Name=NULL,Phone=NULL,
                Revision=Revision+1,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
            COMMIT;
        END
        ELSE COMMIT;
    END
    ELSE THROW 51201, 'INVALID_REQUEST', 1;

    SELECT o.OperationId,o.ConversationId,o.ViewId,o.Revision,o.Status,o.CurrentStep,o.Email,o.ExistingUser,
        o.TargetApplicationId,a.Name AS ApplicationName,a.Code AS ApplicationCode,o.TargetRoleId,r.Name AS RoleName,
        o.Name,o.Phone,o.ResultUserId,o.ExpiresAtUtc,
        CONVERT(bit,CASE WHEN o.Status='PENDING' AND o.CurrentStep='REVIEW' THEN 1 ELSE 0 END) AS CanConfirm,
        JSON_QUERY((SELECT s.Id AS ScreenId,s.Code,s.Title,s.Route FROM security.RoleScreens rs
            JOIN security.Screens s ON s.Id=rs.ScreenId AND s.ApplicationId=o.TargetApplicationId AND s.IsActive=1
            WHERE rs.RoleId=o.TargetRoleId ORDER BY s.SortOrder,s.Id FOR JSON PATH)) AS ScreensJson
    FROM MARVIRTUAL.UserRegistrationOperations o
    LEFT JOIN security.Applications a ON a.Id=o.TargetApplicationId
    LEFT JOIN security.Roles r ON r.Id=o.TargetRoleId AND r.ApplicationId=o.TargetApplicationId
    WHERE o.OperationId=@OperationId;
END;
GO
