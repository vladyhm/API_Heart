# Validación OCR con fotografías

El ejecutable de pruebas admite una prueba de integración explícita que compara
nombre, ambos apellidos, CURP y fecha de nacimiento contra valores esperados.
Un HTTP 200 por sí solo no cuenta como PASS. Los archivos JPG se procesan en orden
y el código de salida es 1 si alguna imagen tiene datos incorrectos o faltantes.
La prueba no registra empleados ni modifica la base de datos.

Desde la raíz del repositorio:

```powershell
dotnet run --project API/Mantarraya.Auth.Api.Tests -- --ocr-images TurnnoKiosk/ImagesTest API/artifacts/ocr-images API/artifacts/ocr-images/expected.json
```

`expected.json` contiene `nombre`, `primerApellido`, `segundoApellido`, `curp` y
`fechaNacimiento` (AAAA-MM-DD). Esta modalidad compara todas las fotos de una
misma credencial con ese archivo. Para distintas personas, ejecutar cada lote
por separado con sus propios valores esperados.

La modalidad directa usa la autenticación local de Azure y los secretos
`turnno-document-intelligence-endpoint` y `turnno-document-intelligence-key` de
`kv-mantarraya`. También admite las variables locales `TURNNO_OCR_ENDPOINT` y
`TURNNO_OCR_KEY`. Guarda la respuesta original de Azure, las líneas enviadas al
parser y un reporte por foto en `API/artifacts/`, ignorado por Git.

Para reevaluar el parser con respuestas ya capturadas, sin nuevas llamadas:

```powershell
dotnet run --project API/Mantarraya.Auth.Api.Tests -- --ocr-images TurnnoKiosk/ImagesTest API/artifacts/ocr-images API/artifacts/ocr-images/expected.json --replay
```

Para comprobar el endpoint desplegado, guardar solamente el token en un archivo
local fuera de Git y agregar `--api-url <URL base de TEST> --token-file <ruta>`.
Esta modalidad envía las fotos en multipart con el campo `image` y guarda la
respuesta de la API; no tiene acceso al texto original de Azure.

Para comprobar la recuperación con la implementación compartida de preparación
y combinación de lecturas, agregar `--fallback --delay-seconds 15`. La pausa se
usa únicamente en el comparador para espaciar el lote; la recuperación de
producción comparte un máximo de 30 segundos entre las dos lecturas.

Para preparar un lote con orientación corregida, JPEG 95 y lado mayor de 3200:

```powershell
dotnet run --project API/Mantarraya.Auth.Api.Tests -- --prepare-ocr-images TurnnoKiosk/ImagesTest API/artifacts/ocr-prepared-3200 3200
```

## Verificación del 7 de octubre de 2026

- Encontradas cinco fotografías en `TurnnoKiosk/ImagesTest`, todas de la misma
  credencial. Se revisaron visualmente para establecer los valores esperados.
- Se usó un token TEST local para las llamadas reales. El lote original pasó
  4/5: `20261007_082628.jpg` no devolvió CURP.
- El lote preparado a 3200 px pasó 5/5, comparando exactamente los cinco campos.
- La política de recuperación pasó 5/5 con las fotos originales contra TEST:
  cuatro primeras lecturas completas y una segunda lectura que recuperó CURP.
- También se reprodujo Azure 429 durante un lote adicional. Ese error indica
  saturación del servicio y no una fotografía incorrecta.
- Pasaron 26 pruebas de backend y 36 pruebas unitarias de Android. Los ajustes
  del backend están en el código local y en el paquete de publicación; no se
  desplegaron en Azure con el token de la API.
- El reporte detallado está en
  `specs/002-employee-registration-ine-ocr-db/ocr-reliability-2026-10-07.md`.
