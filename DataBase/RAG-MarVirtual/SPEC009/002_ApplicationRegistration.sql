SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'MarVirtualDb_Dev' AND NOT (CONVERT(INT,SERVERPROPERTY('IsLocalDB'))=1 AND DB_NAME() LIKE N'FaroSpec009[_]%')
    THROW 51900,'SPEC009: destino no autorizado. Use MarVirtualDb_Dev tras preflight o LocalDB FaroSpec009_<guid>.',1;
IF OBJECT_ID(N'security.Applications',N'U') IS NULL OR COL_LENGTH(N'security.Applications',N'Code') IS NULL OR COL_LENGTH(N'security.Applications',N'Name') IS NULL
    THROW 51900,'SPEC009: no existe el catálogo real security.Applications.',1;
IF COL_LENGTH(N'security.Applications',N'Code')<>100 OR COL_LENGTH(N'security.Applications',N'Name')<>200
    THROW 51900,'SPEC009: los límites reales no coinciden con Code nvarchar(50)/Name nvarchar(100).',1;
IF SCHEMA_ID(N'MARVIRTUAL') IS NULL THROW 51900,'SPEC009: falta el esquema MARVIRTUAL.',1;
GO
IF OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationViews',N'U') IS NULL
BEGIN
    CREATE TABLE MARVIRTUAL.ApplicationRegistrationViews
    (
        ViewId UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_ApplicationRegistrationViews_Id DEFAULT NEWSEQUENTIALID(),
        OperatorUserId UNIQUEIDENTIFIER NOT NULL,
        OperatorApplicationId UNIQUEIDENTIFIER NOT NULL,
        ConversationId UNIQUEIDENTIFIER NOT NULL,
        ClientViewNonce UNIQUEIDENTIFIER NOT NULL,
        IsCurrent BIT NOT NULL CONSTRAINT DF_ApplicationRegistrationViews_IsCurrent DEFAULT(1),
        CreatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_ApplicationRegistrationViews_Created DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_ApplicationRegistrationViews PRIMARY KEY CLUSTERED(ViewId),
        CONSTRAINT UQ_ApplicationRegistrationViews_ActorNonce UNIQUE(OperatorUserId,OperatorApplicationId,ClientViewNonce)
    );
END;
GO
IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationViews') AND name=N'UX_ApplicationRegistrationViews_CurrentConversation' AND (is_unique=0 OR filter_definition NOT LIKE N'%IsCurrent%1%'))
    THROW 51902,'SPEC009: el índice de vista vigente existe con una definición incompatible.',1;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationViews') AND name=N'UX_ApplicationRegistrationViews_CurrentConversation')
    CREATE UNIQUE NONCLUSTERED INDEX UX_ApplicationRegistrationViews_CurrentConversation
      ON MARVIRTUAL.ApplicationRegistrationViews(OperatorUserId,OperatorApplicationId,ConversationId) WHERE IsCurrent=1;
