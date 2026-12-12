/****** Object:  StoredProcedure [TURNNO].[RegisterEmployee]    Script Date: 06/10/2026 ******/
SET ANSI_NULLS ON
GO
SET QUOTED_IDENTIFIER ON
GO

CREATE OR ALTER PROCEDURE [TURNNO].[RegisterEmployee]
(
    @FirstName NVARCHAR(100),
    @FirstLastName NVARCHAR(100),
    @SecondLastName NVARCHAR(100) = NULL,
    @Curp CHAR(18),
    @BirthDate DATE
)
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @EmployeeId BIGINT = NULL;
    DECLARE @ResultCode INT = -1;
    DECLARE @ResultMessage NVARCHAR(250) = N'Error inesperado de base de datos.';

    BEGIN TRY
        SET @FirstName = NULLIF(LTRIM(RTRIM(@FirstName)), N'');
        SET @FirstLastName = NULLIF(LTRIM(RTRIM(@FirstLastName)), N'');
        SET @SecondLastName = NULLIF(LTRIM(RTRIM(@SecondLastName)), N'');
        SET @Curp = UPPER(LTRIM(RTRIM(@Curp)));

        IF @FirstName IS NULL
           OR @FirstLastName IS NULL
           OR @Curp IS NULL
           OR LEN(@Curp) <> 18
           OR @BirthDate IS NULL
           OR @BirthDate > CONVERT(date, SYSUTCDATETIME())
           OR @Curp COLLATE Latin1_General_BIN2 NOT LIKE
              '[A-Z][A-Z][A-Z][A-Z][0-9][0-9][0-9][0-9][0-9][0-9][HM][A-Z][A-Z][A-Z][A-Z][A-Z][A-Z0-9][A-Z0-9]'
        BEGIN
            SELECT
                CAST(NULL AS BIGINT) AS EmployeeId,
                CAST(2 AS INT) AS ResultCode,
                CAST(N'Datos requeridos inválidos o faltantes.' AS NVARCHAR(250)) AS ResultMessage;
            RETURN;
        END

        IF EXISTS (
            SELECT 1
            FROM [TURNNO].[Employees]
            WHERE [Curp] = @Curp
        )
        BEGIN
            SELECT @EmployeeId = [EmployeeId]
            FROM [TURNNO].[Employees]
            WHERE [Curp] = @Curp;

            SELECT
                CAST(@EmployeeId AS BIGINT) AS EmployeeId,
                CAST(1 AS INT) AS ResultCode,
                CAST(N'El empleado ya se encuentra registrado.' AS NVARCHAR(250)) AS ResultMessage;
            RETURN;
        END

        INSERT INTO [TURNNO].[Employees]
        (
            [FirstName],
            [FirstLastName],
            [SecondLastName],
            [Curp],
            [BirthDate]
        )
        VALUES
        (
            @FirstName,
            @FirstLastName,
            @SecondLastName,
            @Curp,
            @BirthDate
        );

        SET @EmployeeId = CAST(SCOPE_IDENTITY() AS BIGINT);
        SET @ResultCode = 0;
        SET @ResultMessage = N'Registro exitoso.';

        SELECT
            CAST(@EmployeeId AS BIGINT) AS EmployeeId,
            CAST(@ResultCode AS INT) AS ResultCode,
            CAST(@ResultMessage AS NVARCHAR(250)) AS ResultMessage;
    END TRY
    BEGIN CATCH
        IF ERROR_NUMBER() IN (2601, 2627)
        BEGIN
            SELECT @EmployeeId = [EmployeeId]
            FROM [TURNNO].[Employees]
            WHERE [Curp] = @Curp;

            IF @EmployeeId IS NOT NULL
            BEGIN
                SELECT
                    CAST(@EmployeeId AS BIGINT) AS EmployeeId,
                    CAST(1 AS INT) AS ResultCode,
                    CAST(N'El empleado ya se encuentra registrado.' AS NVARCHAR(250)) AS ResultMessage;
                RETURN;
            END
        END

        SELECT
            CAST(NULL AS BIGINT) AS EmployeeId,
            CAST(-1 AS INT) AS ResultCode,
            CAST(N'Error inesperado de base de datos.' AS NVARCHAR(250)) AS ResultMessage;
    END CATCH
END
GO
