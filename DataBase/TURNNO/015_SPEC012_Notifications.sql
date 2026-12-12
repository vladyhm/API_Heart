SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
IF TYPE_ID(N'TURNNO.KioskDeviceNotificationRecipients') IS NULL
 EXEC(N'CREATE TYPE TURNNO.KioskDeviceNotificationRecipients AS TABLE(UserId uniqueidentifier NOT NULL,DeviceRegistrationId int NOT NULL,TokenDigest binary(32) NOT NULL PRIMARY KEY)');
GO
-- Un trabajo por claim. La exclusión corta solo protege la cola, nunca transporte/catalogo.
CREATE OR ALTER PROCEDURE TURNNO.KioskDeviceNotification_Claim
 @WorkerLeaseId uniqueidentifier,@BatchSize int=1,@LeaseSeconds int=60
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @BatchSize<>1 OR @LeaseSeconds<>60 OR @WorkerLeaseId IS NULL THROW 50150,'Invalid claim.',1;
 BEGIN TRY
  BEGIN TRANSACTION;
  DECLARE @lock int,@now datetime2(7)=SYSUTCDATETIME(),@event uniqueidentifier,@digest binary(32),@kind varchar(12);
  EXEC @lock=sys.sp_getapplock @Resource=N'TURNNO:012:OUTBOX',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
  IF @lock<0 THROW 50151,'Queue busy.',1;
  SET @now=SYSUTCDATETIME();
  UPDATE TOP(50) TURNNO.KioskDeviceNotificationOutbox SET
   NextDiscoveryAtUtc=CASE WHEN DiscoveryAttempts>=4 THEN NULL ELSE DATEADD(second,CASE DiscoveryAttempts WHEN 1 THEN 30 WHEN 2 THEN 120 ELSE 600 END,LeaseUntilUtc) END,
   LeaseId=NULL,LeaseUntilUtc=NULL,LastErrorCode='LEASE_EXPIRED'
  WHERE LeaseUntilUtc<=@now;
  UPDATE TOP(50) TURNNO.KioskDeviceNotificationDelivery SET
   NextAttemptAtUtc=CASE WHEN Attempts>=4 THEN NULL ELSE DATEADD(second,CASE Attempts WHEN 1 THEN 30 WHEN 2 THEN 120 ELSE 600 END,LeaseUntilUtc) END,
   Status=CASE WHEN Attempts>=4 THEN N'FAILED' ELSE N'PENDING' END,LeaseId=NULL,LeaseUntilUtc=NULL,LastErrorCode='LEASE_EXPIRED'
  WHERE Status=N'LEASED' AND LeaseUntilUtc<=@now;
  UPDATE o SET Status=CASE WHEN EXISTS(SELECT 1 FROM TURNNO.KioskDeviceNotificationDelivery d WHERE d.EventId=o.EventId AND d.Status=N'SENT')
    AND NOT EXISTS(SELECT 1 FROM TURNNO.KioskDeviceNotificationDelivery d WHERE d.EventId=o.EventId AND d.Status=N'FAILED') THEN N'COMPLETED' ELSE N'FAILED' END,
    LastErrorCode=CASE WHEN NOT EXISTS(SELECT 1 FROM TURNNO.KioskDeviceNotificationDelivery d WHERE d.EventId=o.EventId) THEN 'NO_RECIPIENTS' ELSE o.LastErrorCode END
   FROM TURNNO.KioskDeviceNotificationOutbox o WHERE o.Status IN(N'PENDING',N'PROCESSING') AND o.DiscoveryAttempts=4
    AND o.NextDiscoveryAtUtc IS NULL AND o.LeaseId IS NULL
    AND NOT EXISTS(SELECT 1 FROM TURNNO.KioskDeviceNotificationDelivery d WHERE d.EventId=o.EventId AND d.Status IN(N'PENDING',N'LEASED'));
  SELECT TOP(1) @event=EventId,@digest=TokenDigest,@kind=Kind FROM(
   SELECT TOP(50) EventId,TokenDigest,Kind,DueAt FROM(
   SELECT EventId,CAST(NULL AS binary(32)) TokenDigest,'DISCOVERY' Kind,NextDiscoveryAtUtc DueAt
   FROM TURNNO.KioskDeviceNotificationOutbox WHERE Status IN(N'PENDING',N'PROCESSING') AND LeaseId IS NULL AND DiscoveryAttempts<4 AND NextDiscoveryAtUtc<=@now
   UNION ALL
   SELECT d.EventId,d.TokenDigest,'DELIVERY',d.NextAttemptAtUtc FROM TURNNO.KioskDeviceNotificationDelivery d
   JOIN TURNNO.KioskDeviceNotificationOutbox o ON o.EventId=d.EventId WHERE o.Status IN(N'PENDING',N'PROCESSING') AND d.Status=N'PENDING' AND d.Attempts<4 AND d.NextAttemptAtUtc<=@now
   ) candidates ORDER BY DueAt,EventId,Kind,TokenDigest
  )due ORDER BY DueAt,EventId,Kind,TokenDigest;
  IF @kind='DISCOVERY'
   UPDATE TURNNO.KioskDeviceNotificationOutbox SET DiscoveryAttempts=DiscoveryAttempts+1,Status=N'PROCESSING',LeaseId=@WorkerLeaseId,LeaseUntilUtc=DATEADD(second,60,@now) WHERE EventId=@event;
  ELSE IF @kind='DELIVERY'
   UPDATE TURNNO.KioskDeviceNotificationDelivery SET Attempts=Attempts+1,Status=N'LEASED',LeaseId=@WorkerLeaseId,LeaseUntilUtc=DATEADD(second,60,@now) WHERE EventId=@event AND TokenDigest=@digest;
  SELECT @kind AS Kind,o.EventId,o.PreRegistrationId AS RequestId,o.RequestType,@WorkerLeaseId AS LeaseId,
   DATEADD(second,60,@now) AS LeaseUntilUtc,DATEADD(second,20,@now) AS DeadlineUtc,@digest AS TokenDigest,d.UserId,d.DeviceRegistrationId
   FROM TURNNO.KioskDeviceNotificationOutbox o LEFT JOIN TURNNO.KioskDeviceNotificationDelivery d ON d.EventId=o.EventId AND d.TokenDigest=@digest WHERE o.EventId=@event;
  COMMIT;
 END TRY
 BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK;THROW;END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE TURNNO.KioskDeviceNotification_RecordRecipients
 @EventId uniqueidentifier,@LeaseId uniqueidentifier,@Result varchar(20),@ErrorCode varchar(64)=NULL,
 @Recipients TURNNO.KioskDeviceNotificationRecipients READONLY
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @Result NOT IN('DISCOVERED','NO_RECIPIENTS','TRANSIENT_FAILURE') OR (@ErrorCode IS NOT NULL AND @ErrorCode NOT IN('CATALOG_UNAVAILABLE','NO_RECIPIENTS'))
  THROW 50152,'Invalid discovery result.',1;
 IF @Result<>'DISCOVERED' AND EXISTS(SELECT 1 FROM @Recipients) THROW 50152,'Invalid recipients.',1;
 BEGIN TRY
  BEGIN TRANSACTION;
  DECLARE @lock int,@now datetime2(7)=SYSUTCDATETIME(),@attempt int;
  EXEC @lock=sys.sp_getapplock @Resource=N'TURNNO:012:OUTBOX',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
  IF @lock<0 THROW 50151,'Queue busy.',1;
  SET @now=SYSUTCDATETIME();
  SELECT @attempt=DiscoveryAttempts FROM TURNNO.KioskDeviceNotificationOutbox WITH(UPDLOCK,HOLDLOCK) WHERE EventId=@EventId AND LeaseId=@LeaseId AND LeaseUntilUtc>@now;
  IF @attempt IS NULL BEGIN COMMIT;SELECT 'STALE_LEASE' AS Outcome;RETURN;END;
  INSERT TURNNO.KioskDeviceNotificationDelivery(EventId,UserId,DeviceRegistrationId,TokenDigest)
   SELECT @EventId,r.UserId,r.DeviceRegistrationId,r.TokenDigest FROM @Recipients r
   WHERE NOT EXISTS(SELECT 1 FROM TURNNO.KioskDeviceNotificationDelivery d WHERE d.EventId=@EventId AND d.TokenDigest=r.TokenDigest);
  UPDATE TURNNO.KioskDeviceNotificationOutbox SET LeaseId=NULL,LeaseUntilUtc=NULL,
   NextDiscoveryAtUtc=CASE WHEN @attempt=4 THEN NULL ELSE DATEADD(second,CASE @attempt WHEN 1 THEN 30 WHEN 2 THEN 120 ELSE 600 END,@now) END,
   LastErrorCode=@ErrorCode WHERE EventId=@EventId;
  COMMIT;SELECT 'RECORDED' AS Outcome;
 END TRY BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK;THROW;END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE TURNNO.KioskDeviceNotification_CompleteDelivery
 @EventId uniqueidentifier,@TokenDigest binary(32),@LeaseId uniqueidentifier,@Result varchar(12),@ErrorCode varchar(64)=NULL
