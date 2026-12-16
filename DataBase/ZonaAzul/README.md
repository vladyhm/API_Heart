# RAG-ZonaAzul

Este módulo agrega la consulta pública de tarjetas digitales por código RFID/NFC.

## Código y Swagger

- `Mantarraya.Auth.Api/Controllers/Rag/ZonaAzulController.cs`: endpoints HTTP.
- `Mantarraya.Auth.Api/Data/ZonaAzulRepository.cs`: ejecución parametrizada del SP.
- `Mantarraya.Auth.Api/Program.cs`: registro de DI, documento y selector de Swagger **RAG-ZonaAzul**.

Rutas:

```text
GET /api/zona-azul/contactos/{codigo}
GET /api/zona-azul/contactos/{codigo}/foto
GET /swagger/RAG-ZonaAzul/swagger.json
```

En Swagger, elegir **RAG-ZonaAzul** en **Select a definition**. Los endpoints no requieren login porque el enlace de la tarjeta permite consultar ese contacto. Códigos inválidos: 400; inexistentes o inactivos: 404; error SQL: 503. Las respuestas no se almacenan en caché.

## Base de datos y configuración

`001_zona_azul.sql` crea el esquema `ZonaAzul`, la tabla `Usuarios`, el SP `ObtenerUsuarioPorCodigoRFID` y el rol `ZonaAzulLector`. Ejecutar en la base de desarrollo seleccionada con un cliente que soporte `GO`. No elimina usuarios ni carga fotografías de ejemplo.

El repositorio usa `ZonaAzul:ConnectionString`; si no se configura, usa `Sql:ConnectionString` o `ConnectionStrings:DefaultConnection`, siguiendo el patrón existente del API. En variables de entorno, el nombre específico es `ZonaAzul__ConnectionString`. Configurar secretos por el mecanismo privado del servidor; este directorio no contiene credenciales. El usuario SQL debe tener permiso de ejecutar el SP; se puede añadir al rol `ZonaAzulLector`.

La fotografía vive en `Usuarios.Fotografia` (`varbinary(max)`), con MIME JPEG, PNG o WebP en `FotografiaTipo`, máximo 5 MB. El frontend toma el código del enlace `/?codigo=CODIGO_RFID` y recibe la URL de la fotografía en `fotoUrl`.

## Compilar y comprobar

Desde la raíz `API_dev`:

```text
dotnet build Mantarraya.Auth.Api/Mantarraya.Auth.Api.csproj
```

Tras publicar/iniciar esta versión del API, ejecutar la prueba de integración con Node.js 22 o posterior. En PowerShell, sustituir el puerto por el de la instancia a verificar:

```powershell
$env:API_TEST_URL = 'http://localhost:PUERTO'
node --test .\Mantarraya.Auth.Api.Tests\ZonaAzul\api.integration.test.mjs
```

Opcionalmente definir `API_TEST_CODIGO`, `API_TEST_NOMBRE` y `API_TEST_FOTO` para verificar un usuario existente y comparar los bytes de su foto con un archivo local. Las pruebas no modifican datos.

La copia en este recurso compartido actualiza el código fuente; la instancia IIS/servicio que lo publique debe reconstruirse y reiniciarse para mostrar el grupo nuevo.