GO
IF OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationOperations',N'U') IS NULL
BEGIN
    CREATE TABLE MARVIRTUAL.ApplicationRegistrationOperations
    (
        OperationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_ApplicationRegistrationOperations_Id DEFAULT NEWSEQUENTIALID(),
        ViewId UNIQUEIDENTIFIER NOT NULL,
        Revision INT NOT NULL,
        State VARCHAR(16) NOT NULL,
        OperationSlotKey AS (CASE WHEN State IN('CAPTURING','READY') THEN N'P:'+CONVERT(NVARCHAR(36),ViewId) ELSE N'O:'+CONVERT(NVARCHAR(36),OperationId) END) PERSISTED,
        Name NVARCHAR(100) NULL,
        Code NVARCHAR(50) NULL,
        NameErrorCode VARCHAR(32) NULL,
        CodeErrorCode VARCHAR(32) NULL,
        LastRequestId UNIQUEIDENTIFIER NULL,
        ResultApplicationId UNIQUEIDENTIFIER NULL,
        CreatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_ApplicationRegistrationOperations_Created DEFAULT SYSUTCDATETIME(),
        UpdatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_ApplicationRegistrationOperations_Updated DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_ApplicationRegistrationOperations PRIMARY KEY CLUSTERED(OperationId),
        CONSTRAINT FK_ApplicationRegistrationOperations_View FOREIGN KEY(ViewId) REFERENCES MARVIRTUAL.ApplicationRegistrationViews(ViewId),
        CONSTRAINT CK_ApplicationRegistrationOperations_Revision CHECK(Revision>0),
        CONSTRAINT CK_ApplicationRegistrationOperations_State CHECK(State IN('CAPTURING','READY','CANCELLED','COMMITTED','EXPIRED')),
        CONSTRAINT CK_ApplicationRegistrationOperations_NameError CHECK(NameErrorCode IS NULL OR NameErrorCode IN('FIELD_REQUIRED','FIELD_TOO_LONG')),
        CONSTRAINT CK_ApplicationRegistrationOperations_CodeError CHECK(CodeErrorCode IS NULL OR CodeErrorCode IN('FIELD_REQUIRED','FIELD_TOO_LONG','CODE_ALREADY_EXISTS')),
        CONSTRAINT CK_ApplicationRegistrationOperations_Ready CHECK(State<>'READY' OR (Name IS NOT NULL AND Code IS NOT NULL)),
        CONSTRAINT CK_ApplicationRegistrationOperations_Committed CHECK((State='COMMITTED' AND ResultApplicationId IS NOT NULL) OR (State<>'COMMITTED' AND ResultApplicationId IS NULL))
    );
END;
GO
IF EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationOperations') AND name=N'UX_ApplicationRegistrationOperations_OperationSlot' AND is_unique=0)
    THROW 51902,'SPEC009: el índice de propuesta vigente existe con una definición incompatible.',1;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationOperations') AND name=N'UX_ApplicationRegistrationOperations_OperationSlot')
    CREATE UNIQUE NONCLUSTERED INDEX UX_ApplicationRegistrationOperations_OperationSlot
      ON MARVIRTUAL.ApplicationRegistrationOperations(OperationSlotKey);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationOperations') AND name=N'IX_ApplicationRegistrationOperations_ViewState')
    CREATE NONCLUSTERED INDEX IX_ApplicationRegistrationOperations_ViewState
      ON MARVIRTUAL.ApplicationRegistrationOperations(ViewId,UpdatedAtUtc DESC) INCLUDE(Revision,State,LastRequestId);
GO
CREATE OR ALTER PROCEDURE security.Application_Create
    @OperatorUserId UNIQUEIDENTIFIER,
    @OperatorApplicationId UNIQUEIDENTIFIER,
    @Code NVARCHAR(50),
    @Name NVARCHAR(100),
    @ApplicationId UNIQUEIDENTIFIER OUTPUT,
    @CodeAlreadyExists BIT OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;
    IF @@TRANCOUNT=0 THROW 51901,'TRANSACTION_REQUIRED',1;
    IF NULLIF(LTRIM(RTRIM(@Code)),N'') IS NULL OR NULLIF(LTRIM(RTRIM(@Name)),N'') IS NULL OR DATALENGTH(@Code)>100 OR DATALENGTH(@Name)>200
      THROW 51701,'INVALID_REQUEST',1;
    DECLARE @LockResult INT,@LockResource NVARCHAR(255)=N'FaroApplicationCode:'+UPPER(LTRIM(RTRIM(@Code)));
    EXEC @LockResult=sys.sp_getapplock @Resource=@LockResource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
    IF @LockResult<0 THROW 51703,'RETRYABLE_CONFLICT',1;
    SET @ApplicationId=NULL; SET @CodeAlreadyExists=0;
    IF EXISTS(SELECT 1 FROM security.Applications WITH(UPDLOCK,HOLDLOCK) WHERE Code=@Code)
    BEGIN SET @CodeAlreadyExists=1; RETURN; END;
    DECLARE @Inserted TABLE(Id UNIQUEIDENTIFIER);
    INSERT security.Applications(Code,Name)
      OUTPUT inserted.Id INTO @Inserted(Id) VALUES(@Code,@Name);
    SELECT @ApplicationId=Id FROM @Inserted;
