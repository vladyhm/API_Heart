SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev' THROW 51220, 'SPEC012: rollback permitido únicamente en MarVirtualDb_Dev.', 1;
IF OBJECT_ID(N'MARVIRTUAL.Chat_UserRegistration',N'P') IS NOT NULL DROP PROCEDURE MARVIRTUAL.Chat_UserRegistration;
IF OBJECT_ID(N'MARVIRTUAL.UserRegistrationOperations',N'U') IS NOT NULL DROP TABLE MARVIRTUAL.UserRegistrationOperations;
