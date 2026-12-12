/****** Object:  Table [TURNNO].[Employees]    Script Date: 06/10/2026 ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.tables T
    INNER JOIN sys.schemas S
        ON T.[schema_id] = S.[schema_id]
    WHERE S.[name] = N'TURNNO'
      AND T.[name] = N'Employees'
)
BEGIN
    CREATE TABLE [TURNNO].[Employees](
        [EmployeeId] [bigint] IDENTITY(1,1) NOT NULL,
        [FirstName] [nvarchar](100) NOT NULL,
        [FirstLastName] [nvarchar](100) NOT NULL,
        [SecondLastName] [nvarchar](100) NULL,
        [Curp] [char](18) NOT NULL,
        [BirthDate] [date] NOT NULL,
        [CreatedAt] [datetime2] NOT NULL,
        [IsActive] [bit] NOT NULL,
     CONSTRAINT [PK_TURNNO_Employees] PRIMARY KEY CLUSTERED
    (
        [EmployeeId] ASC
    )WITH (STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY],
     CONSTRAINT [UQ_TURNNO_Employees_Curp] UNIQUE NONCLUSTERED
    (
        [Curp] ASC
    )WITH (STATISTICS_NORECOMPUTE = OFF, IGNORE_DUP_KEY = OFF, OPTIMIZE_FOR_SEQUENTIAL_KEY = OFF) ON [PRIMARY]
    ) ON [PRIMARY];
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.default_constraints DC
    INNER JOIN sys.tables T
        ON DC.parent_object_id = T.[object_id]
    INNER JOIN sys.schemas S
        ON T.[schema_id] = S.[schema_id]
    WHERE S.[name] = N'TURNNO'
      AND T.[name] = N'Employees'
      AND DC.[name] = N'DF_TURNNO_Employees_CreatedAt'
)
BEGIN
    ALTER TABLE [TURNNO].[Employees]
    ADD CONSTRAINT [DF_TURNNO_Employees_CreatedAt]
    DEFAULT (SYSUTCDATETIME()) FOR [CreatedAt];
END
GO

IF NOT EXISTS (
    SELECT 1
    FROM sys.default_constraints DC
    INNER JOIN sys.tables T
        ON DC.parent_object_id = T.[object_id]
    INNER JOIN sys.schemas S
        ON T.[schema_id] = S.[schema_id]
    WHERE S.[name] = N'TURNNO'
      AND T.[name] = N'Employees'
      AND DC.[name] = N'DF_TURNNO_Employees_IsActive'
)
BEGIN
    ALTER TABLE [TURNNO].[Employees]
    ADD CONSTRAINT [DF_TURNNO_Employees_IsActive]
    DEFAULT ((1)) FOR [IsActive];
END
GO
