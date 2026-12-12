-- SPEC012/T012. Definición nueva; ninguna actualización de KioskDevice ni auditoría de usuario anónimo.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE TURNNO.KioskDevice_PreRegister
    @AndroidId nvarchar(100),@DeviceKeyId nvarchar(128),@PublicKey varbinary(512),@Fingerprint char(64)
AS
BEGIN
    SET NOCOUNT ON;SET XACT_ABORT ON;
    DECLARE @Outcome varchar(32),@RequestId uniqueidentifier,@RequestType nvarchar(10),@RequestStatus nvarchar(12),@SupersededByRequestId uniqueidentifier;
    IF @AndroidId IS NULL OR LEN(@AndroidId)<>16 OR @AndroidId COLLATE Latin1_General_100_BIN2 LIKE N'%[^0-9a-f]%'
       OR @DeviceKeyId IS NULL OR LEN(@DeviceKeyId)=0 OR @DeviceKeyId COLLATE Latin1_General_100_BIN2 LIKE N'%[^!-~]%'
       OR DATALENGTH(@DeviceKeyId)<>DATALENGTH(TRIM(@DeviceKeyId)) OR @PublicKey IS NULL OR DATALENGTH(@PublicKey)=0
       OR @Fingerprint IS NULL OR @Fingerprint COLLATE Latin1_General_100_BIN2<>LOWER(CONVERT(char(64),HASHBYTES('SHA2_256',@PublicKey),2)) COLLATE Latin1_General_100_BIN2
       THROW 50123,'Invalid registration input.',1;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @observedKey nvarchar(128);
        SELECT @observedKey=DeviceKeyId FROM TURNNO.KioskDevice WHERE AndroidId=@AndroidId;
        DECLARE @resources table(Resource nvarchar(200) COLLATE Latin1_General_100_BIN2 PRIMARY KEY);
        INSERT @resources SELECT N'TURNNO:012:A:'+CONVERT(varchar(64),HASHBYTES('SHA2_256',@AndroidId),2)
        UNION SELECT N'TURNNO:012:K:'+CONVERT(varchar(64),HASHBYTES('SHA2_256',@DeviceKeyId),2)
        UNION SELECT N'TURNNO:012:K:'+CONVERT(varchar(64),HASHBYTES('SHA2_256',@observedKey),2) WHERE @observedKey IS NOT NULL;
        DECLARE @resource nvarchar(200),@lock int;
        DECLARE locks CURSOR LOCAL FAST_FORWARD FOR SELECT Resource FROM @resources ORDER BY Resource;
        OPEN locks;FETCH NEXT FROM locks INTO @resource;
        WHILE @@FETCH_STATUS=0
        BEGIN
            EXEC @lock=sys.sp_getapplock @Resource=@resource,@LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=5000;
            IF @lock<0 THROW 50130,'CONCURRENT_CHANGE',1;
            FETCH NEXT FROM locks INTO @resource;
        END;
        CLOSE locks;DEALLOCATE locks;
        DECLARE @deviceId bigint,@currentKey nvarchar(128),@currentPublic varbinary(512),@currentFingerprint char(64),@status nvarchar(10),
            @name nvarchar(120),@attendance nvarchar(10),@registered datetime2(7),@registeredBy nvarchar(200),@revoked datetime2(7),@byKey bigint;
        SELECT @deviceId=KioskDeviceId,@currentKey=DeviceKeyId,@currentPublic=PublicKey,@currentFingerprint=KeyFingerprint,@status=Status,
            @name=DisplayName,@attendance=DeviceAttendanceType,@registered=RegisteredAtUtc,@registeredBy=RegisteredBySubject,@revoked=RevokedAtUtc
        FROM TURNNO.KioskDevice WITH(UPDLOCK,HOLDLOCK) WHERE AndroidId=@AndroidId;
        SELECT @byKey=KioskDeviceId FROM TURNNO.KioskDevice WITH(UPDLOCK,HOLDLOCK) WHERE DeviceKeyId=@DeviceKeyId;
        IF @currentKey IS NOT NULL AND @currentKey<>@observedKey AND @currentKey<>@DeviceKeyId THROW 50130,'CONCURRENT_CHANGE',1;
        IF (@byKey IS NOT NULL AND (@deviceId IS NULL OR @byKey<>@deviceId)) OR EXISTS
            (SELECT 1 FROM TURNNO.KioskDevicePreRegistration WITH(UPDLOCK,HOLDLOCK) WHERE DeviceKeyId=@DeviceKeyId AND AndroidId<>@AndroidId AND Status=N'PENDING')
        BEGIN SET @Outcome='IDENTITY_CONFLICT';GOTO Finish;END;
        IF @deviceId IS NOT NULL AND @status=N'ACTIVE' AND @currentKey=@DeviceKeyId AND @currentFingerprint=@Fingerprint AND @currentPublic=@PublicKey
        BEGIN SET @Outcome='ALREADY_AUTHORIZED';GOTO Finish;END;
        DECLARE @cycle int,@oldSequence bigint,@oldPublic varbinary(512);
        SELECT TOP(1) @RequestId=PreRegistrationId,@cycle=RequestCycle,@oldSequence=RequestSequence,@oldPublic=PublicKey,
            @RequestType=RequestType,@RequestStatus=Status,@SupersededByRequestId=SupersededById
        FROM TURNNO.KioskDevicePreRegistration WITH(UPDLOCK,HOLDLOCK)
        WHERE AndroidId=@AndroidId AND DeviceKeyId=@DeviceKeyId AND KeyFingerprint=@Fingerprint ORDER BY RequestCycle DESC;
        IF @RequestId IS NOT NULL AND @oldPublic<>@PublicKey BEGIN SET @Outcome='IDENTITY_CONFLICT';GOTO Finish;END;
        IF @RequestStatus IN(N'PENDING',N'SUPERSEDED')
        BEGIN
            UPDATE TURNNO.KioskDevicePreRegistration SET LastAttemptAtUtc=CASE WHEN SYSUTCDATETIME()>LastAttemptAtUtc THEN SYSUTCDATETIME() ELSE LastAttemptAtUtc END,
                AttemptCount=CASE WHEN AttemptCount<9223372036854775807 THEN AttemptCount+1 ELSE AttemptCount END WHERE PreRegistrationId=@RequestId;
            SET @Outcome=CASE @RequestStatus WHEN N'PENDING' THEN 'ALREADY_PENDING' ELSE 'REQUEST_SUPERSEDED' END;GOTO Finish;
        END;
        IF @RequestStatus=N'AUTHORIZED'
        BEGIN
            IF @deviceId IS NULL OR @status NOT IN(N'DISABLED',N'REVOKED') OR @currentKey<>@DeviceKeyId OR @currentFingerprint<>@Fingerprint OR @currentPublic<>@PublicKey
                OR EXISTS(SELECT 1 FROM TURNNO.KioskDevicePreRegistration WITH(UPDLOCK,HOLDLOCK) WHERE AndroidId=@AndroidId AND RequestSequence>@oldSequence
                    AND (DeviceKeyId<>@DeviceKeyId OR KeyFingerprint<>@Fingerprint))
            BEGIN SET @Outcome='REQUEST_NOT_CURRENT';GOTO Finish;END;
            IF @cycle=2147483647 THROW 50130,'CONCURRENT_CHANGE',1;
            SET @cycle=@cycle+1;
        END;
        ELSE SET @cycle=1;
        DECLARE @previous uniqueidentifier,@newId uniqueidentifier=NEWID(),@now datetime2(7)=SYSUTCDATETIME();
        SELECT @previous=PreRegistrationId FROM TURNNO.KioskDevicePreRegistration WITH(UPDLOCK,HOLDLOCK) WHERE AndroidId=@AndroidId AND Status=N'PENDING';
        SET @RequestType=CASE WHEN @deviceId IS NULL THEN N'NEW' ELSE N'UPDATE' END;
        -- FK inmediata + único PENDING: insertar candidata temporal SUPERSEDED hacia la previa,
        -- sustituir previa y promover nueva en la MISMA transacción. Ningún estado intermedio se publica.
        INSERT TURNNO.KioskDevicePreRegistration(PreRegistrationId,RequestCycle,AndroidId,DeviceKeyId,PublicKey,KeyFingerprint,RequestType,Status,
            ExistingKioskDeviceId,SupersededById,CreatedAtUtc,LastAttemptAtUtc,AttemptCount,BaselineAndroidId,BaselineDeviceKeyId,BaselinePublicKey,
            BaselineKeyFingerprint,BaselineDisplayName,BaselineDeviceAttendanceType,BaselineStatus,BaselineRegisteredAtUtc,BaselineRegisteredBySubject,BaselineRevokedAtUtc)
        VALUES(@newId,@cycle,@AndroidId,@DeviceKeyId,@PublicKey,@Fingerprint,@RequestType,CASE WHEN @previous IS NULL THEN N'PENDING' ELSE N'SUPERSEDED' END,
            @deviceId,@previous,@now,@now,1,CASE WHEN @deviceId IS NULL THEN NULL ELSE @AndroidId END,@currentKey,@currentPublic,@currentFingerprint,
            @name,@attendance,@status,@registered,@registeredBy,@revoked);
        IF @previous IS NOT NULL
        BEGIN
            UPDATE TURNNO.KioskDevicePreRegistration SET Status=N'SUPERSEDED',SupersededById=@newId WHERE PreRegistrationId=@previous AND Status=N'PENDING';
            IF @@ROWCOUNT<>1 THROW 50130,'CONCURRENT_CHANGE',1;
            UPDATE TURNNO.KioskDevicePreRegistration SET Status=N'PENDING',SupersededById=NULL WHERE PreRegistrationId=@newId;
        END;
        INSERT TURNNO.KioskDeviceNotificationOutbox(PreRegistrationId,RequestType) VALUES(@newId,@RequestType);
        SET @RequestId=@newId;SET @RequestStatus=N'PENDING';SET @SupersededByRequestId=NULL;SET @Outcome='PENDING_CREATED';
        Finish:
        COMMIT TRANSACTION;
        SELECT @Outcome AS Outcome,@RequestId AS RequestId,@RequestType AS RequestType,@RequestStatus AS RequestStatus,@SupersededByRequestId AS SupersededByRequestId;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK;
        IF ERROR_NUMBER()=50130 SELECT 'CONCURRENT_CHANGE' AS Outcome;
        ELSE THROW;
    END CATCH;
END;
GO
