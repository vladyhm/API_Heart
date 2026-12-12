/* SPEC005 — migración incremental preparada, NO ejecutada.
   Employees y RegisterEmployee se revisaron en MarVirtualDb.
   No ejecutar en TEST/producción sin autorización de despliegue separada.
   Aplicar antes de publicar API; las versiones anteriores omiten @Phone.
   Una sola escritura mantiene atomicidad del alta; duplicados no actualizan.
   Si el esquema cambia desde la revisión, detener y comparar antes de aplicar.
*/
IF OBJECT_ID(N'TURNNO.Employees', N'U') IS NULL
    THROW 50001, N'Falta la tabla Employees revisada.', 1;
IF COL_LENGTH(N'TURNNO.Employees', N'Phone') IS NULL
    ALTER TABLE [TURNNO].[Employees] ADD [Phone] VARCHAR(10) NULL;
ELSE IF NOT EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'TURNNO.Employees') AND name = N'Phone'
      AND system_type_id = TYPE_ID(N'varchar') AND max_length = 10 AND is_nullable = 1
)
    THROW 50002, N'Phone existente no corresponde al contrato aprobado; revisar sin duplicar.', 1;
GO
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints
    WHERE parent_object_id = OBJECT_ID(N'TURNNO.Employees') AND name = N'CK_Employees_Phone_ASCII10')
    ALTER TABLE [TURNNO].[Employees] WITH CHECK ADD CONSTRAINT [CK_Employees_Phone_ASCII10]
    CHECK ([Phone] IS NULL OR (DATALENGTH([Phone]) = 10 AND [Phone] COLLATE Latin1_General_BIN2 NOT LIKE '%[^0-9]%'));
GO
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
    @BirthDate DATE,
    @Phone NVARCHAR(MAX) = NULL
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

        -- No truncar antes de validar: @Phone recibe el texto completo.
        SET @Phone = NULLIF(LTRIM(RTRIM(@Phone)), N'');
        IF @Phone IS NOT NULL
        BEGIN
            SET @Phone = REPLACE(REPLACE(REPLACE(REPLACE(@Phone, N' ', N''), N'-', N''), N'(', N''), N')', N'');
            IF DATALENGTH(@Phone) <> 20
               OR @Phone COLLATE Latin1_General_BIN2 LIKE N'%[^0-9]%'
            BEGIN
                SELECT CAST(NULL AS BIGINT) AS EmployeeId, CAST(2 AS INT) AS ResultCode,
                    CAST(N'Telefono debe contener exactamente diez digitos ASCII.' AS NVARCHAR(250)) AS ResultMessage;
                RETURN;
            END
        END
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
            [BirthDate],
            [Phone]
        )
        VALUES
        (
            @FirstName,
            @FirstLastName,
            @SecondLastName,
            @Curp,
            @BirthDate,
            @Phone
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
