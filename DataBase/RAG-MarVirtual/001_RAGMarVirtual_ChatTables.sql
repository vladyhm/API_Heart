SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev'
BEGIN
    ;THROW 51600, 'SPEC004: ejecutar únicamente en MarVirtualDb_Dev.', 1;
END;
GO
IF SCHEMA_ID(N'MARVIRTUAL') IS NULL
    EXEC(N'CREATE SCHEMA [MARVIRTUAL] AUTHORIZATION [dbo]');
GO
IF OBJECT_ID(N'MARVIRTUAL.ChatConversations', N'U') IS NULL
BEGIN
    CREATE TABLE [MARVIRTUAL].[ChatConversations]
    (
        ConversationId UNIQUEIDENTIFIER NOT NULL CONSTRAINT DF_MARVIRTUAL_ChatConversations_Id DEFAULT (NEWSEQUENTIALID()),
        OwnerUserId UNIQUEIDENTIFIER NOT NULL,
        OwnerApplicationId UNIQUEIDENTIFIER NOT NULL,
        Title NVARCHAR(120) NOT NULL,
        CreatedAt DATETIME2(7) NOT NULL CONSTRAINT DF_MARVIRTUAL_ChatConversations_CreatedAt DEFAULT (SYSUTCDATETIME()),
        UpdatedAt DATETIME2(7) NOT NULL CONSTRAINT DF_MARVIRTUAL_ChatConversations_UpdatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_MARVIRTUAL_ChatConversations PRIMARY KEY CLUSTERED (ConversationId),
        CONSTRAINT FK_MARVIRTUAL_ChatConversations_Users FOREIGN KEY (OwnerUserId) REFERENCES security.Users(Id),
        CONSTRAINT FK_MARVIRTUAL_ChatConversations_Applications FOREIGN KEY (OwnerApplicationId) REFERENCES security.Applications(Id)
    );
    CREATE NONCLUSTERED INDEX IX_MARVIRTUAL_ChatConversations_Owner_Updated
        ON MARVIRTUAL.ChatConversations (OwnerUserId, OwnerApplicationId, UpdatedAt DESC)
        INCLUDE (Title, CreatedAt);
END;
GO
IF OBJECT_ID(N'MARVIRTUAL.ChatMessages', N'U') IS NULL
BEGIN
    CREATE TABLE MARVIRTUAL.ChatMessages
    (
        MessageId BIGINT IDENTITY(1,1) NOT NULL,
        ConversationId UNIQUEIDENTIFIER NOT NULL,
        Sequence INT NOT NULL,
        Role VARCHAR(12) NOT NULL,
        Content NVARCHAR(MAX) NOT NULL,
        Intent VARCHAR(32) NULL,
        CreatedAt DATETIME2(7) NOT NULL CONSTRAINT DF_MARVIRTUAL_ChatMessages_CreatedAt DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT PK_MARVIRTUAL_ChatMessages PRIMARY KEY CLUSTERED (MessageId),
        CONSTRAINT FK_MARVIRTUAL_ChatMessages_Conversations FOREIGN KEY (ConversationId)
            REFERENCES MARVIRTUAL.ChatConversations(ConversationId) ON DELETE CASCADE,
        CONSTRAINT UQ_MARVIRTUAL_ChatMessages_Conversation_Sequence UNIQUE (ConversationId, Sequence),
        CONSTRAINT CK_MARVIRTUAL_ChatMessages_Role CHECK (Role IN ('user','assistant'))
    );
    CREATE NONCLUSTERED INDEX IX_MARVIRTUAL_ChatMessages_Conversation_Sequence
        ON MARVIRTUAL.ChatMessages (ConversationId, Sequence)
        INCLUDE (Role, CreatedAt);
END;
GO
