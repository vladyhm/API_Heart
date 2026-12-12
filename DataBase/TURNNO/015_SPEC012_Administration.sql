SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE TURNNO.KioskDevicePreRegistration_GetPending
    @PageNumber int=1,@PageSize int=25,@RequestType nvarchar(10)=NULL,@AndroidId nvarchar(100)=NULL,@DeviceKeyId nvarchar(128)=NULL,
    @ExistingKioskDeviceId bigint=NULL,@CreatedFromUtc datetime2(7)=NULL,@CreatedToUtc datetime2(7)=NULL,
    @LastAttemptFromUtc datetime2(7)=NULL,@LastAttemptToUtc datetime2(7)=NULL
AS
BEGIN
    SET NOCOUNT ON;SET XACT_ABORT ON;
    IF @PageNumber<1 OR @PageSize NOT BETWEEN 1 AND 100
       THROW 50124,'Invalid pagination.',1;
    BEGIN TRY
        SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
        BEGIN TRANSACTION;
        SELECT p.PreRegistrationId AS RequestId,p.AndroidId,p.DeviceKeyId,p.KeyFingerprint AS KeyFingerprintSha256,p.RequestType,p.Status AS RequestStatus,
            p.CreatedAtUtc,p.LastAttemptAtUtc,p.AttemptCount,p.ExistingKioskDeviceId,
            CONVERT(bit,CASE WHEN p.RequestType=N'NEW' AND n.KioskDeviceId IS NULL THEN 1
                WHEN p.RequestType=N'UPDATE' AND d.Status=N'ACTIVE' AND c.Changed=0 THEN 1 ELSE 0 END) AS CanAuthorize,
            CASE WHEN d.Status=N'DISABLED' THEN 'DEVICE_DISABLED' WHEN d.Status=N'REVOKED' THEN 'DEVICE_REVOKED'
                WHEN p.RequestType=N'UPDATE' AND (d.KioskDeviceId IS NULL OR c.Changed=1) THEN 'DEVICE_CHANGED'
                WHEN p.RequestType=N'NEW' AND n.KioskDeviceId IS NOT NULL THEN 'IDENTITY_CONFLICT' ELSE NULL END AS Reason
        INTO #pending
        FROM TURNNO.KioskDevicePreRegistration p
        LEFT JOIN TURNNO.KioskDevice d ON d.KioskDeviceId=p.ExistingKioskDeviceId
        OUTER APPLY(SELECT TOP(1) KioskDeviceId FROM TURNNO.KioskDevice WHERE AndroidId=p.AndroidId OR DeviceKeyId=p.DeviceKeyId)n
        CROSS APPLY(SELECT CASE WHEN EXISTS(
            SELECT d.AndroidId COLLATE Latin1_General_100_BIN2,d.DeviceKeyId COLLATE Latin1_General_100_BIN2,d.PublicKey,d.KeyFingerprint,
                d.DisplayName COLLATE Latin1_General_100_BIN2,d.DeviceAttendanceType,d.Status,d.RegisteredAtUtc,d.RegisteredBySubject,d.RevokedAtUtc
            EXCEPT SELECT p.BaselineAndroidId COLLATE Latin1_General_100_BIN2,p.BaselineDeviceKeyId COLLATE Latin1_General_100_BIN2,p.BaselinePublicKey,p.BaselineKeyFingerprint,
                p.BaselineDisplayName COLLATE Latin1_General_100_BIN2,p.BaselineDeviceAttendanceType,p.BaselineStatus,p.BaselineRegisteredAtUtc,p.BaselineRegisteredBySubject,p.BaselineRevokedAtUtc
        )THEN 1 ELSE 0 END AS Changed)c
        WHERE p.Status=N'PENDING' AND(@RequestType IS NULL OR p.RequestType=@RequestType) AND(@AndroidId IS NULL OR p.AndroidId=@AndroidId)
            AND(@DeviceKeyId IS NULL OR p.DeviceKeyId=@DeviceKeyId) AND(@ExistingKioskDeviceId IS NULL OR p.ExistingKioskDeviceId=@ExistingKioskDeviceId)
            AND(@CreatedFromUtc IS NULL OR p.CreatedAtUtc>=@CreatedFromUtc) AND(@CreatedToUtc IS NULL OR p.CreatedAtUtc<@CreatedToUtc)
            AND(@LastAttemptFromUtc IS NULL OR p.LastAttemptAtUtc>=@LastAttemptFromUtc) AND(@LastAttemptToUtc IS NULL OR p.LastAttemptAtUtc<@LastAttemptToUtc);
        SELECT x.* FROM #pending x JOIN TURNNO.KioskDevicePreRegistration p ON p.PreRegistrationId=x.RequestId
        ORDER BY x.CreatedAtUtc DESC,p.RequestSequence DESC OFFSET((CONVERT(bigint,@PageNumber)-1)*@PageSize)ROWS FETCH NEXT @PageSize ROWS ONLY;
        SELECT COUNT(*) AS TotalCount FROM #pending;
        COMMIT;
        SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK;
        SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
        THROW;
    END CATCH;
