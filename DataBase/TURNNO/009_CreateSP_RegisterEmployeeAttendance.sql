/****** Object: StoredProcedure [TURNNO].[RegisterEmployeeAttendance] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[RegisterEmployeeAttendance]
    @EmployeeId BIGINT,
    @AttendanceAtUtc DATETIME2(7) = NULL
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;

    DECLARE @EffectiveAttendanceAtUtc DATETIME2(7) = COALESCE(@AttendanceAtUtc, SYSUTCDATETIME());

    BEGIN TRANSACTION;

    IF NOT EXISTS
    (
        SELECT 1
        FROM [TURNNO].[Employees] WITH (UPDLOCK, HOLDLOCK)
        WHERE [EmployeeId] = @EmployeeId
          AND [IsActive] = 1
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51010, 'EmployeeId does not exist or is inactive.', 1;
    END

    IF EXISTS
    (
        SELECT 1
        FROM [TURNNO].[EmployeeAttendance] WITH (UPDLOCK, HOLDLOCK)
        WHERE [EmployeeId] = @EmployeeId
          AND [AttendanceAtUtc] > DATEADD(MINUTE, -3, @EffectiveAttendanceAtUtc)
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51011, 'Employee attendance is within the cooldown period.', 1;
    END

    INSERT INTO [TURNNO].[EmployeeAttendance]
    (
        [EmployeeId],
        [AttendanceType],
        [AttendanceAtUtc],
        [CreatedAt],
        [DeviceId]
    )
    VALUES
    (
        @EmployeeId,
        NULL,
        @EffectiveAttendanceAtUtc,
        SYSUTCDATETIME(),
        NULL
    );

    DECLARE @AttendanceId BIGINT = CONVERT(BIGINT, SCOPE_IDENTITY());

    COMMIT TRANSACTION;

    SELECT
        [AttendanceId],
        [EmployeeId],
        [AttendanceType],
        [AttendanceAtUtc],
        [CreatedAt],
        [DeviceId]
    FROM [TURNNO].[EmployeeAttendance]
    WHERE [AttendanceId] = @AttendanceId;
END
GO
