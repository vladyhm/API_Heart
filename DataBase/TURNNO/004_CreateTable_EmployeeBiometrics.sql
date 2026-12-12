/****** Object:  Table [TURNNO].[EmployeeBiometrics] ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF OBJECT_ID(N'[TURNNO].[EmployeeBiometrics]', N'U') IS NULL
BEGIN
    CREATE TABLE [TURNNO].[EmployeeBiometrics]
    (
        [EmployeeId] BIGINT NOT NULL,
        [AzurePersonId] NVARCHAR(128) NULL,
        [PersonGroupId] NVARCHAR(128) NULL,
        [EnrollmentStatus] NVARCHAR(20) NOT NULL,
        [EnrollmentDate] DATETIME2 NULL,
        CONSTRAINT [PK_TURNNO_EmployeeBiometrics] PRIMARY KEY CLUSTERED ([EmployeeId]),
        CONSTRAINT [FK_TURNNO_EmployeeBiometrics_Employees]
            FOREIGN KEY ([EmployeeId]) REFERENCES [TURNNO].[Employees]([EmployeeId]),
        CONSTRAINT [CK_TURNNO_EmployeeBiometrics_Status]
            CHECK ([EnrollmentStatus] IN (N'PENDING', N'ENROLLING', N'ENROLLED', N'FAILED'))
    );
END
GO

IF NOT EXISTS
(
    SELECT 1
    FROM sys.indexes
    WHERE [object_id] = OBJECT_ID(N'[TURNNO].[EmployeeBiometrics]')
      AND [name] = N'UX_TURNNO_EmployeeBiometrics_AzurePersonId'
)
BEGIN
    CREATE UNIQUE INDEX [UX_TURNNO_EmployeeBiometrics_AzurePersonId]
        ON [TURNNO].[EmployeeBiometrics]([AzurePersonId])
        WHERE [AzurePersonId] IS NOT NULL;
END
GO