END;
GO
CREATE OR ALTER PROCEDURE TURNNO.KioskDevicePreRegistration_Authorize
    @RequestId uniqueidentifier,@AuthorizedBySubject nvarchar(200),@DisplayName nvarchar(120)=NULL,
    @AttendanceType nvarchar(10)=NULL,@AllowDeviceKeyRelink bit=0
AS
BEGIN
    SET NOCOUNT ON;SET XACT_ABORT ON;
    IF TRY_CONVERT(uniqueidentifier,@AuthorizedBySubject) IS NULL THROW 50125,'Invalid administrative subject.',1;
    DECLARE @Outcome varchar(40),@deviceId bigint,@authorizedAt datetime2(7),@appliedName nvarchar(120),@appliedType nvarchar(10),
        @android nvarchar(100),@key nvarchar(128),@existing bigint,@observedKey nvarchar(128);
    SELECT @android=AndroidId,@key=DeviceKeyId,@existing=ExistingKioskDeviceId FROM TURNNO.KioskDevicePreRegistration WHERE PreRegistrationId=@RequestId;
    IF @android IS NULL BEGIN SELECT 'REQUEST_NOT_FOUND' AS Outcome;RETURN;END;
    SELECT @observedKey=DeviceKeyId FROM TURNNO.KioskDevice WHERE KioskDeviceId=@existing;
    BEGIN TRY
        BEGIN TRANSACTION;
        DECLARE @resources table(Resource nvarchar(200) COLLATE Latin1_General_100_BIN2 PRIMARY KEY);
        INSERT @resources SELECT N'TURNNO:012:A:'+CONVERT(varchar(64),HASHBYTES('SHA2_256',@android),2)
        UNION SELECT N'TURNNO:012:K:'+CONVERT(varchar(64),HASHBYTES('SHA2_256',@key),2)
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
        DECLARE @type nvarchar(10),@status nvarchar(12),@public varbinary(512),@fingerprint char(64);
        SELECT @type=RequestType,@status=Status,@public=PublicKey,@fingerprint=KeyFingerprint,@deviceId=AuthorizedKioskDeviceId,
            @authorizedAt=AuthorizedAtUtc,@appliedName=AuthorizedDisplayName,@appliedType=AuthorizedAttendanceType
        FROM TURNNO.KioskDevicePreRegistration WITH(UPDLOCK,HOLDLOCK) WHERE PreRegistrationId=@RequestId;
        IF @status=N'AUTHORIZED'
        BEGIN
            SET @Outcome=CASE WHEN @type=N'UPDATE' AND(@DisplayName IS NOT NULL OR @AttendanceType IS NOT NULL) THEN 'AUTHORIZATION_PAYLOAD_CONFLICT'
                WHEN @type=N'NEW' AND
                (ISNULL(TRIM(@DisplayName),N'') COLLATE Latin1_General_100_BIN2<>@appliedName COLLATE Latin1_General_100_BIN2
                 OR ISNULL(@AttendanceType,N'') COLLATE Latin1_General_100_BIN2<>@appliedType COLLATE Latin1_General_100_BIN2)
                THEN 'AUTHORIZATION_PAYLOAD_CONFLICT' ELSE 'ALREADY_AUTHORIZED' END;GOTO Finish;
        END;
        IF @status<>N'PENDING' BEGIN SET @Outcome='REQUEST_SUPERSEDED';GOTO Finish;END;
        DECLARE @currentKey nvarchar(128),@currentStatus nvarchar(10);
        SELECT @currentKey=DeviceKeyId,@currentStatus=Status FROM TURNNO.KioskDevice WITH(UPDLOCK,HOLDLOCK) WHERE KioskDeviceId=@existing;
        IF @currentKey IS NOT NULL AND @currentKey<>@observedKey AND @currentKey<>@key THROW 50130,'CONCURRENT_CHANGE',1;
        IF @type=N'NEW'
        BEGIN
            IF @DisplayName IS NULL OR LEN(TRIM(@DisplayName))=0 OR @AttendanceType IS NULL OR @AttendanceType COLLATE Latin1_General_100_BIN2 NOT IN(N'ENTRY',N'EXIT')
            BEGIN SET @Outcome='INVALID_AUTHORIZATION_PAYLOAD';GOTO Finish;END;
            IF EXISTS(SELECT 1 FROM TURNNO.KioskDevice WITH(UPDLOCK,HOLDLOCK) WHERE AndroidId=@android OR DeviceKeyId=@key)
            BEGIN SET @Outcome='IDENTITY_CONFLICT';GOTO Finish;END;
            SET @appliedName=TRIM(@DisplayName);SET @appliedType=@AttendanceType;
            INSERT TURNNO.KioskDevice(AndroidId,DeviceKeyId,PublicKey,KeyFingerprint,DisplayName,DeviceAttendanceType,Status,RegisteredBySubject)
                VALUES(@android,@key,@public,@fingerprint,@appliedName,@appliedType,N'ACTIVE',@AuthorizedBySubject);
            SET @deviceId=CONVERT(bigint,SCOPE_IDENTITY());
        END;
        ELSE
        BEGIN
            IF @DisplayName IS NOT NULL OR @AttendanceType IS NOT NULL BEGIN SET @Outcome='INVALID_AUTHORIZATION_PAYLOAD';GOTO Finish;END;
            IF @currentStatus IN(N'DISABLED',N'REVOKED')
            BEGIN SET @Outcome=CASE @currentStatus WHEN N'DISABLED' THEN 'DEVICE_DISABLED' ELSE 'DEVICE_REVOKED' END;GOTO Finish;END;
            IF @currentStatus IS NULL OR EXISTS(
                SELECT d.AndroidId COLLATE Latin1_General_100_BIN2,d.DeviceKeyId COLLATE Latin1_General_100_BIN2,d.PublicKey,d.KeyFingerprint,
                    d.DisplayName COLLATE Latin1_General_100_BIN2,d.DeviceAttendanceType,d.Status,d.RegisteredAtUtc,d.RegisteredBySubject,d.RevokedAtUtc
                FROM TURNNO.KioskDevice d WHERE d.KioskDeviceId=@existing
                EXCEPT SELECT p.BaselineAndroidId COLLATE Latin1_General_100_BIN2,p.BaselineDeviceKeyId COLLATE Latin1_General_100_BIN2,p.BaselinePublicKey,p.BaselineKeyFingerprint,
                    p.BaselineDisplayName COLLATE Latin1_General_100_BIN2,p.BaselineDeviceAttendanceType,p.BaselineStatus,p.BaselineRegisteredAtUtc,p.BaselineRegisteredBySubject,p.BaselineRevokedAtUtc
                FROM TURNNO.KioskDevicePreRegistration p WHERE p.PreRegistrationId=@RequestId)
            BEGIN SET @Outcome='DEVICE_CHANGED';GOTO Finish;END;
            IF @currentKey<>@key AND @AllowDeviceKeyRelink=0 BEGIN SET @Outcome='RELINK_CONFIRMATION_REQUIRED';GOTO Finish;END;
            IF EXISTS(SELECT 1 FROM TURNNO.KioskDevice WITH(UPDLOCK,HOLDLOCK) WHERE DeviceKeyId=@key AND KioskDeviceId<>@existing)
            BEGIN SET @Outcome='IDENTITY_CONFLICT';GOTO Finish;END;
            SELECT @appliedName=DisplayName,@appliedType=DeviceAttendanceType FROM TURNNO.KioskDevice WHERE KioskDeviceId=@existing;
            UPDATE TURNNO.KioskDevice SET PublicKey=@public,KeyFingerprint=@fingerprint,DeviceKeyId=@key WHERE KioskDeviceId=@existing;
            IF @@ROWCOUNT<>1 THROW 50130,'CONCURRENT_CHANGE',1;
            SET @deviceId=@existing;
        END;
        SET @authorizedAt=SYSUTCDATETIME();
        UPDATE TURNNO.KioskDevicePreRegistration SET Status=N'AUTHORIZED',AuthorizedBySubject=@AuthorizedBySubject,AuthorizedAtUtc=@authorizedAt,
            AuthorizedKioskDeviceId=@deviceId,AuthorizedDisplayName=@appliedName,AuthorizedAttendanceType=@appliedType WHERE PreRegistrationId=@RequestId AND Status=N'PENDING';
        IF @@ROWCOUNT<>1 THROW 50130,'CONCURRENT_CHANGE',1;
        SET @Outcome='AUTHORIZED';
        Finish:
        COMMIT;
        SELECT @Outcome AS Outcome,@RequestId AS RequestId,CONVERT(varchar(20),@deviceId) AS KioskDeviceId,@authorizedAt AS AuthorizedAtUtc,
            @appliedName AS AppliedDisplayName,@appliedType AS AppliedAttendanceType;
    END TRY
    BEGIN CATCH
        IF XACT_STATE()<>0 ROLLBACK;
        IF ERROR_NUMBER() IN(50130,1205) SELECT 'CONCURRENT_CHANGE' AS Outcome;
        ELSE IF ERROR_NUMBER() IN(2601,2627) SELECT 'IDENTITY_CONFLICT' AS Outcome;
        ELSE THROW;
    END CATCH;
END;
GO
