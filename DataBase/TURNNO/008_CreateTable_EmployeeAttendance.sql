/****** Object: Table [TURNNO].[EmployeeAttendance] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'[TURNNO].[EmployeeAttendance]', N'U') IS NULL
BEGIN
    CREATE TABLE [TURNNO].[EmployeeAttendance]
    (
        [AttendanceId] BIGINT IDENTITY(1,1) NOT NULL,
        [EmployeeId] BIGINT NOT NULL,
        [AttendanceType] NVARCHAR(10) NULL,
        [AttendanceAtUtc] DATETIME2(7) NOT NULL
            CONSTRAINT [DF_TURNNO_EmployeeAttendance_AttendanceAtUtc] DEFAULT (SYSUTCDATETIME()),
        [CreatedAt] DATETIME2(7) NOT NULL
            CONSTRAINT [DF_TURNNO_EmployeeAttendance_CreatedAt] DEFAULT (SYSUTCDATETIME()),
        [DeviceId] NVARCHAR(100) NULL,
        CONSTRAINT [PK_TURNNO_EmployeeAttendance] PRIMARY KEY CLUSTERED ([AttendanceId]),
        CONSTRAINT [FK_TURNNO_EmployeeAttendance_Employees]
            FOREIGN KEY ([EmployeeId]) REFERENCES [TURNNO].[Employees]([EmployeeId]),
        CONSTRAINT [CK_TURNNO_EmployeeAttendance_Type]
            CHECK ([AttendanceType] IS NULL OR [AttendanceType] IN (N'ENTRY', N'EXIT'))
    );
END
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE [object_id] = OBJECT_ID(N'[TURNNO].[EmployeeAttendance]')
      AND [name] = N'IX_TURNNO_EmployeeAttendance_EmployeeId_AttendanceAtUtc'
)
BEGIN
    CREATE INDEX [IX_TURNNO_EmployeeAttendance_EmployeeId_AttendanceAtUtc]
        ON [TURNNO].[EmployeeAttendance]([EmployeeId], [AttendanceAtUtc] DESC);
END
GO
