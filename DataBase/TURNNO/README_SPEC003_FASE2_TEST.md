# SPEC 003 — FASE 2: validación manual en TEST

Estos scripts se deben revisar y ejecutar manualmente en TEST por el responsable
de la base de datos. Codex no los ejecuta contra TEST.

## Orden de aplicación

1. `004_CreateTable_EmployeeBiometrics.sql`
2. `005_CreateSP_GetEmployeeBiometric.sql`
3. `006_CreateSP_UpsertEmployeeBiometric.sql`
4. `007_CreateSP_UpdateEnrollmentStatus.sql`

## Verificaciones SQL

```sql
SELECT OBJECT_ID(N'TURNNO.EmployeeBiometrics') AS EmployeeBiometricsObjectId;
SELECT name, is_unique, filter_definition
FROM sys.indexes
WHERE object_id = OBJECT_ID(N'TURNNO.EmployeeBiometrics');

SELECT OBJECT_DEFINITION(OBJECT_ID(N'TURNNO.GetEmployeeBiometric'));
SELECT OBJECT_DEFINITION(OBJECT_ID(N'TURNNO.UpsertEmployeeBiometric'));
SELECT OBJECT_DEFINITION(OBJECT_ID(N'TURNNO.UpdateEnrollmentStatus'));
```

## Secretos requeridos en Key Vault

- `turnno-face-endpoint`
- `turnno-face-key`
- `turnno-face-person-group-id`
- `turnno-face-recognition-model`
- `turnno-face-detection-model`

Los valores no deben aparecer en logs ni en Swagger.

## Configuración de polling

La API acepta configuración centralizada:

- `AzureFace:PollingIntervalSeconds` — valor inicial sugerido: `2`.
- `AzureFace:TrainingTimeoutSeconds` — valor inicial sugerido: `60`.

## Validación de API

En Swagger `RAG-TURNNO`, validar:

```http
POST /api/rag-turnno/face-enrollment-service
```

Multipart requerido: `employeeId`, `frontal`, `derecha`, `izquierda`.

Validar los casos siguientes:

1. Employee nuevo sin relación biométrica: crea relación y enrola.
2. Employee `PENDING`: reanuda con el mismo EmployeeId.
3. Employee `FAILED`: reintenta y reutiliza referencias Azure válidas.
4. Employee `ENROLLED`: responde `ENROLLMENT_ALREADY_COMPLETED`, no crea
   Person, no agrega persistedFace y no modifica `EmployeeBiometrics`.
5. PersonGroup existente e inexistente.
6. Training `running`, `succeeded`, `failed`, timeout y retry.
7. Doble solicitud y concurrencia.

La API debe devolver en éxito únicamente `success`, `employeeId`,
`enrollmentStatus`, `code` y `message`; no debe devolver AzurePersonId,
PersonGroupId, secretos, imágenes ni stack traces.