END;
GO
CREATE OR ALTER PROCEDURE MARVIRTUAL.Chat_ApplicationRegistration
    @Action VARCHAR(16),
    @OperatorUserId UNIQUEIDENTIFIER,
    @OperatorApplicationId UNIQUEIDENTIFIER,
    @ConversationId UNIQUEIDENTIFIER=NULL,
    @ClientViewNonce UNIQUEIDENTIFIER=NULL,
    @ClientRequestId UNIQUEIDENTIFIER=NULL,
    @ViewId UNIQUEIDENTIFIER=NULL,
    @OperationId UNIQUEIDENTIFIER=NULL,
    @Revision INT=NULL,
    @Field VARCHAR(8)=NULL,
    @Value NVARCHAR(MAX)=NULL,
    @NowUtc DATETIME2(7)=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @NowUtc=COALESCE(@NowUtc,SYSUTCDATETIME());
    IF @Action NOT IN('OPEN_VIEW','CAPTURE','STATUS','CONFIRM') THROW 51701,'INVALID_REQUEST',1;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;
    DECLARE @Current BIT=0,@Replayed BIT=0,@State VARCHAR(16),@Name NVARCHAR(100),@Code NVARCHAR(50),
      @NameError VARCHAR(32),@CodeError VARCHAR(32),@ResultApplicationId UNIQUEIDENTIFIER,@Now DATETIME2(7)=@NowUtc,
      @LockResult INT,@ExistingView UNIQUEIDENTIFIER,@ExistingConversation UNIQUEIDENTIFIER,@Answer NVARCHAR(2000),@Changed BIT=0,@InputOperationId UNIQUEIDENTIFIER=@OperationId,@ExpectedRevision INT=@Revision;

    IF @Action='OPEN_VIEW'
    BEGIN
        IF @ConversationId IS NULL OR @ClientViewNonce IS NULL OR @ClientViewNonce='00000000-0000-0000-0000-000000000000' THROW 51701,'INVALID_REQUEST',1;
        IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.ChatConversations WHERE ConversationId=@ConversationId AND OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId)
          THROW 51704,'FLOW_NOT_FOUND',1;
        BEGIN TRANSACTION;
        SET @LockResult=0;
        DECLARE @ViewLock NVARCHAR(255)=N'FaroApplicationRegistration:View:'+CONVERT(NVARCHAR(36),@OperatorUserId)+N':'+CONVERT(NVARCHAR(36),@OperatorApplicationId)+N':'+CONVERT(NVARCHAR(36),@ConversationId);
        EXEC @LockResult=sys.sp_getapplock @Resource=@ViewLock,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
        IF @LockResult<0 THROW 51703,'RETRYABLE_CONFLICT',1;
        UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='EXPIRED'
          WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId
            AND FlowKind='APPLICATION_REGISTRATION' AND State='OPEN' AND ExpiresAtUtc<=@NowUtc;
        UPDATE o SET State='EXPIRED',UpdatedAtUtc=@NowUtc
          FROM MARVIRTUAL.ApplicationRegistrationOperations o JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId
          JOIN MARVIRTUAL.GuidedConversationLifecycle g ON g.ConversationId=v.ConversationId
          WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId
            AND g.FlowKind='APPLICATION_REGISTRATION' AND g.State='EXPIRED' AND o.State IN('CAPTURING','READY');
        SELECT @ViewId=ViewId,@ExistingConversation=ConversationId,@Current=IsCurrent FROM MARVIRTUAL.ApplicationRegistrationViews WITH(UPDLOCK,HOLDLOCK)
          WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND ClientViewNonce=@ClientViewNonce;
        IF @ViewId IS NULL AND EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND FlowKind='APPLICATION_REGISTRATION')
        BEGIN
            SELECT TOP(1) @ViewId=ViewId,@Current=IsCurrent FROM MARVIRTUAL.ApplicationRegistrationViews WITH(UPDLOCK,HOLDLOCK)
              WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND IsCurrent=1
              ORDER BY CreatedAtUtc DESC;
            IF @ViewId IS NOT NULL BEGIN SET @ExistingConversation=@ConversationId; SET @Replayed=1; END;
        END;
        IF @ViewId IS NOT NULL
        BEGIN
            IF @ExistingConversation<>@ConversationId THROW 51704,'FLOW_NOT_FOUND',1;
            SET @Replayed=1;
        END
        ELSE
        BEGIN
            UPDATE MARVIRTUAL.ApplicationRegistrationViews SET IsCurrent=0 WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND ConversationId=@ConversationId AND IsCurrent=1;
            UPDATE MARVIRTUAL.ApplicationRegistrationOperations SET State='EXPIRED',UpdatedAtUtc=@Now
              WHERE State IN('CAPTURING','READY') AND ViewId IN(SELECT ViewId FROM MARVIRTUAL.ApplicationRegistrationViews WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND ConversationId=@ConversationId);
            SET @ViewId=NEWID(); SET @Current=1;
            INSERT MARVIRTUAL.ApplicationRegistrationViews(ViewId,OperatorUserId,OperatorApplicationId,ConversationId,ClientViewNonce,IsCurrent)
              VALUES(@ViewId,@OperatorUserId,@OperatorApplicationId,@ConversationId,@ClientViewNonce,1);
            IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId)
              AND NOT EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationOperations o JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId)
            BEGIN
                DECLARE @Seq INT=ISNULL((SELECT MAX(Sequence) FROM MARVIRTUAL.ChatMessages WITH(UPDLOCK,HOLDLOCK) WHERE ConversationId=@ConversationId),0)+1;
                INSERT MARVIRTUAL.ChatMessages(ConversationId,Sequence,Role,Content,Intent)
                  VALUES(@ConversationId,@Seq,'user',N'Dar de alta una aplicación','application_registration'),(@ConversationId,@Seq+1,'assistant',N'¿Cómo se llama la aplicación?','application_registration');
            END;
        END;
        SELECT TOP(1) @OperationId=OperationId,@State=State,@Revision=Revision,@Name=Name,@Code=Code,
          @NameError=NameErrorCode,@CodeError=CodeErrorCode,@ResultApplicationId=ResultApplicationId
          FROM MARVIRTUAL.ApplicationRegistrationOperations WHERE ViewId=@ViewId ORDER BY CreatedAtUtc DESC;
        SET @Current=COALESCE((SELECT IsCurrent FROM MARVIRTUAL.ApplicationRegistrationViews WHERE ViewId=@ViewId),0);
        COMMIT TRANSACTION;
        GOTO ReturnSnapshot;
    END;

    IF @Action='CAPTURE'
    BEGIN
        IF @ConversationId IS NULL OR @ViewId IS NULL OR @ClientRequestId IS NULL OR @ClientRequestId='00000000-0000-0000-0000-000000000000' OR @Field NOT IN('name','code') OR @Value IS NULL OR LEN(@Value)>2000
          THROW 51701,'INVALID_REQUEST',1;
        BEGIN TRANSACTION;
        DECLARE @CaptureLock NVARCHAR(255)=N'FaroApplicationRegistration:Conversation:'+CONVERT(NVARCHAR(36),@OperatorUserId)+N':'+CONVERT(NVARCHAR(36),@OperatorApplicationId)+N':'+CONVERT(NVARCHAR(36),@ConversationId);
        EXEC @LockResult=sys.sp_getapplock @Resource=@CaptureLock,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
        IF @LockResult<0 THROW 51703,'RETRYABLE_CONFLICT',1;
        SELECT @Current=IsCurrent FROM MARVIRTUAL.ApplicationRegistrationViews WITH(UPDLOCK,HOLDLOCK)
          WHERE ViewId=@ViewId AND ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationViews WHERE ViewId=@ViewId AND ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId) THROW 51704,'FLOW_NOT_FOUND',1;
        IF EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle WITH(UPDLOCK,HOLDLOCK) WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND FlowKind='APPLICATION_REGISTRATION' AND State IN('OPEN','EXPIRED') AND (State='EXPIRED' OR ExpiresAtUtc<=@NowUtc))
        BEGIN
            UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='EXPIRED' WHERE ConversationId=@ConversationId AND FlowKind='APPLICATION_REGISTRATION' AND State='OPEN';
            UPDATE o SET State='EXPIRED',UpdatedAtUtc=@NowUtc FROM MARVIRTUAL.ApplicationRegistrationOperations o JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId AND o.State IN('CAPTURING','READY');
            SELECT TOP(1) @OperationId=OperationId,@Revision=Revision,@Name=Name,@Code=Code,@NameError=NameErrorCode,@CodeError=CodeErrorCode,@ResultApplicationId=ResultApplicationId FROM MARVIRTUAL.ApplicationRegistrationOperations WHERE ViewId=@ViewId ORDER BY CreatedAtUtc DESC;
            SET @State='EXPIRED'; COMMIT TRANSACTION; GOTO ReturnSnapshot;
        END;
        IF @Current=0 THROW 51706,'FLOW_NOT_CURRENT',1;
        SELECT TOP(1) @OperationId=OperationId,@State=State,@Revision=Revision,@Name=Name,@Code=Code,
          @NameError=NameErrorCode,@CodeError=CodeErrorCode,@ResultApplicationId=ResultApplicationId
          FROM MARVIRTUAL.ApplicationRegistrationOperations WITH(UPDLOCK,HOLDLOCK) WHERE ViewId=@ViewId ORDER BY CreatedAtUtc DESC;
        IF EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationOperations WHERE OperationId=@OperationId AND LastRequestId=@ClientRequestId)
        BEGIN SET @Replayed=1; COMMIT TRANSACTION; GOTO ReturnSnapshot; END;
        IF @OperationId IS NULL
        BEGIN
            IF @InputOperationId IS NOT NULL OR @Field<>'name' THROW 51707,'REVISION_CONFLICT',1;
            SET @OperationId=NEWID(); SET @Revision=1; SET @State='CAPTURING';
            INSERT MARVIRTUAL.ApplicationRegistrationOperations(OperationId,ViewId,Revision,State,LastRequestId)
              VALUES(@OperationId,@ViewId,@Revision,@State,@ClientRequestId);
        END
        ELSE
        BEGIN
            IF @InputOperationId IS NULL OR @InputOperationId<>@OperationId OR @ExpectedRevision IS NULL OR @ExpectedRevision<>@Revision OR @State NOT IN('CAPTURING','READY')
              THROW 51707,'REVISION_CONFLICT',1;
        END;

        DECLARE @Normalized NVARCHAR(MAX)=@Value,@FieldError VARCHAR(32)=NULL;
        IF NULLIF(LTRIM(RTRIM(@Normalized)),N'') IS NULL SET @FieldError='FIELD_REQUIRED';
        ELSE IF (@Field='name' AND DATALENGTH(@Normalized)>200) OR (@Field='code' AND DATALENGTH(@Normalized)>100) SET @FieldError='FIELD_TOO_LONG';
        IF @Field='name'
        BEGIN
            IF @FieldError IS NULL BEGIN SET @Name=CONVERT(NVARCHAR(100),@Normalized); SET @NameError=NULL; END ELSE SET @NameError=@FieldError;
        END
        ELSE
        BEGIN
            IF @Name IS NULL OR @NameError IS NOT NULL THROW 51707,'REVISION_CONFLICT',1;
            IF @FieldError IS NULL BEGIN SET @Code=CONVERT(NVARCHAR(50),@Normalized); SET @CodeError=NULL; END ELSE SET @CodeError=@FieldError;
        END;
        SET @State=CASE WHEN @Name IS NOT NULL AND @Code IS NOT NULL AND @NameError IS NULL AND @CodeError IS NULL THEN 'READY' ELSE 'CAPTURING' END;
        UPDATE MARVIRTUAL.ApplicationRegistrationOperations SET Name=@Name,Code=@Code,NameErrorCode=@NameError,CodeErrorCode=@CodeError,
          State=@State,Revision=CASE WHEN @InputOperationId IS NULL THEN Revision ELSE Revision+1 END,
          LastRequestId=@ClientRequestId,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
        SELECT @Revision=Revision FROM MARVIRTUAL.ApplicationRegistrationOperations WHERE OperationId=@OperationId;
        SET @Answer=CASE WHEN @FieldError='FIELD_REQUIRED' THEN IIF(@Field='name',N'El nombre es obligatorio. Escribe el nombre de la aplicación.',N'El código es obligatorio. Escribe el código de la aplicación.')
          WHEN @FieldError='FIELD_TOO_LONG' THEN IIF(@Field='name',N'El nombre admite hasta 100 unidades UTF-16. Corrígelo.',N'El código admite hasta 50 unidades UTF-16. Corrígelo.')
          WHEN @State='READY' THEN N'Vas a registrar '+@Name+N' con el código '+@Code+N'. ¿Confirmas el alta?'
          WHEN @Name IS NULL THEN N'¿Cómo se llama la aplicación?'
          ELSE N'¿Cuál es el código de la aplicación?' END;
        DECLARE @MessageSequence INT=ISNULL((SELECT MAX(Sequence) FROM MARVIRTUAL.ChatMessages WITH(UPDLOCK,HOLDLOCK) WHERE ConversationId=@ConversationId),0)+1;
        INSERT MARVIRTUAL.ChatMessages(ConversationId,Sequence,Role,Content,Intent)
          VALUES(@ConversationId,@MessageSequence,'user',@Value,'application_registration'),(@ConversationId,@MessageSequence+1,'assistant',@Answer,'application_registration');
        UPDATE MARVIRTUAL.ChatConversations SET UpdatedAt=@Now WHERE ConversationId=@ConversationId;
        COMMIT TRANSACTION;
        GOTO ReturnSnapshot;
    END;

    IF @Action='STATUS' OR @Action='CONFIRM'
    BEGIN
        IF @ConversationId IS NULL OR @ViewId IS NULL OR @OperationId IS NULL OR (@Action='CONFIRM' AND (@Revision IS NULL OR @Revision<1))
          THROW 51701,'INVALID_REQUEST',1;
        BEGIN TRANSACTION;
        DECLARE @ActionLock NVARCHAR(255)=N'FaroApplicationRegistration:Conversation:'+CONVERT(NVARCHAR(36),@OperatorUserId)+N':'+CONVERT(NVARCHAR(36),@OperatorApplicationId)+N':'+CONVERT(NVARCHAR(36),@ConversationId);
        EXEC @LockResult=sys.sp_getapplock @Resource=@ActionLock,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
        IF @LockResult<0 THROW 51703,'RETRYABLE_CONFLICT',1;
        IF @Action='STATUS' AND EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationCancellations WHERE ConversationId=@ConversationId)
        BEGIN
            IF EXISTS
            (
                SELECT 1
                FROM MARVIRTUAL.GuidedConversationLifecycle l WITH(UPDLOCK,HOLDLOCK)
                JOIN MARVIRTUAL.GuidedConversationCancellations c WITH(UPDLOCK,HOLDLOCK)
                  ON c.OperatorUserId=l.OperatorUserId AND c.OperatorApplicationId=l.OperatorApplicationId
                 AND c.ConversationId=l.ConversationId AND c.CancelRequestId=l.CancelRequestId
                WHERE l.ConversationId=@ConversationId AND l.OperatorUserId=@OperatorUserId
                  AND l.OperatorApplicationId=@OperatorApplicationId AND l.FlowKind='APPLICATION_REGISTRATION'
                  AND l.State='CANCELLED' AND c.OperationId=@OperationId
                  AND c.ResultState IN('CANCELLED_AND_DELETED','CANCELLED_PRESERVED')
            )
            BEGIN
                SET @State='CANCELLED'; SET @Revision=NULL; SET @Name=NULL; SET @Code=NULL;
                SET @NameError=NULL; SET @CodeError=NULL; SET @ResultApplicationId=NULL; SET @Current=0; SET @Replayed=0;
                COMMIT TRANSACTION; GOTO ReturnSnapshot;
            END;
            THROW 51704,'FLOW_NOT_FOUND',1;
        END;        SELECT @Current=IsCurrent FROM MARVIRTUAL.ApplicationRegistrationViews WITH(UPDLOCK,HOLDLOCK)
          WHERE ViewId=@ViewId AND ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationViews WHERE ViewId=@ViewId AND ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId) THROW 51704,'FLOW_NOT_FOUND',1;
        SELECT @State=State,@Revision=Revision,@Name=Name,@Code=Code,@NameError=NameErrorCode,@CodeError=CodeErrorCode,@ResultApplicationId=ResultApplicationId
          FROM MARVIRTUAL.ApplicationRegistrationOperations WITH(UPDLOCK,HOLDLOCK) WHERE OperationId=@OperationId AND ViewId=@ViewId;
        IF @State IS NULL THROW 51704,'FLOW_NOT_FOUND',1;
        IF EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle WITH(UPDLOCK,HOLDLOCK) WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND FlowKind='APPLICATION_REGISTRATION' AND State IN('OPEN','EXPIRED') AND (State='EXPIRED' OR ExpiresAtUtc<=@NowUtc))
        BEGIN
            UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='EXPIRED' WHERE ConversationId=@ConversationId AND FlowKind='APPLICATION_REGISTRATION' AND State='OPEN';
            UPDATE MARVIRTUAL.ApplicationRegistrationOperations SET State='EXPIRED',UpdatedAtUtc=@NowUtc WHERE OperationId=@OperationId AND State IN('CAPTURING','READY');
            SET @State='EXPIRED'; COMMIT TRANSACTION; GOTO ReturnSnapshot;
        END;
        IF @Action='CONFIRM'
        BEGIN
            IF @State='COMMITTED' BEGIN SET @Replayed=1; COMMIT TRANSACTION; GOTO ReturnSnapshot; END;
            IF @Current=0 OR @State NOT IN('READY') THROW 51707,'REVISION_CONFLICT',1;
            IF @ExpectedRevision IS NULL OR @Revision<>@ExpectedRevision THROW 51707,'REVISION_CONFLICT',1;
            IF @NameError IS NOT NULL OR @CodeError IS NOT NULL THROW 51707,'REVISION_CONFLICT',1;
            DECLARE @CreatedApplicationId UNIQUEIDENTIFIER,@CodeExists BIT=0;
            EXEC security.Application_Create @OperatorUserId=@OperatorUserId,@OperatorApplicationId=@OperatorApplicationId,
              @Code=@Code,@Name=@Name,@ApplicationId=@CreatedApplicationId OUTPUT,@CodeAlreadyExists=@CodeExists OUTPUT;
            IF @CodeExists=1
            BEGIN
                SET @CodeError='CODE_ALREADY_EXISTS';
                UPDATE MARVIRTUAL.ApplicationRegistrationOperations SET CodeErrorCode=@CodeError,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
                COMMIT TRANSACTION; GOTO ReturnSnapshot;
            END;
            UPDATE MARVIRTUAL.ApplicationRegistrationOperations SET State='COMMITTED',ResultApplicationId=@CreatedApplicationId,
              CodeErrorCode=NULL,UpdatedAtUtc=@Now WHERE OperationId=@OperationId;
            UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='COMMITTED' WHERE ConversationId=@ConversationId AND State='OPEN';
            SET @State='COMMITTED'; SET @ResultApplicationId=@CreatedApplicationId; SET @Replayed=0;
            DECLARE @SuccessSequence INT=ISNULL((SELECT MAX(Sequence) FROM MARVIRTUAL.ChatMessages WITH(UPDLOCK,HOLDLOCK) WHERE ConversationId=@ConversationId),0)+1;
            INSERT MARVIRTUAL.ChatMessages(ConversationId,Sequence,Role,Content,Intent)
              VALUES(@ConversationId,@SuccessSequence,'assistant',N'Aplicación '+@Name+N' ('+@Code+N') registrada.','application_registration');
            UPDATE MARVIRTUAL.ChatConversations SET UpdatedAt=@Now WHERE ConversationId=@ConversationId;
        END;
        COMMIT TRANSACTION;
        GOTO ReturnSnapshot;
    END;

    THROW 51701,'INVALID_REQUEST',1;

ReturnSnapshot:
    SELECT @ConversationId AS ConversationId,@ViewId AS ViewId,@OperationId AS OperationId,@Revision AS Revision,
      @State AS State,@Name AS Name,@Code AS Code,@ResultApplicationId AS ResultApplicationId,
      @NameError AS NameErrorCode,@CodeError AS CodeErrorCode,CONVERT(BIT,COALESCE(@Current,0)) AS IsCurrent,@Replayed AS Replayed;
END;
GO
