SET NOCOUNT ON;
SET XACT_ABORT ON;
IF DB_NAME()<>N'MarVirtualDb_Dev' AND NOT (CONVERT(INT,SERVERPROPERTY('IsLocalDB'))=1 AND DB_NAME() LIKE N'FaroSpec009[_]%')
    THROW 51900,'SPEC009 rollback: destino no autorizado.',1;
BEGIN TRANSACTION;
DECLARE @LockResult INT;
EXEC @LockResult=sys.sp_getapplock @Resource=N'SPEC009:Rollback',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
IF @LockResult<0 THROW 51903,'SPEC009 rollback: no fue posible bloquear.',1;
IF OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationOperations',N'U') IS NOT NULL AND EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationOperations)
    THROW 51903,'SPEC009 rollback: hay propuestas o resultados; no elimina datos de operación.',1;
IF OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationViews',N'U') IS NOT NULL AND EXISTS(SELECT 1 FROM MARVIRTUAL.ApplicationRegistrationViews)
    THROW 51903,'SPEC009 rollback: existen vistas de Aplicaciones; no elimina historial.',1;
IF OBJECT_ID(N'MARVIRTUAL.GuidedConversationLifecycle',N'U') IS NOT NULL AND EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationLifecycle)
    THROW 51903,'SPEC009 rollback: hay marcadores de ciclo de vida; no elimina conversaciones.',1;
IF OBJECT_ID(N'MARVIRTUAL.GuidedConversationCancellations',N'U') IS NOT NULL AND EXISTS(SELECT 1 FROM MARVIRTUAL.GuidedConversationCancellations)
    THROW 51903,'SPEC009 rollback: hay claves idempotentes de cancelación; se requiere revisión manual.',1;

IF OBJECT_ID(N'MARVIRTUAL.Chat_ApplicationRegistration',N'P') IS NOT NULL DROP PROCEDURE MARVIRTUAL.Chat_ApplicationRegistration;
IF OBJECT_ID(N'MARVIRTUAL.Chat_GuidedConversationLifecycle',N'P') IS NOT NULL DROP PROCEDURE MARVIRTUAL.Chat_GuidedConversationLifecycle;
IF OBJECT_ID(N'security.Application_Create',N'P') IS NOT NULL DROP PROCEDURE security.Application_Create;
IF OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationOperations',N'U') IS NOT NULL DROP TABLE MARVIRTUAL.ApplicationRegistrationOperations;
IF OBJECT_ID(N'MARVIRTUAL.ApplicationRegistrationViews',N'U') IS NOT NULL DROP TABLE MARVIRTUAL.ApplicationRegistrationViews;
IF OBJECT_ID(N'MARVIRTUAL.GuidedConversationCancellations',N'U') IS NOT NULL DROP TABLE MARVIRTUAL.GuidedConversationCancellations;
IF OBJECT_ID(N'MARVIRTUAL.GuidedConversationLifecycle',N'U') IS NOT NULL DROP TABLE MARVIRTUAL.GuidedConversationLifecycle;
COMMIT TRANSACTION;
SELECT N'ROLLBACK_COMPLETE' AS Result,DB_NAME() AS DatabaseName,USER_NAME() AS DatabaseUser;
