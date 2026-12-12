-- SPEC012 / T006. Requiere preflight y autorización de destino antes de aplicar.
-- Orden futuro: guarda HTTP desplegada -> esquema/SP -> provisión autorizada -> API -> Android.
-- A1 se aplica en PreRegister del bloque002; no se crean solicitudes ni autorizaciones aquí.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
GO
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'TURNNO.KioskDevice', N'U') IS NULL
        THROW 50120, 'SPEC012 prerequisite unavailable.', 1;

    IF OBJECT_ID(N'TURNNO.KioskDevicePreRegistration', N'U') IS NULL
    BEGIN
        CREATE TABLE TURNNO.KioskDevicePreRegistration
        (
            PreRegistrationId uniqueidentifier NOT NULL CONSTRAINT DF_SPEC012_RequestId DEFAULT NEWID(),
            RequestSequence bigint IDENTITY(1,1) NOT NULL,
            RequestCycle int NOT NULL CONSTRAINT DF_SPEC012_RequestCycle DEFAULT 1,
            AndroidId nvarchar(100) NOT NULL,
            DeviceKeyId nvarchar(128) NOT NULL,
            PublicKey varbinary(512) NOT NULL,
            KeyFingerprint char(64) NOT NULL,
            RequestType nvarchar(10) NOT NULL,
            Status nvarchar(12) NOT NULL CONSTRAINT DF_SPEC012_RequestStatus DEFAULT N'PENDING',
            ExistingKioskDeviceId bigint NULL,
            SupersededById uniqueidentifier NULL,
            CreatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_SPEC012_CreatedAt DEFAULT SYSUTCDATETIME(),
            LastAttemptAtUtc datetime2(7) NOT NULL CONSTRAINT DF_SPEC012_LastAttempt DEFAULT SYSUTCDATETIME(),
            AttemptCount bigint NOT NULL CONSTRAINT DF_SPEC012_AttemptCount DEFAULT 1,
            BaselineAndroidId nvarchar(100) NULL,
            BaselineDeviceKeyId nvarchar(128) NULL,
            BaselinePublicKey varbinary(512) NULL,
            BaselineKeyFingerprint char(64) NULL,
            BaselineDisplayName nvarchar(120) NULL,
            BaselineDeviceAttendanceType nvarchar(10) NULL,
            BaselineStatus nvarchar(10) NULL,
            BaselineRegisteredAtUtc datetime2(7) NULL,
            BaselineRegisteredBySubject nvarchar(200) NULL,
            BaselineRevokedAtUtc datetime2(7) NULL,
            AuthorizedBySubject nvarchar(200) NULL,
            AuthorizedAtUtc datetime2(7) NULL,
            AuthorizedKioskDeviceId bigint NULL,
            AuthorizedDisplayName nvarchar(120) NULL,
            AuthorizedAttendanceType nvarchar(10) NULL,
            CONSTRAINT PK_SPEC012_PreRegistration PRIMARY KEY (PreRegistrationId),
            CONSTRAINT UQ_SPEC012_RequestSequence UNIQUE (RequestSequence),
            CONSTRAINT UQ_SPEC012_IdentityCycle UNIQUE (AndroidId, DeviceKeyId, KeyFingerprint, RequestCycle),
            CONSTRAINT FK_SPEC012_ExistingDevice FOREIGN KEY (ExistingKioskDeviceId) REFERENCES TURNNO.KioskDevice(KioskDeviceId),
            CONSTRAINT FK_SPEC012_AuthorizedDevice FOREIGN KEY (AuthorizedKioskDeviceId) REFERENCES TURNNO.KioskDevice(KioskDeviceId),
            CONSTRAINT FK_SPEC012_SupersededBy FOREIGN KEY (SupersededById) REFERENCES TURNNO.KioskDevicePreRegistration(PreRegistrationId),
            CONSTRAINT CK_SPEC012_AndroidId CHECK (LEN(AndroidId)=16 AND AndroidId COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^0-9a-f]%'),
            CONSTRAINT CK_SPEC012_KeyId CHECK (DATALENGTH(DeviceKeyId) BETWEEN 2 AND 256 AND
                DeviceKeyId COLLATE Latin1_General_100_BIN2 NOT LIKE N'%[^!-~]%' AND DATALENGTH(DeviceKeyId)=DATALENGTH(TRIM(DeviceKeyId))),
            CONSTRAINT CK_SPEC012_PublicKey CHECK (DATALENGTH(PublicKey) BETWEEN 1 AND 512 AND
                KeyFingerprint COLLATE Latin1_General_100_BIN2 = LOWER(CONVERT(char(64), HASHBYTES('SHA2_256', PublicKey), 2)) COLLATE Latin1_General_100_BIN2),
            CONSTRAINT CK_SPEC012_Status CHECK (Status IN (N'PENDING', N'AUTHORIZED', N'SUPERSEDED')),
            CONSTRAINT CK_SPEC012_Type CHECK (RequestType IN (N'NEW', N'UPDATE')),
            CONSTRAINT CK_SPEC012_Counters CHECK (RequestCycle>=1 AND AttemptCount>=1 AND LastAttemptAtUtc>=CreatedAtUtc),
            CONSTRAINT CK_SPEC012_Supersession CHECK ((Status=N'SUPERSEDED' AND SupersededById IS NOT NULL AND SupersededById<>PreRegistrationId) OR
                (Status<>N'SUPERSEDED' AND SupersededById IS NULL)),
            CONSTRAINT CK_SPEC012_Baseline CHECK (
                (RequestType=N'NEW' AND ExistingKioskDeviceId IS NULL AND BaselineAndroidId IS NULL AND BaselineDeviceKeyId IS NULL AND
                 BaselinePublicKey IS NULL AND BaselineKeyFingerprint IS NULL AND BaselineDisplayName IS NULL AND BaselineDeviceAttendanceType IS NULL AND
                 BaselineStatus IS NULL AND BaselineRegisteredAtUtc IS NULL AND BaselineRegisteredBySubject IS NULL AND BaselineRevokedAtUtc IS NULL) OR
                (RequestType=N'UPDATE' AND ExistingKioskDeviceId IS NOT NULL AND BaselineAndroidId IS NOT NULL AND BaselineDeviceKeyId IS NOT NULL AND
                 BaselinePublicKey IS NOT NULL AND BaselineKeyFingerprint IS NOT NULL AND BaselineDisplayName IS NOT NULL AND
                 BaselineDeviceAttendanceType IN (N'ENTRY',N'EXIT') AND BaselineDeviceAttendanceType IS NOT NULL AND
                 BaselineStatus IN (N'ACTIVE',N'DISABLED',N'REVOKED') AND BaselineStatus IS NOT NULL AND BaselineRegisteredAtUtc IS NOT NULL)),
            CONSTRAINT CK_SPEC012_Authorization CHECK (
                (Status=N'AUTHORIZED' AND AuthorizedBySubject IS NOT NULL AND LEN(TRIM(AuthorizedBySubject))>0 AND AuthorizedAtUtc IS NOT NULL AND
                 AuthorizedKioskDeviceId IS NOT NULL AND AuthorizedDisplayName IS NOT NULL AND LEN(TRIM(AuthorizedDisplayName))>0 AND
                 AuthorizedAttendanceType IS NOT NULL AND AuthorizedAttendanceType IN (N'ENTRY',N'EXIT')) OR
                (Status<>N'AUTHORIZED' AND AuthorizedBySubject IS NULL AND AuthorizedAtUtc IS NULL AND AuthorizedKioskDeviceId IS NULL AND
                 AuthorizedDisplayName IS NULL AND AuthorizedAttendanceType IS NULL))
        );
        CREATE UNIQUE INDEX UX_SPEC012_CurrentPending ON TURNNO.KioskDevicePreRegistration(AndroidId) WHERE Status=N'PENDING';
        CREATE INDEX IX_SPEC012_PendingList ON TURNNO.KioskDevicePreRegistration(Status, CreatedAtUtc DESC, RequestSequence DESC);
        CREATE INDEX IX_SPEC012_DeviceKey ON TURNNO.KioskDevicePreRegistration(DeviceKeyId);
    END;

    IF OBJECT_ID(N'TURNNO.KioskDeviceRequestNonce', N'U') IS NULL
    BEGIN
        CREATE TABLE TURNNO.KioskDeviceRequestNonce
        (
            KeyFingerprint char(64) NOT NULL, NonceHash binary(32) NOT NULL,
            AcceptedAtUtc datetime2(7) NOT NULL, ExpiresAtUtc datetime2(7) NOT NULL,
            CONSTRAINT PK_SPEC012_Nonce PRIMARY KEY (KeyFingerprint, NonceHash),
            CONSTRAINT CK_SPEC012_NonceExpiry CHECK (ExpiresAtUtc>=AcceptedAtUtc)
        );
        CREATE INDEX IX_SPEC012_NonceExpiry ON TURNNO.KioskDeviceRequestNonce(ExpiresAtUtc);
    END;
    IF OBJECT_ID(N'TURNNO.KioskDeviceRequestRateWindow', N'U') IS NULL
    BEGIN
        CREATE TABLE TURNNO.KioskDeviceRequestRateWindow
        (
            PartitionKind varchar(10) NOT NULL, PartitionKeyHash binary(32) NOT NULL,
            WindowStartUtc datetime2(7) NOT NULL, [Count] int NOT NULL,
            CONSTRAINT PK_SPEC012_RateWindow PRIMARY KEY (PartitionKind, PartitionKeyHash, WindowStartUtc),
            CONSTRAINT CK_SPEC012_RateKind CHECK (PartitionKind IN ('GLOBAL','PROVEN_KEY')),
            CONSTRAINT CK_SPEC012_RateCount CHECK ([Count]>=0)
        );
        CREATE INDEX IX_SPEC012_RateExpiry ON TURNNO.KioskDeviceRequestRateWindow(WindowStartUtc);
    END;
    IF OBJECT_ID(N'TURNNO.KioskDeviceNotificationOutbox', N'U') IS NULL
    BEGIN
        CREATE TABLE TURNNO.KioskDeviceNotificationOutbox
        (
            EventId uniqueidentifier NOT NULL CONSTRAINT DF_SPEC012_EventId DEFAULT NEWID(),
            PreRegistrationId uniqueidentifier NOT NULL, RequestType nvarchar(10) NOT NULL,
            CreatedAtUtc datetime2(7) NOT NULL CONSTRAINT DF_SPEC012_EventCreated DEFAULT SYSUTCDATETIME(),
            DiscoveryAttempts int NOT NULL CONSTRAINT DF_SPEC012_DiscoveryAttempts DEFAULT 0,
            NextDiscoveryAtUtc datetime2(7) NULL CONSTRAINT DF_SPEC012_NextDiscovery DEFAULT SYSUTCDATETIME(),
            Status nvarchar(12) NOT NULL CONSTRAINT DF_SPEC012_OutboxStatus DEFAULT N'PENDING',
            LeaseId uniqueidentifier NULL, LeaseUntilUtc datetime2(7) NULL, LastErrorCode varchar(64) NULL,
            CONSTRAINT PK_SPEC012_Outbox PRIMARY KEY (EventId),
            CONSTRAINT UQ_SPEC012_EventRequest UNIQUE (PreRegistrationId),
            CONSTRAINT FK_SPEC012_EventRequest FOREIGN KEY (PreRegistrationId) REFERENCES TURNNO.KioskDevicePreRegistration(PreRegistrationId),
            CONSTRAINT CK_SPEC012_EventType CHECK (RequestType IN (N'NEW',N'UPDATE')),
            CONSTRAINT CK_SPEC012_DiscoveryAttempts CHECK (DiscoveryAttempts BETWEEN 0 AND 4),
            CONSTRAINT CK_SPEC012_OutboxStatus CHECK (Status IN (N'PENDING',N'PROCESSING',N'COMPLETED',N'FAILED')),
            CONSTRAINT CK_SPEC012_OutboxLease CHECK ((LeaseId IS NULL AND LeaseUntilUtc IS NULL) OR (LeaseId IS NOT NULL AND LeaseUntilUtc IS NOT NULL))
        );
        CREATE INDEX IX_SPEC012_DiscoveryDue ON TURNNO.KioskDeviceNotificationOutbox(Status, NextDiscoveryAtUtc, LeaseUntilUtc);
    END;
    IF OBJECT_ID(N'TURNNO.KioskDeviceNotificationDelivery', N'U') IS NULL
    BEGIN
        CREATE TABLE TURNNO.KioskDeviceNotificationDelivery
        (
            EventId uniqueidentifier NOT NULL, UserId uniqueidentifier NOT NULL, DeviceRegistrationId int NOT NULL,
            TokenDigest binary(32) NOT NULL, Attempts int NOT NULL CONSTRAINT DF_SPEC012_DeliveryAttempts DEFAULT 0,
            NextAttemptAtUtc datetime2(7) NULL CONSTRAINT DF_SPEC012_NextDelivery DEFAULT SYSUTCDATETIME(),
            Status nvarchar(12) NOT NULL CONSTRAINT DF_SPEC012_DeliveryStatus DEFAULT N'PENDING',
            LeaseId uniqueidentifier NULL, LeaseUntilUtc datetime2(7) NULL, SentAtUtc datetime2(7) NULL, LastErrorCode varchar(64) NULL,
            CONSTRAINT PK_SPEC012_Delivery PRIMARY KEY (EventId, TokenDigest),
            CONSTRAINT FK_SPEC012_DeliveryEvent FOREIGN KEY (EventId) REFERENCES TURNNO.KioskDeviceNotificationOutbox(EventId),
            CONSTRAINT CK_SPEC012_DeliveryAttempts CHECK (Attempts BETWEEN 0 AND 4),
            CONSTRAINT CK_SPEC012_DeliveryStatus CHECK (Status IN (N'PENDING',N'LEASED',N'SENT',N'FAILED',N'SKIPPED')),
            CONSTRAINT CK_SPEC012_DeliveryLease CHECK ((Status=N'LEASED' AND LeaseId IS NOT NULL AND LeaseUntilUtc IS NOT NULL) OR
                (Status<>N'LEASED' AND LeaseId IS NULL AND LeaseUntilUtc IS NULL)),
            CONSTRAINT CK_SPEC012_DeliverySent CHECK ((Status=N'SENT' AND SentAtUtc IS NOT NULL) OR (Status<>N'SENT' AND SentAtUtc IS NULL))
        );
        CREATE INDEX IX_SPEC012_DeliveryDue ON TURNNO.KioskDeviceNotificationDelivery(Status, NextAttemptAtUtc, LeaseUntilUtc);
    END;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
