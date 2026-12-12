-- SPEC012 / T007. Depende de DeviceAuthorizationSchema y autorización de destino.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE TURNNO.KioskDeviceRequest_Protect
    @Fingerprint char(64), @NonceHash binary(32), @SignedAtUtc datetimeoffset(7), @Operation nvarchar(16)
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF @Fingerprint IS NULL OR LEN(@Fingerprint)<>64 OR
       @Fingerprint COLLATE Latin1_General_100_BIN2 LIKE '%[^0-9a-f]%' OR @NonceHash IS NULL OR @SignedAtUtc IS NULL OR
       @Operation IS NULL OR @Operation NOT IN (N'VALIDATE',N'PREREGISTER')
        THROW 50121, 'Invalid device protection input.', 1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @lockResult int;
        -- Serializa ventana+nonce entre rutas/instancias; ninguna llamada externa en la transacción.
        EXEC @lockResult=sys.sp_getapplock @Resource=N'TURNNO:SPEC012:REQUEST_PROTECTION',
            @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=5000;
        IF @lockResult<0 THROW 50122, 'Device protection unavailable.', 1;
        DECLARE @now datetime2(7)=SYSUTCDATETIME();
        DECLARE @signed datetime2(7)=CONVERT(datetime2(7), SWITCHOFFSET(@SignedAtUtc,'+00:00'));
        -- Comparación exacta, sin redondear DATEDIFF de minutos.
        IF @signed<DATEADD(minute,-5,@now) OR @signed>DATEADD(minute,5,@now)
        BEGIN
            COMMIT; SELECT 'EXPIRED' AS Outcome, CAST(NULL AS int) AS RetryAfterSeconds; RETURN;
        END;
        DELETE TOP (1000) FROM TURNNO.KioskDeviceRequestNonce WHERE ExpiresAtUtc<@now;
        DELETE TOP (1000) FROM TURNNO.KioskDeviceRequestRateWindow WHERE WindowStartUtc<DATEADD(minute,-10,@now);
        IF EXISTS (SELECT 1 FROM TURNNO.KioskDeviceRequestNonce WITH (UPDLOCK,HOLDLOCK) WHERE KeyFingerprint=@Fingerprint AND NonceHash=@NonceHash)
        BEGIN
            COMMIT; SELECT 'REPLAY' AS Outcome, CAST(NULL AS int) AS RetryAfterSeconds; RETURN;
        END;
        DECLARE @window datetime2(7)=DATEADD(minute,DATEDIFF(minute,CONVERT(datetime2,'20000101'),@now),CONVERT(datetime2,'20000101'));
        DECLARE @global binary(32)=HASHBYTES('SHA2_256',CONVERT(varbinary(max),'GLOBAL'));
        DECLARE @proven binary(32)=HASHBYTES('SHA2_256',CONVERT(varbinary(max),@Fingerprint));
        DECLARE @globalCount int=0, @keyCount int=0;
        SELECT @globalCount=[Count] FROM TURNNO.KioskDeviceRequestRateWindow WITH (UPDLOCK,HOLDLOCK)
            WHERE PartitionKind='GLOBAL' AND PartitionKeyHash=@global AND WindowStartUtc=@window;
        SELECT @keyCount=[Count] FROM TURNNO.KioskDeviceRequestRateWindow WITH (UPDLOCK,HOLDLOCK)
            WHERE PartitionKind='PROVEN_KEY' AND PartitionKeyHash=@proven AND WindowStartUtc=@window;
        IF @globalCount>=1000 OR @keyCount>=10
        BEGIN
            COMMIT; SELECT 'THROTTLED' AS Outcome, 60-DATEPART(second,@now) AS RetryAfterSeconds; RETURN;
        END;
        UPDATE TURNNO.KioskDeviceRequestRateWindow SET [Count]=[Count]+1
            WHERE PartitionKind='GLOBAL' AND PartitionKeyHash=@global AND WindowStartUtc=@window;
        IF @@ROWCOUNT=0 INSERT TURNNO.KioskDeviceRequestRateWindow VALUES ('GLOBAL',@global,@window,1);
        UPDATE TURNNO.KioskDeviceRequestRateWindow SET [Count]=[Count]+1
            WHERE PartitionKind='PROVEN_KEY' AND PartitionKeyHash=@proven AND WindowStartUtc=@window;
        IF @@ROWCOUNT=0 INSERT TURNNO.KioskDeviceRequestRateWindow VALUES ('PROVEN_KEY',@proven,@window,1);
        INSERT TURNNO.KioskDeviceRequestNonce(KeyFingerprint,NonceHash,AcceptedAtUtc,ExpiresAtUtc)
            VALUES(@Fingerprint,@NonceHash,@now,DATEADD(second,1,DATEADD(minute,5,@signed)));
        COMMIT TRANSACTION;
        SELECT 'ACCEPTED' AS Outcome, CAST(NULL AS int) AS RetryAfterSeconds;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
        THROW;
    END CATCH;
END;
GO
