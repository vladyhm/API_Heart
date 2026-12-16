SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME() <> N'MarVirtualDb_Dev'
    THROW 51130, 'SPEC011: rollback únicamente en MarVirtualDb_Dev.', 1;
IF OBJECT_ID(N'MARVIRTUAL.RoleRegistrationOperations',N'U') IS NOT NULL
   AND EXISTS(SELECT 1 FROM MARVIRTUAL.RoleRegistrationOperations)
    THROW 51131, 'SPEC011: rollback detenido; operaciones Role presentes. Deben conciliarse y limpiarse exactamente primero.', 1;
DROP PROCEDURE IF EXISTS MARVIRTUAL.Chat_RoleRegistration;
IF OBJECT_ID(N'MARVIRTUAL.RoleRegistrationOperations',N'U') IS NOT NULL
    DROP TABLE MARVIRTUAL.RoleRegistrationOperations;
GO
