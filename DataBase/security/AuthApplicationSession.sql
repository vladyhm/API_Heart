/* SPEC005 — decisión de cambios mínimos después de revisar SP reales.
   Este archivo NO ejecuta cambios ni reemplaza procedimientos existentes.

   Auth_GetUserWithRoles(@UserName nvarchar(100), @ApplicationId GUID):
   JOIN ApplicationUsers por UserId/ApplicationId con IsActive=1;
   LEFT JOIN UserRoles/Roles restringidos por ApplicationId.
   Usuario retornado acredita membresía aunque la lista de roles sea vacía.
   La ausencia de usuario impide login/refresh; roles vacíos no la sustituyen.

   Auth_GetRefreshToken(@TokenHash varbinary(32), @ApplicationId GUID)
   busca ambos valores. Auth_SaveRefreshToken guarda ApplicationId junto
   al hash. Auth_RevokeRefreshToken(@Id GUID, @ApplicationId GUID) revoca
   exclusivamente esa sesión. La API valida expiración/revocación y vuelve
   a consultar membresía, roles y estado antes de rotar.

   FK compuesta UserRoles(ApplicationId,RoleId) -> Roles(ApplicationId,Id).
   trg_RoleScreens_EnforceSameApp impide roles/pantallas de distinta app.

   No se requiere ALTER de estos SP/tablas: reutilizar contratos actuales.
   No agregar asignaciones automáticas ni conceder EXECUTE con este archivo.
   Permisos de identidad desplegada y ejecución SQL aislada aún pendientes.
*/
