# Verificación de Development — RAG-ZonaAzul

Fecha: 2026-12-15.

Se compiló una copia local del código fuente de este recurso compartido mediante `dotnet publish` en Docker (.NET 8, Linux ARM64). `Program.cs`, el controlador y el repositorio se compararon byte por byte con la copia compilada. La compilación terminó sin errores; emitió advertencias preexistentes de paquetes y nulabilidad.

Candidato: imagen `mantarraya-api-dev:zonaazul-verificacion`, ID de manifiesto `sha256:bbb2046e7e867bf3f41a89c71abb0573d05156b8701f9023f5a0dd041a70e9ed`.

Se inició una instancia temporal local en `127.0.0.1:15018`, conectada a la base Docker `MarVirtualDb_Dev` con el usuario limitado de ZonaAzul. El contenedor de verificación se eliminó al terminar. No se modificaron registros durante las pruebas.

Resultados: 5 de 5 pruebas de integración correctas:

1. Documento Swagger `RAG-ZonaAzul` con sus dos endpoints.
2. Selector Swagger con `RAG-ZonaAzul` y documento `Auth` disponible.
3. Códigos inválidos rechazados con 400.
4. Datos y fotografía de códigos inexistentes con 404 y respuestas sin caché.
5. Datos de Diana y fotografía servida por el SP idéntica al archivo original.

Además, los documentos Swagger `RAG-MarVirtual` y `RAG-RUTTO` siguieron disponibles.

Se preservaron los cambios que ya existían en `Program.cs`; esta tarea agregó únicamente tres líneas de registro en ese archivo.

Alcance: código fuente actualizado en SMB y smoke de Development sobre la copia compilada localmente. No se publicó ni reinició la instancia de IIS/servicio de Windows. Para que esa instancia muestre el nuevo grupo, debe desplegarse esta versión mediante su proceso habitual y configurarse el acceso al SP en su base de destino.
