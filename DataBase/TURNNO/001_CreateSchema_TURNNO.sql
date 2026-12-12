/****** Object:  Schema [TURNNO]    Script Date: 06/10/2026 ******/
IF NOT EXISTS (
    SELECT 1
    FROM sys.schemas
    WHERE [name] = N'TURNNO'
)
BEGIN
    EXEC(N'CREATE SCHEMA [TURNNO]');
END
GO