AS
BEGIN
 SET NOCOUNT ON;SET XACT_ABORT ON;
 IF @Result NOT IN('SENT','FAILED','SKIPPED','RETRY') OR (@ErrorCode IS NOT NULL AND @ErrorCode NOT IN('TRANSPORT_UNAVAILABLE','TOKEN_REJECTED','RECIPIENT_INELIGIBLE','CATALOG_UNAVAILABLE'))
  THROW 50153,'Invalid delivery result.',1;
 BEGIN TRY
  BEGIN TRANSACTION;
  DECLARE @lock int,@now datetime2(7)=SYSUTCDATETIME(),@attempt int;
  EXEC @lock=sys.sp_getapplock @Resource=N'TURNNO:012:OUTBOX',@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
  IF @lock<0 THROW 50151,'Queue busy.',1;
  SET @now=SYSUTCDATETIME();
  SELECT @attempt=Attempts FROM TURNNO.KioskDeviceNotificationDelivery WITH(UPDLOCK,HOLDLOCK)
   WHERE EventId=@EventId AND TokenDigest=@TokenDigest AND Status=N'LEASED' AND LeaseId=@LeaseId AND LeaseUntilUtc>@now;
  IF @attempt IS NULL BEGIN COMMIT;SELECT 'STALE_LEASE' AS Outcome;RETURN;END;
  UPDATE TURNNO.KioskDeviceNotificationDelivery SET Status=CASE WHEN @Result='RETRY' THEN CASE WHEN @attempt=4 THEN N'FAILED' ELSE N'PENDING' END ELSE @Result END,
   NextAttemptAtUtc=CASE WHEN @Result='RETRY' AND @attempt<4 THEN DATEADD(second,CASE @attempt WHEN 1 THEN 30 WHEN 2 THEN 120 ELSE 600 END,@now) ELSE NULL END,
   SentAtUtc=CASE WHEN @Result='SENT' THEN @now ELSE NULL END,LeaseId=NULL,LeaseUntilUtc=NULL,LastErrorCode=@ErrorCode
   WHERE EventId=@EventId AND TokenDigest=@TokenDigest;
  COMMIT;SELECT 'RECORDED' AS Outcome;
 END TRY BEGIN CATCH IF XACT_STATE()<>0 ROLLBACK;THROW;END CATCH;
END;
GO
