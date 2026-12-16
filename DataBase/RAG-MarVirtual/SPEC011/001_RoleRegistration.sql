SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev'
    THROW 51110, 'SPEC011: ejecutar únicamente en MarVirtualDb_Dev.', 1;
IF SCHEMA_ID(N'MARVIRTUAL') IS NULL
    THROW 51111, 'SPEC011: falta el esquema MARVIRTUAL.', 1;
IF OBJECT_ID(N'MARVIRTUAL.Chat_AssertFaroAdmin', N'P') IS NULL
    THROW 51112, 'SPEC011: falta la validación autorizada de Faro.', 1;
IF OBJECT_ID(N'security.Roles', N'U') IS NULL OR OBJECT_ID(N'security.Applications', N'U') IS NULL
    THROW 51113, 'SPEC011: faltan los catálogos requeridos.', 1;
IF COL_LENGTH(N'security.Roles', N'Name') <> 100 OR COL_LENGTH(N'security.Roles', N'Description') <> 400
    THROW 51114, 'SPEC011: el esquema security.Roles no coincide con el contrato.', 1;
GO

IF OBJECT_ID(N'MARVIRTUAL.RoleRegistrationOperations', N'U') IS NULL
BEGIN
    CREATE TABLE MARVIRTUAL.RoleRegistrationOperations
    (
        OperationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_RoleRegistrationOperations_Id DEFAULT NEWSEQUENTIALID(),
        CreationRequestId UNIQUEIDENTIFIER NOT NULL,
        OperatorUserId UNIQUEIDENTIFIER NOT NULL,
        OperatorApplicationId UNIQUEIDENTIFIER NOT NULL,
        ConversationId UNIQUEIDENTIFIER NOT NULL,
        ViewId UNIQUEIDENTIFIER NOT NULL,
        Revision INT NOT NULL CONSTRAINT DF_RoleRegistrationOperations_Revision DEFAULT(1),
        Status VARCHAR(16) NOT NULL CONSTRAINT DF_RoleRegistrationOperations_Status DEFAULT('PENDING'),
        CurrentStep VARCHAR(16) NOT NULL CONSTRAINT DF_RoleRegistrationOperations_Step DEFAULT('APPLICATION'),
        TargetApplicationId UNIQUEIDENTIFIER NULL,
        Name NVARCHAR(50) NULL,
        Description NVARCHAR(200) NULL,
        ResultRoleId INT NULL,
        ExpiresAtUtc DATETIME2(7) NOT NULL,
        CreatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_RoleRegistrationOperations_Created DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_RoleRegistrationOperations_Updated DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_RoleRegistrationOperations PRIMARY KEY CLUSTERED(OperationId),
        CONSTRAINT UQ_RoleRegistrationOperations_Request UNIQUE(OperatorUserId,OperatorApplicationId,CreationRequestId),
        CONSTRAINT CK_RoleRegistrationOperations_Revision CHECK(Revision > 0),
        CONSTRAINT CK_RoleRegistrationOperations_Status CHECK(Status IN('PENDING','CANCELLED','COMMITTED','EXPIRED')),
        CONSTRAINT CK_RoleRegistrationOperations_Step CHECK(CurrentStep IN('APPLICATION','NAME','DESCRIPTION','REVIEW','DONE')),
        CONSTRAINT CK_RoleRegistrationOperations_Commit CHECK((Status='COMMITTED' AND ResultRoleId IS NOT NULL AND CurrentStep='DONE') OR (Status<>'COMMITTED' AND ResultRoleId IS NULL)),
        CONSTRAINT CK_RoleRegistrationOperations_Pending CHECK(Status<>'PENDING' OR CurrentStep<>'REVIEW' OR (TargetApplicationId IS NOT NULL AND Name IS NOT NULL))
    );
