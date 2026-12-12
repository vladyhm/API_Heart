SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev'
BEGIN
    ;THROW 51930, 'SPEC005: ejecutar sólo en MarVirtualDb_Dev.', 1;
END;
GO
IF OBJECT_ID(N'MARVIRTUAL.Chat_QueryUserAccess', N'P') IS NOT NULL
    DROP PROCEDURE MARVIRTUAL.Chat_QueryUserAccess;
GO
