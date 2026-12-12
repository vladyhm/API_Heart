SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'MarVirtualDb_Dev' AND NOT (CONVERT(INT,SERVERPROPERTY('IsLocalDB'))=1 AND DB_NAME() LIKE N'FaroSpec009[_]%')
    THROW 51900,'SPEC009: destino no autorizado. Use MarVirtualDb_Dev tras preflight o LocalDB FaroSpec009_<guid>.',1;
IF OBJECT_ID(N'MARVIRTUAL.ChatConversations',N'U') IS NULL OR OBJECT_ID(N'MARVIRTUAL.ChatMessages',N'U') IS NULL
    THROW 51900,'SPEC009: el esquema de conversaciones vigente no existe.',1;
IF SCHEMA_ID(N'MARVIRTUAL') IS NULL THROW 51900,'SPEC009: falta el esquema MARVIRTUAL.',1;
GO
IF OBJECT_ID(N'MARVIRTUAL.GuidedConversationLifecycle',N'U') IS NULL
BEGIN
    CREATE TABLE MARVIRTUAL.GuidedConversationLifecycle
    (
        ConversationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_GuidedConversationLifecycle PRIMARY KEY,
        GuidedFlowId UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_GuidedConversationLifecycle_GuidedFlowId DEFAULT NEWSEQUENTIALID(),
        OperatorUserId UNIQUEIDENTIFIER NOT NULL,
        OperatorApplicationId UNIQUEIDENTIFIER NOT NULL,
        FlowKind VARCHAR(40) NOT NULL,
        CreationRequestId UNIQUEIDENTIFIER NOT NULL,
        State VARCHAR(16) NOT NULL CONSTRAINT DF_GuidedConversationLifecycle_State DEFAULT('OPEN'),
        CreatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_GuidedConversationLifecycle_Created DEFAULT SYSUTCDATETIME(),
        ExpiresAtUtc DATETIME2(7) NOT NULL,
        CancelRequestId UNIQUEIDENTIFIER NULL,
        CONSTRAINT UQ_GuidedConversationLifecycle_Request UNIQUE(OperatorUserId,OperatorApplicationId,FlowKind,CreationRequestId),
        CONSTRAINT CK_GuidedConversationLifecycle_Flow CHECK(FlowKind IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION')),
        CONSTRAINT CK_GuidedConversationLifecycle_State CHECK(State IN('OPEN','CANCELLED','COMMITTED','EXPIRED'))
    );
END;
IF COL_LENGTH(N'MARVIRTUAL.GuidedConversationLifecycle',N'GuidedFlowId') IS NULL
    ALTER TABLE MARVIRTUAL.GuidedConversationLifecycle ADD GuidedFlowId UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_GuidedConversationLifecycle_GuidedFlowId DEFAULT NEWSEQUENTIALID();
GO
IF OBJECT_ID(N'MARVIRTUAL.GuidedConversationCancellations',N'U') IS NULL
BEGIN
    CREATE TABLE MARVIRTUAL.GuidedConversationCancellations
    (
        OperatorUserId UNIQUEIDENTIFIER NOT NULL,
        OperatorApplicationId UNIQUEIDENTIFIER NOT NULL,
        CancelRequestId UNIQUEIDENTIFIER NOT NULL,
        ConversationId UNIQUEIDENTIFIER NOT NULL,
        OperationId UNIQUEIDENTIFIER NULL,
        ResultState VARCHAR(32) NOT NULL,
        CreatedAtUtc DATETIME2(7) NOT NULL CONSTRAINT DF_GuidedConversationCancellations_Created DEFAULT SYSUTCDATETIME(),
        CONSTRAINT PK_GuidedConversationCancellations PRIMARY KEY(OperatorUserId,OperatorApplicationId,CancelRequestId),
        CONSTRAINT CK_GuidedConversationCancellations_Result CHECK(ResultState IN('CANCELLED_AND_DELETED','CANCELLED_PRESERVED'))
    );
END;
IF COL_LENGTH(N'MARVIRTUAL.GuidedConversationCancellations',N'OperationId') IS NULL
    ALTER TABLE MARVIRTUAL.GuidedConversationCancellations ADD OperationId UNIQUEIDENTIFIER NULL;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'MARVIRTUAL.GuidedConversationCancellations') AND name=N'IX_GuidedConversationCancellations_ConversationStatus')
    CREATE NONCLUSTERED INDEX IX_GuidedConversationCancellations_ConversationStatus
      ON MARVIRTUAL.GuidedConversationCancellations(ConversationId,OperatorUserId,OperatorApplicationId)
      INCLUDE(OperationId,ResultState);
