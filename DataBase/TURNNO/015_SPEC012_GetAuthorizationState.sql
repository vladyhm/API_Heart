-- SPEC012 / T008. Consulta interna, no crea solicitud, autorización, Face ni asistencia.
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO
CREATE OR ALTER PROCEDURE TURNNO.KioskDevice_GetAuthorizationState
    @AndroidId nvarchar(100), @DeviceKeyId nvarchar(128), @Fingerprint char(64)
AS
BEGIN
    SET NOCOUNT ON;
    IF EXISTS (SELECT 1 FROM TURNNO.KioskDevice WHERE AndroidId=@AndroidId AND DeviceKeyId=@DeviceKeyId AND KeyFingerprint=@Fingerprint)
    BEGIN
        SELECT KioskDeviceId,AndroidId,DeviceKeyId,PublicKey,KeyFingerprint,Status,CAST(NULL AS nvarchar(12)) AS CandidateStatus
        FROM TURNNO.KioskDevice
        WHERE AndroidId=@AndroidId AND DeviceKeyId=@DeviceKeyId AND KeyFingerprint=@Fingerprint;
        RETURN;
    END;
    -- Ningún metadato de otra llave/fila se proyecta por AndroidId solamente.
    SELECT TOP (1) CAST(NULL AS bigint) AS KioskDeviceId,AndroidId,DeviceKeyId,PublicKey,
        KeyFingerprint,CAST(NULL AS nvarchar(10)) AS Status,Status AS CandidateStatus
    FROM TURNNO.KioskDevicePreRegistration
    WHERE AndroidId=@AndroidId AND DeviceKeyId=@DeviceKeyId AND KeyFingerprint=@Fingerprint
    ORDER BY RequestCycle DESC,RequestSequence DESC;
END;
GO