END;
GO
IF OBJECT_ID(N'MARVIRTUAL.RoleRegistrationOperations', N'U') IS NULL
 OR COL_LENGTH(N'MARVIRTUAL.RoleRegistrationOperations',N'CreationRequestId') IS NULL
 OR COL_LENGTH(N'MARVIRTUAL.RoleRegistrationOperations',N'ResultRoleId') IS NULL
 OR COL_LENGTH(N'MARVIRTUAL.RoleRegistrationOperations',N'OperatorApplicationId') IS NULL
    THROW 51115, 'SPEC011: tabla de operaciones existente incompatible.', 1;
GO

CREATE OR ALTER PROCEDURE MARVIRTUAL.Chat_RoleRegistration
    @Action VARCHAR(16),
    @OperatorUserId UNIQUEIDENTIFIER,
    @OperatorApplicationId UNIQUEIDENTIFIER,
    @CreationRequestId UNIQUEIDENTIFIER=NULL,
    @ConversationId UNIQUEIDENTIFIER=NULL,
    @ViewId UNIQUEIDENTIFIER=NULL,
    @OperationId UNIQUEIDENTIFIER=NULL,
    @ExpectedRevision INT=NULL,
    @Field VARCHAR(16)=NULL,
    @Value NVARCHAR(MAX)=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51110, 'SPEC011: destino no autorizado.', 1;
    IF @OperatorUserId IS NULL OR @OperatorApplicationId IS NULL
        THROW 51101, 'INVALID_REQUEST', 1;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;

    DECLARE @Now DATETIME2(7)=SYSUTCDATETIME();
    DECLARE @ClientRevision INT=@ExpectedRevision;
    IF @Action='OPEN'
    BEGIN
        IF @CreationRequestId IS NULL OR @CreationRequestId='00000000-0000-0000-0000-000000000000'
            THROW 51101, 'INVALID_REQUEST', 1;
        BEGIN TRANSACTION;
        SELECT @OperationId=OperationId
        FROM MARVIRTUAL.RoleRegistrationOperations WITH(UPDLOCK,HOLDLOCK)
        WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId
          AND CreationRequestId=@CreationRequestId;
        IF @OperationId IS NULL
        BEGIN
            SET @OperationId=NEWID(); SET @ConversationId=NEWID(); SET @ViewId=NEWID();
            INSERT MARVIRTUAL.RoleRegistrationOperations
                (OperationId,CreationRequestId,OperatorUserId,OperatorApplicationId,ConversationId,ViewId,ExpiresAtUtc)
            VALUES(@OperationId,@CreationRequestId,@OperatorUserId,@OperatorApplicationId,@ConversationId,@ViewId,DATEADD(HOUR,24,@Now));
        END;
        COMMIT;
    END
    ELSE IF @Action IN('CAPTURE','VIEW','CANCEL')
    BEGIN
        IF @OperationId IS NULL OR @ConversationId IS NULL OR @ViewId IS NULL
            THROW 51101, 'INVALID_REQUEST', 1;
        IF @Action='CAPTURE' AND (@ExpectedRevision IS NULL OR @ExpectedRevision<=0)
            THROW 51101, 'INVALID_REQUEST', 1;
        BEGIN TRANSACTION;
        SELECT @ExpectedRevision=Revision
        FROM MARVIRTUAL.RoleRegistrationOperations WITH(UPDLOCK,HOLDLOCK)
        WHERE OperationId=@OperationId AND ConversationId=@ConversationId AND ViewId=@ViewId
          AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51104, 'NOT_FOUND', 1; END;
        IF @Action='CAPTURE'
        BEGIN
            IF @ClientRevision <> @ExpectedRevision
            BEGIN ROLLBACK; THROW 51107, 'REVISION_CONFLICT', 1; END;
            IF EXISTS(SELECT 1 FROM MARVIRTUAL.RoleRegistrationOperations WHERE OperationId=@OperationId AND Status<>'PENDING')
            BEGIN ROLLBACK; THROW 51108, 'OPERATION_TERMINAL', 1; END;
            IF EXISTS(SELECT 1 FROM MARVIRTUAL.RoleRegistrationOperations WHERE OperationId=@OperationId AND ExpiresAtUtc<=@Now)
            BEGIN
                UPDATE MARVIRTUAL.RoleRegistrationOperations SET Status='EXPIRED',CurrentStep='APPLICATION',TargetApplicationId=NULL,Name=NULL,Description=NULL,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
            END
            ELSE
            BEGIN
                IF @Field='APPLICATION'
                BEGIN
                    DECLARE @SelectedApplicationId UNIQUEIDENTIFIER=TRY_CONVERT(UNIQUEIDENTIFIER,@Value);
                    IF @SelectedApplicationId IS NULL OR NOT EXISTS(SELECT 1 FROM security.Applications WHERE Id=@SelectedApplicationId AND IsActive=1)
                    BEGIN ROLLBACK; THROW 51106, 'APPLICATION_NOT_ELIGIBLE', 1; END;
                    UPDATE MARVIRTUAL.RoleRegistrationOperations SET TargetApplicationId=@SelectedApplicationId,CurrentStep='NAME',Name=NULL,Description=NULL,Revision=Revision+1,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
                END
                ELSE IF @Field='NAME'
                BEGIN
                    IF NULLIF(LTRIM(RTRIM(@Value)),N'') IS NULL BEGIN ROLLBACK; THROW 51101, 'FIELD_REQUIRED', 1; END;
                    IF DATALENGTH(@Value)>100 BEGIN ROLLBACK; THROW 51102, 'FIELD_TOO_LONG', 1; END;
                    UPDATE MARVIRTUAL.RoleRegistrationOperations SET Name=CONVERT(NVARCHAR(50),@Value),CurrentStep=CASE WHEN CurrentStep='REVIEW' THEN 'REVIEW' ELSE 'DESCRIPTION' END,Revision=Revision+1,UpdatedAtUtc=@Now WHERE OperationId=@OperationId AND TargetApplicationId IS NOT NULL;
                    IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51105, 'CAPTURE_ORDER_INVALID', 1; END;
                END
                ELSE IF @Field='DESCRIPTION'
                BEGIN
                    IF @Value IS NOT NULL AND DATALENGTH(@Value)>400 BEGIN ROLLBACK; THROW 51102, 'FIELD_TOO_LONG', 1; END;
                    UPDATE MARVIRTUAL.RoleRegistrationOperations SET Description=NULLIF(CONVERT(NVARCHAR(200),@Value),N''),CurrentStep='REVIEW',Revision=Revision+1,UpdatedAtUtc=@Now WHERE OperationId=@OperationId AND TargetApplicationId IS NOT NULL AND Name IS NOT NULL;
                    IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51105, 'CAPTURE_ORDER_INVALID', 1; END;
                END
                ELSE BEGIN ROLLBACK; THROW 51101, 'INVALID_REQUEST', 1; END;
            END;
        END
        ELSE IF @Action='CANCEL'
        BEGIN
            UPDATE MARVIRTUAL.RoleRegistrationOperations SET Status='CANCELLED',CurrentStep='APPLICATION',TargetApplicationId=NULL,Name=NULL,Description=NULL,UpdatedAtUtc=@Now
            WHERE OperationId=@OperationId AND Status='PENDING';
        END;
        COMMIT;
    END
    ELSE IF @Action IN('STATUS','CONFIRM')
    BEGIN
        IF @OperationId IS NULL THROW 51101, 'INVALID_REQUEST', 1;
        BEGIN TRANSACTION;
        DECLARE @StoredStatus VARCHAR(16);
        SELECT @ConversationId=ConversationId,@ViewId=ViewId,@ExpectedRevision=Revision,@StoredStatus=Status
        FROM MARVIRTUAL.RoleRegistrationOperations WITH(UPDLOCK,HOLDLOCK)
        WHERE OperationId=@OperationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        IF @@ROWCOUNT=0 BEGIN ROLLBACK; THROW 51104, 'NOT_FOUND', 1; END;
        IF @Action='CONFIRM'
        BEGIN
            IF @StoredStatus='COMMITTED'
            BEGIN COMMIT; END
            ELSE
            BEGIN
                IF @ClientRevision IS NULL OR @ClientRevision <> @ExpectedRevision
                BEGIN ROLLBACK; THROW 51107, 'REVISION_CONFLICT', 1; END;
                IF EXISTS(SELECT 1 FROM MARVIRTUAL.RoleRegistrationOperations WHERE OperationId=@OperationId AND Status<>'PENDING')
                BEGIN ROLLBACK; THROW 51108, 'OPERATION_TERMINAL', 1; END;
                IF EXISTS(SELECT 1 FROM MARVIRTUAL.RoleRegistrationOperations WHERE OperationId=@OperationId AND ExpiresAtUtc<=@Now)
                BEGIN
                    UPDATE MARVIRTUAL.RoleRegistrationOperations SET Status='EXPIRED',CurrentStep='APPLICATION',TargetApplicationId=NULL,Name=NULL,Description=NULL,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
                    COMMIT;
                END
                ELSE
                BEGIN
                    DECLARE @AppId UNIQUEIDENTIFIER,@RoleName NVARCHAR(50),@RoleDescription NVARCHAR(200),@RoleId INT;
                    SELECT @AppId=TargetApplicationId,@RoleName=Name,@RoleDescription=Description
                    FROM MARVIRTUAL.RoleRegistrationOperations WHERE OperationId=@OperationId AND CurrentStep='REVIEW';
                    IF @AppId IS NULL OR @RoleName IS NULL BEGIN ROLLBACK; THROW 51105, 'CAPTURE_INCOMPLETE', 1; END;
                    IF NOT EXISTS(SELECT 1 FROM security.Applications WITH(UPDLOCK,HOLDLOCK) WHERE Id=@AppId AND IsActive=1)
                    BEGIN ROLLBACK; THROW 51106, 'APPLICATION_NOT_ELIGIBLE', 1; END;
                    DECLARE @LockResult INT,@LockResource NVARCHAR(255)=N'FaroRole:'+CONVERT(NVARCHAR(36),@AppId)+N':'+@RoleName;
                    EXEC @LockResult=sys.sp_getapplock @Resource=@LockResource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
                    IF @LockResult<0 BEGIN ROLLBACK; THROW 51122, 'RETRYABLE_CONFLICT', 1; END;
                    IF EXISTS(SELECT 1 FROM security.Roles WITH(UPDLOCK,HOLDLOCK) WHERE ApplicationId=@AppId AND Name=@RoleName)
                    BEGIN ROLLBACK; THROW 51109, 'ROLE_ALREADY_EXISTS', 1; END;
                    DECLARE @Inserted TABLE(Id INT);
                    BEGIN TRY
                        INSERT security.Roles(ApplicationId,Name,Description)
                            OUTPUT inserted.Id INTO @Inserted(Id) VALUES(@AppId,@RoleName,@RoleDescription);
                    END TRY
                    BEGIN CATCH
                        IF ERROR_NUMBER() IN(2601,2627) BEGIN ROLLBACK; THROW 51109, 'ROLE_ALREADY_EXISTS', 1; END;
                        THROW;
                    END CATCH;
                    SELECT @RoleId=Id FROM @Inserted;
                    UPDATE MARVIRTUAL.RoleRegistrationOperations SET Status='COMMITTED',CurrentStep='DONE',ResultRoleId=@RoleId,Revision=Revision+1,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
                    COMMIT;
                END;
            END;
        END
        ELSE COMMIT;
    END
    ELSE THROW 51101, 'INVALID_REQUEST', 1;

    SELECT OperationId,ConversationId,ViewId,Revision,Status,CurrentStep,
           TargetApplicationId,Name,Description,ResultRoleId,ExpiresAtUtc
    FROM MARVIRTUAL.RoleRegistrationOperations WHERE OperationId=@OperationId;
END;
GO