GO
CREATE OR ALTER PROCEDURE MARVIRTUAL.Chat_GuidedConversationLifecycle
    @Action VARCHAR(12),
    @OperatorUserId UNIQUEIDENTIFIER,
    @OperatorApplicationId UNIQUEIDENTIFIER,
    @FlowKind VARCHAR(40)=NULL,
    @CreationRequestId UNIQUEIDENTIFIER=NULL,
    @ConversationId UNIQUEIDENTIFIER=NULL,
    @CancelRequestId UNIQUEIDENTIFIER=NULL,
    @NowUtc DATETIME2(7)=NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET @NowUtc=COALESCE(@NowUtc,SYSUTCDATETIME());
    IF @Action NOT IN('OPEN','CANCEL') THROW 51701,'INVALID_REQUEST',1;
    EXEC MARVIRTUAL.Chat_AssertFaroAdmin @OperatorUserId,@OperatorApplicationId;

    IF @Action='OPEN'
    BEGIN
        IF @FlowKind IS NULL OR @CreationRequestId IS NULL OR @CreationRequestId='00000000-0000-0000-0000-000000000000' THROW 51701,'INVALID_REQUEST',1;
        IF @FlowKind NOT IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION') THROW 51708,'UNSUPPORTED_FLOW',1;
        DECLARE @Command NVARCHAR(120),@Prompt NVARCHAR(2000),@OpenedConversation UNIQUEIDENTIFIER,@GuidedFlowId UNIQUEIDENTIFIER,
          @OpenState VARCHAR(16),@Replayed BIT=0,@Lock INT,@ViewId UNIQUEIDENTIFIER,@OperationId UNIQUEIDENTIFIER,
          @ProposalState VARCHAR(16),@Name NVARCHAR(100),@Code NVARCHAR(50),@Revision INT,@ActiveStep VARCHAR(16),
          @IsCurrent BIT=0,@CommandMessageId BIGINT,@QuestionMessageId BIGINT;
        SET @Command=CASE @FlowKind WHEN 'APPLICATION_REGISTRATION' THEN N'Dar de alta una aplicación' ELSE N'Dar de alta una compañía' END;
        SET @Prompt=CASE @FlowKind WHEN 'APPLICATION_REGISTRATION' THEN N'¿Cómo se llama la aplicación?' ELSE N'¿Cuál es el código y el nombre de la compañía?' END;
        BEGIN TRANSACTION;
        DECLARE @OpenResource NVARCHAR(255)=N'FaroGuidedOpen:'+CONVERT(NVARCHAR(36),@OperatorUserId)+N':'+CONVERT(NVARCHAR(36),@OperatorApplicationId)+N':'+@FlowKind+N':'+CONVERT(NVARCHAR(36),@CreationRequestId);
        EXEC @Lock=sys.sp_getapplock @Resource=@OpenResource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
        IF @Lock<0 THROW 51703,'RETRYABLE_CONFLICT',1;
        SELECT @OpenedConversation=ConversationId,@GuidedFlowId=GuidedFlowId,@OpenState=State
          FROM MARVIRTUAL.GuidedConversationLifecycle WITH(UPDLOCK,HOLDLOCK)
          WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND FlowKind=@FlowKind AND CreationRequestId=@CreationRequestId;
        IF @OpenedConversation IS NOT NULL
        BEGIN
            IF @OpenState='CANCELLED' THROW 51706,'FLOW_NOT_CURRENT',1;
            SET @Replayed=1;
        END
        ELSE
        BEGIN
            DECLARE @NewConversation TABLE(ConversationId UNIQUEIDENTIFIER);
            INSERT MARVIRTUAL.ChatConversations(OwnerUserId,OwnerApplicationId,Title)
              OUTPUT inserted.ConversationId INTO @NewConversation VALUES(@OperatorUserId,@OperatorApplicationId,LEFT(@Command,120));
            SELECT @OpenedConversation=ConversationId FROM @NewConversation;
            INSERT MARVIRTUAL.ChatMessages(ConversationId,Sequence,Role,Content,Intent)
              VALUES(@OpenedConversation,1,'user',@Command,@FlowKind),(@OpenedConversation,2,'assistant',@Prompt,@FlowKind);
            INSERT MARVIRTUAL.GuidedConversationLifecycle(ConversationId,OperatorUserId,OperatorApplicationId,FlowKind,CreationRequestId,CreatedAtUtc,ExpiresAtUtc)
              VALUES(@OpenedConversation,@OperatorUserId,@OperatorApplicationId,@FlowKind,@CreationRequestId,@NowUtc,DATEADD(HOUR,24,@NowUtc));
            SELECT @GuidedFlowId=GuidedFlowId FROM MARVIRTUAL.GuidedConversationLifecycle WHERE ConversationId=@OpenedConversation;
            SET @OpenState='OPEN';
            IF @FlowKind='APPLICATION_REGISTRATION'
            BEGIN
                SET @ViewId=NEWID();
                INSERT MARVIRTUAL.ApplicationRegistrationViews(ViewId,OperatorUserId,OperatorApplicationId,ConversationId,ClientViewNonce,IsCurrent)
                  VALUES(@ViewId,@OperatorUserId,@OperatorApplicationId,@OpenedConversation,@CreationRequestId,1);
                SET @IsCurrent=1;
            END
            ELSE IF @FlowKind='COMPANY_REGISTRATION'
            BEGIN
                SET @ViewId=NEWID();
                INSERT MARVIRTUAL.CompanyRegistrationViews(ViewId,OperatorUserId,OperatorApplicationId,ConversationId,ClientViewNonce,IsCurrent)
                  VALUES(@ViewId,@OperatorUserId,@OperatorApplicationId,@OpenedConversation,@CreationRequestId,1);
                SET @IsCurrent=1;
            END;
            UPDATE MARVIRTUAL.ChatConversations SET UpdatedAt=@NowUtc WHERE ConversationId=@OpenedConversation;
        END;
        IF @FlowKind IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION')
        BEGIN
            IF EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle WITH(UPDLOCK,HOLDLOCK)
              WHERE ConversationId=@OpenedConversation AND State IN('OPEN','EXPIRED') AND ExpiresAtUtc<=@NowUtc)
            BEGIN
                UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='EXPIRED'
                  WHERE ConversationId=@OpenedConversation AND State='OPEN' AND ExpiresAtUtc<=@NowUtc;
                IF @FlowKind='APPLICATION_REGISTRATION'
                    UPDATE o SET State='EXPIRED',UpdatedAtUtc=@NowUtc
                      FROM MARVIRTUAL.ApplicationRegistrationOperations o
                      JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId
                      WHERE v.ConversationId=@OpenedConversation AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId
                        AND o.State IN('CAPTURING','READY');
                ELSE
                    UPDATE o SET State='EXPIRED',UpdatedAtUtc=@NowUtc
                      FROM MARVIRTUAL.CompanyRegistrationOperations o
                      JOIN MARVIRTUAL.CompanyRegistrationViews v ON v.ViewId=o.ViewId
                      WHERE v.ConversationId=@OpenedConversation AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId
                        AND o.State IN('CAPTURING','READY');
            END;
            SELECT @OpenState=State FROM MARVIRTUAL.GuidedConversationLifecycle WHERE ConversationId=@OpenedConversation;
            IF @FlowKind='APPLICATION_REGISTRATION'
                SELECT TOP(1) @ViewId=v.ViewId,@IsCurrent=v.IsCurrent,@OperationId=o.OperationId,@ProposalState=o.State,
                  @Revision=o.Revision,@Name=o.Name,@Code=o.Code
                  FROM MARVIRTUAL.ApplicationRegistrationViews v LEFT JOIN MARVIRTUAL.ApplicationRegistrationOperations o ON o.ViewId=v.ViewId
                  WHERE v.ConversationId=@OpenedConversation AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId
                  ORDER BY v.IsCurrent DESC,v.CreatedAtUtc DESC,o.CreatedAtUtc DESC;
            ELSE
                SELECT TOP(1) @ViewId=v.ViewId,@IsCurrent=v.IsCurrent,@OperationId=o.OperationId,@ProposalState=o.State,
                  @Revision=o.Revision,@Name=o.Name,@Code=o.Code
                  FROM MARVIRTUAL.CompanyRegistrationViews v LEFT JOIN MARVIRTUAL.CompanyRegistrationOperations o ON o.ViewId=v.ViewId
                  WHERE v.ConversationId=@OpenedConversation AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId
                  ORDER BY v.IsCurrent DESC,v.CreatedAtUtc DESC,o.CreatedAtUtc DESC;
        END;        SET @ActiveStep=CASE WHEN @OpenState='EXPIRED' THEN 'EXPIRED' WHEN @OpenState='COMMITTED' THEN 'DONE'
          WHEN @ProposalState='READY' THEN 'REVIEW' WHEN @Name IS NOT NULL THEN 'CODE'
          WHEN @FlowKind='COMPANY_REGISTRATION' THEN 'CODE_NAME' ELSE 'NAME' END;
        SELECT @CommandMessageId=MessageId,@Command=Content FROM MARVIRTUAL.ChatMessages
          WHERE ConversationId=@OpenedConversation AND Sequence=1 AND Role='user';
        SELECT @QuestionMessageId=MessageId,@Prompt=Content FROM MARVIRTUAL.ChatMessages
          WHERE ConversationId=@OpenedConversation AND Sequence=2 AND Role='assistant';
        COMMIT TRANSACTION;
        SELECT @OpenedConversation AS ConversationId,@GuidedFlowId AS GuidedFlowId,@FlowKind AS FlowKind,@OpenState AS State,
          @ActiveStep AS ActiveStep,@Revision AS Revision,@ViewId AS ViewId,@OperationId AS OperationId,
          CASE WHEN @OpenState='EXPIRED' THEN 'EXPIRED' WHEN @OpenState='COMMITTED' THEN 'COMMITTED' ELSE COALESCE(@ProposalState,CASE WHEN @FlowKind IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION') THEN 'CAPTURING' END) END AS ProposalState,
          @Name AS Name,@Code AS Code,CONVERT(BIT,CASE WHEN @ProposalState='READY' AND @IsCurrent=1 AND @OpenState='OPEN' THEN 1 ELSE 0 END) AS CanConfirm,
          @IsCurrent AS IsCurrent,@CommandMessageId AS CommandMessageId,@Command AS CommandText,
          @QuestionMessageId AS QuestionMessageId,@Prompt AS QuestionText,@Replayed AS Replayed;
        RETURN;
    END;

    IF @ConversationId IS NULL OR @CancelRequestId IS NULL OR @ConversationId='00000000-0000-0000-0000-000000000000' OR @CancelRequestId='00000000-0000-0000-0000-000000000000'
        THROW 51701,'INVALID_REQUEST',1;
    DECLARE @PriorResult VARCHAR(32),@Result VARCHAR(32),@MarkerState VARCHAR(16),@MarkerOwner UNIQUEIDENTIFIER,@MarkerApp UNIQUEIDENTIFIER,@MarkerFlow VARCHAR(40),@CancelLock INT,@ActiveOperationId UNIQUEIDENTIFIER;
    SELECT @PriorResult=ResultState FROM MARVIRTUAL.GuidedConversationCancellations
      WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND CancelRequestId=@CancelRequestId;
    IF @PriorResult IS NOT NULL
    BEGIN SELECT @PriorResult AS State,CONVERT(BIT,1) AS Replayed; RETURN; END;
    BEGIN TRANSACTION;
    DECLARE @CancelResource NVARCHAR(255)=N'FaroGuidedCancel:'+CONVERT(NVARCHAR(36),@OperatorUserId)+N':'+CONVERT(NVARCHAR(36),@OperatorApplicationId)+N':'+CONVERT(NVARCHAR(36),@ConversationId);
    EXEC @CancelLock=sys.sp_getapplock @Resource=@CancelResource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
    IF @CancelLock<0 THROW 51703,'RETRYABLE_CONFLICT',1;
    SELECT @PriorResult=ResultState FROM MARVIRTUAL.GuidedConversationCancellations WITH(UPDLOCK,HOLDLOCK)
      WHERE OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId AND CancelRequestId=@CancelRequestId;
    IF @PriorResult IS NOT NULL
    BEGIN COMMIT TRANSACTION; SELECT @PriorResult AS State,CONVERT(BIT,1) AS Replayed; RETURN; END;
    IF NOT EXISTS(SELECT 1 FROM MARVIRTUAL.ChatConversations WITH(UPDLOCK,HOLDLOCK)
      WHERE ConversationId=@ConversationId AND OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId)
      THROW 51704,'FLOW_NOT_FOUND',1;
    SELECT @MarkerState=State,@MarkerOwner=OperatorUserId,@MarkerApp=OperatorApplicationId,@MarkerFlow=FlowKind
      FROM MARVIRTUAL.GuidedConversationLifecycle WITH(UPDLOCK,HOLDLOCK) WHERE ConversationId=@ConversationId;
    IF @MarkerState IS NOT NULL AND (@MarkerOwner<>@OperatorUserId OR @MarkerApp<>@OperatorApplicationId)
      THROW 51704,'FLOW_NOT_FOUND',1;
    IF @MarkerState='COMMITTED'
       OR (@MarkerFlow='APPLICATION_REGISTRATION' AND EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationOperations o JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId AND o.State='COMMITTED'))
       OR (@MarkerFlow='COMPANY_REGISTRATION' AND EXISTS(SELECT 1 FROM MARVIRTUAL.CompanyRegistrationOperations o JOIN MARVIRTUAL.CompanyRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId AND o.State='COMMITTED'))
    BEGIN ROLLBACK TRANSACTION; SELECT CAST('ALREADY_COMMITTED' AS VARCHAR(32)) AS State,CONVERT(BIT,0) AS Replayed; RETURN; END;
    IF @MarkerState='OPEN' AND @MarkerFlow IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION') AND EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle WHERE ConversationId=@ConversationId AND ExpiresAtUtc<=@NowUtc)
    BEGIN
        UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='EXPIRED' WHERE ConversationId=@ConversationId AND State='OPEN';
        IF @MarkerFlow='APPLICATION_REGISTRATION'
            UPDATE o SET State='EXPIRED',UpdatedAtUtc=@NowUtc FROM MARVIRTUAL.ApplicationRegistrationOperations o JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND o.State IN('CAPTURING','READY');
        ELSE
            UPDATE o SET State='EXPIRED',UpdatedAtUtc=@NowUtc FROM MARVIRTUAL.CompanyRegistrationOperations o JOIN MARVIRTUAL.CompanyRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND o.State IN('CAPTURING','READY');
        SET @MarkerState='EXPIRED';
    END;
    IF @MarkerState='OPEN'
    BEGIN
        IF (@MarkerFlow='APPLICATION_REGISTRATION' AND EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationOperations o JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId AND o.State='COMMITTED'))
          OR (@MarkerFlow='COMPANY_REGISTRATION' AND EXISTS(SELECT 1 FROM MARVIRTUAL.CompanyRegistrationOperations o JOIN MARVIRTUAL.CompanyRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId AND o.State='COMMITTED'))
        BEGIN ROLLBACK TRANSACTION; SELECT CAST('ALREADY_COMMITTED' AS VARCHAR(32)) AS State,CONVERT(BIT,0) AS Replayed; RETURN; END;
    END
    ELSE
    BEGIN
        SELECT TOP(1) @MarkerFlow=FlowKind FROM
        (
            SELECT CAST('APPLICATION_REGISTRATION' AS VARCHAR(40)) AS FlowKind,COALESCE(o.UpdatedAtUtc,v.CreatedAtUtc) AS LastActivity
              FROM MARVIRTUAL.ApplicationRegistrationViews v LEFT JOIN MARVIRTUAL.ApplicationRegistrationOperations o ON o.ViewId=v.ViewId AND o.State IN('CAPTURING','READY')
             WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId AND v.IsCurrent=1
            UNION ALL
            SELECT CAST('COMPANY_REGISTRATION' AS VARCHAR(40)),COALESCE(o.UpdatedAtUtc,v.CreatedAtUtc)
              FROM MARVIRTUAL.CompanyRegistrationViews v LEFT JOIN MARVIRTUAL.CompanyRegistrationOperations o ON o.ViewId=v.ViewId AND o.State IN('CAPTURING','READY')
             WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId AND v.IsCurrent=1
        ) AS activeFlow
        ORDER BY LastActivity DESC,FlowKind;
        IF @MarkerFlow IS NULL THROW 51704,'FLOW_NOT_FOUND',1;
    END;

    IF @MarkerFlow='APPLICATION_REGISTRATION'
        SELECT TOP(1) @ActiveOperationId=o.OperationId
        FROM MARVIRTUAL.ApplicationRegistrationOperations o WITH(UPDLOCK,HOLDLOCK)
        JOIN MARVIRTUAL.ApplicationRegistrationViews v WITH(UPDLOCK,HOLDLOCK) ON v.ViewId=o.ViewId
        WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId
          AND v.IsCurrent=1 AND o.State IN('CAPTURING','READY','EXPIRED')
        ORDER BY o.UpdatedAtUtc DESC,o.CreatedAtUtc DESC,o.OperationId;
    ELSE IF @MarkerFlow='COMPANY_REGISTRATION'
        SELECT TOP(1) @ActiveOperationId=o.OperationId
        FROM MARVIRTUAL.CompanyRegistrationOperations o WITH(UPDLOCK,HOLDLOCK)
        JOIN MARVIRTUAL.CompanyRegistrationViews v WITH(UPDLOCK,HOLDLOCK) ON v.ViewId=o.ViewId
        WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId
          AND v.IsCurrent=1 AND o.State IN('CAPTURING','READY','EXPIRED')
        ORDER BY o.UpdatedAtUtc DESC,o.CreatedAtUtc DESC,o.OperationId;

    IF @MarkerFlow='COMPANY_REGISTRATION'
    BEGIN
        UPDATE MARVIRTUAL.CompanyRegistrationOperations SET State='CANCELLED',Code=NULL,Name=NULL,CodeErrorCode=NULL,NameErrorCode=NULL,UpdatedAtUtc=SYSUTCDATETIME()
          WHERE State IN('CAPTURING','READY','EXPIRED') AND ViewId IN(SELECT ViewId FROM MARVIRTUAL.CompanyRegistrationViews WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId);
        UPDATE MARVIRTUAL.CompanyRegistrationViews SET IsCurrent=0 WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
    END
    ELSE IF @MarkerFlow='APPLICATION_REGISTRATION'
    BEGIN
        UPDATE MARVIRTUAL.ApplicationRegistrationOperations SET State='CANCELLED',Name=NULL,Code=NULL,NameErrorCode=NULL,CodeErrorCode=NULL,UpdatedAtUtc=SYSUTCDATETIME()
          WHERE State IN('CAPTURING','READY','EXPIRED') AND ViewId IN(SELECT ViewId FROM MARVIRTUAL.ApplicationRegistrationViews WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId);
        UPDATE MARVIRTUAL.ApplicationRegistrationViews SET IsCurrent=0 WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
    END
    ELSE THROW 51704,'FLOW_NOT_FOUND',1;

    IF @MarkerState='OPEN' OR (@MarkerFlow IN('APPLICATION_REGISTRATION','COMPANY_REGISTRATION') AND @MarkerState='EXPIRED')
    BEGIN
        UPDATE MARVIRTUAL.GuidedConversationLifecycle SET State='CANCELLED',CancelRequestId=@CancelRequestId WHERE ConversationId=@ConversationId;
        IF @MarkerFlow='APPLICATION_REGISTRATION'
        BEGIN
            DELETE o FROM MARVIRTUAL.ApplicationRegistrationOperations o JOIN MARVIRTUAL.ApplicationRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId;
            DELETE MARVIRTUAL.ApplicationRegistrationViews WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        END
        ELSE IF @MarkerFlow='COMPANY_REGISTRATION'
        BEGIN
            DELETE o FROM MARVIRTUAL.CompanyRegistrationOperations o JOIN MARVIRTUAL.CompanyRegistrationViews v ON v.ViewId=o.ViewId WHERE v.ConversationId=@ConversationId AND v.OperatorUserId=@OperatorUserId AND v.OperatorApplicationId=@OperatorApplicationId;
            DELETE MARVIRTUAL.CompanyRegistrationViews WHERE ConversationId=@ConversationId AND OperatorUserId=@OperatorUserId AND OperatorApplicationId=@OperatorApplicationId;
        END;
        DELETE MARVIRTUAL.ChatConversations WHERE ConversationId=@ConversationId AND OwnerUserId=@OperatorUserId AND OwnerApplicationId=@OperatorApplicationId;
        SET @Result='CANCELLED_AND_DELETED';
    END
    ELSE SET @Result='CANCELLED_PRESERVED';
    INSERT MARVIRTUAL.GuidedConversationCancellations(OperatorUserId,OperatorApplicationId,CancelRequestId,ConversationId,OperationId,ResultState)
      VALUES(@OperatorUserId,@OperatorApplicationId,@CancelRequestId,@ConversationId,@ActiveOperationId,@Result);
    COMMIT TRANSACTION;
    SELECT @Result AS State,CONVERT(BIT,0) AS Replayed;
END;
GO
