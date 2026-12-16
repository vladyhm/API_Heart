-- Ejecutar en la base de datos de destino seleccionada en SSMS o sqlcmd.
-- Crea el esquema, la tabla, el SP y el rol de consulta. No elimina datos.
-- Los usuarios y las fotografias se migran por separado.
IF SCHEMA_ID(N'ZonaAzul') IS NULL
    EXEC(N'CREATE SCHEMA ZonaAzul AUTHORIZATION dbo');
GO
IF OBJECT_ID(N'ZonaAzul.Usuarios', N'U') IS NULL
BEGIN
    CREATE TABLE ZonaAzul.Usuarios (
        UsuarioId int IDENTITY(1,1) NOT NULL CONSTRAINT PK_ZonaAzul_Usuarios PRIMARY KEY,
        CodigoRFID varchar(128) COLLATE Latin1_General_100_BIN2 NOT NULL
            CONSTRAINT DF_ZonaAzul_Usuarios_CodigoRFID DEFAULT CONVERT(varchar(36), NEWID()),
        Nombre nvarchar(200) NOT NULL,
        Telefono nvarchar(50) NOT NULL,
        CorreoElectronico nvarchar(254) NOT NULL,
        Direccion nvarchar(500) NOT NULL,
        Fotografia varbinary(max) NULL,
        FotografiaTipo varchar(20) NULL,
        Activo bit NOT NULL CONSTRAINT DF_ZonaAzul_Usuarios_Activo DEFAULT 1,
        FechaCreacion datetime2(0) NOT NULL CONSTRAINT DF_ZonaAzul_Usuarios_Fecha DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_ZonaAzul_Usuarios_CodigoRFID UNIQUE (CodigoRFID),
        CONSTRAINT CK_ZonaAzul_Usuarios_CodigoRFID CHECK (
            DATALENGTH(CodigoRFID) BETWEEN 1 AND 128
            AND CodigoRFID NOT LIKE '%[^a-zA-Z0-9_-]%' COLLATE Latin1_General_100_BIN2),
        CONSTRAINT CK_ZonaAzul_Usuarios_Fotografia CHECK (
            (Fotografia IS NULL AND FotografiaTipo IS NULL) OR
            (Fotografia IS NOT NULL AND FotografiaTipo IS NOT NULL
             AND DATALENGTH(Fotografia) BETWEEN 1 AND 5242880
             AND FotografiaTipo IN ('image/jpeg', 'image/png', 'image/webp')))
    );
END;
GO
CREATE OR ALTER PROCEDURE ZonaAzul.ObtenerUsuarioPorCodigoRFID
    @CodigoRFID varchar(128),
    @IncluirFotografia bit = 0
AS
BEGIN
    SET NOCOUNT ON;
    SELECT Nombre AS nombre,
           Telefono AS telefono,
           CorreoElectronico AS correo,
           Direccion AS direccion,
           CAST(CASE WHEN Fotografia IS NULL THEN 0 ELSE 1 END AS bit) AS tieneFotografia,
           CASE WHEN @IncluirFotografia = 1 THEN Fotografia END AS fotografia,
           FotografiaTipo AS fotografiaTipo
    FROM ZonaAzul.Usuarios
    WHERE CodigoRFID = @CodigoRFID AND Activo = 1;
END;
GO
IF DATABASE_PRINCIPAL_ID(N'ZonaAzulLector') IS NULL
    CREATE ROLE ZonaAzulLector AUTHORIZATION dbo;
GO
GRANT EXECUTE ON OBJECT::ZonaAzul.ObtenerUsuarioPorCodigoRFID TO ZonaAzulLector;
GO
