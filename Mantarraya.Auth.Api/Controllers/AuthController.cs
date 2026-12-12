using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Auth;
using Mantarraya.Auth.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.IdentityModel.Tokens;


namespace Mantarraya.Auth.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [ApiExplorerSettings(GroupName = "Auth")]
    public class AuthController : ControllerBase
    {
        private readonly AuthRepository _repo;
        private readonly PasswordHasher _hasher;
        private readonly UserUrlConfirmationCipher _userUrlConfirmationCipher;
        private readonly IEmailQueue _emailQueue;
        private readonly IWebHostEnvironment _environment;
        private readonly IConfiguration _config;
        private readonly NotificationsDispatchService _notificationsDispatchService;
        private readonly IGoogleIdTokenValidator? _googleIdTokenValidator;

        public AuthController(AuthRepository repo, PasswordHasher hasher, UserUrlConfirmationCipher userUrlConfirmationCipher, IEmailQueue emailQueue, IWebHostEnvironment environment, IConfiguration config, NotificationsDispatchService notificationsDispatchService, IGoogleIdTokenValidator? googleIdTokenValidator = null)
        {
            _repo = repo;
            _hasher = hasher;
            _userUrlConfirmationCipher = userUrlConfirmationCipher;
            _emailQueue = emailQueue;
            _environment = environment;
            _config = config;
            _notificationsDispatchService = notificationsDispatchService;
            _googleIdTokenValidator = googleIdTokenValidator;
        }

        public record RegisterRequest(string UserName, string Email, string Password, string RoleName, string ApplicationCode, string? Name, string? Phone, int? CompanyId);
        // UserName and Password are optional only for the intentionally public
        // GUEST login path. Regular login still validates both credentials below.
        public record LoginRequest(string? UserName, string? Password, string ApplicationCode);
        public record RefreshRequest(string RefreshToken, string ApplicationCode);
        public record ChangePasswordRequest(string TargetUserId, string NewPassword);
        public record UpdateSalesActivationRequest(string TargetUserId, int SalesActivationStatus);
        public record UpdateBlockedStatusRequest(string TargetUserId, int IsBlocked);
        public record UpdateDeletedStatusRequest(string TargetUserId, int IsDeleted);
        public record UpdateUserByActionRequest(string Action, string TargetUserId, int Value);
        public record DeviceRegistrationRequest(Guid UserId, string InstallationId, string PushToken, string Platform, string? AppVersion);
        public record PasswordRecoveryRequest(string UserEmail);
        public record PasswordRecoveryResetRequest(string UserEmail, string Codigo, string NewPassword);

        private static bool IsSysAdminPublicRole(string? roleName) =>
            string.Equals(roleName?.Trim(), "SysAdmin", StringComparison.OrdinalIgnoreCase);

        [HttpPost("register")]
        public async Task<IActionResult> Register(RegisterRequest request)
        {
            // SysAdmin solo se asigna por un operador autorizado; ni siquiera hash/lecturas antes de la guarda.
            if (IsSysAdminPublicRole(request.RoleName))
                return StatusCode(StatusCodes.Status403Forbidden,
                    new Models.Turnno.KioskDeviceApiError("USER_ACCESS", "ROLE_NOT_PUBLICLY_ASSIGNABLE"));

            var (hash, salt) = _hasher.HashPassword(request.Password);

            try
            {
                if (string.IsNullOrWhiteSpace(request.ApplicationCode))
                    return BadRequest("ApplicationCode is required");

                var applicationId = await _repo.ResolveApplicationIdAsync(request.ApplicationCode);
                if (!applicationId.HasValue)
                    return BadRequest("Invalid application");

                if (applicationId.Value != _repo.ApplicationId)
                    return Unauthorized("Application not allowed");

                await _repo.CreateUserAsync(
                    request.UserName,
                    request.Email,
                    request.Name,
                    request.Phone,
                    request.CompanyId,
                    hash,
                    salt,
                    applicationId.Value);
                await _repo.AssignRoleAsync(request.UserName, request.RoleName, applicationId.Value);

                var (createdUser, _) = await _repo.GetUserWithRolesAsync(
                    request.UserName,
                    applicationId.Value);

                if (createdUser is null)
                    return StatusCode(StatusCodes.Status500InternalServerError, "User was created but could not be loaded.");

                var userUrlConfirmation = _userUrlConfirmationCipher.Encrypt(
                    createdUser.Id,
                    createdUser.Email,
                    DateTimeOffset.UtcNow);

                var updateUrlResult = await _repo.UpdateUrlConfirmationAsync(
                    createdUser.Id.ToString(),
                    userUrlConfirmation);

                if (updateUrlResult == null || !updateUrlResult.IsSuccess)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError,
                        updateUrlResult?.Message ?? "The confirmation URL could not be generated.");
                }

                var confirmationUrl = BuildConfirmationUrl(userUrlConfirmation);
                var userName = request.Name ?? createdUser.UserName;
                var notificationHtml = await RenderHtmlTemplateAsync(
                    "NotificacionEmail.html",
                    ("{{NOMBRE_USUARIO}}", userName),
                    ("{{LINK_ACTIVACION}}", confirmationUrl));

                await _emailQueue.QueueAsync(
                    new QueuedEmailMessage(
                        createdUser.Email,
                        Cc: null,
                        Bcc: GetRegistrationEmailBccList(),
                        "Activa tu cuenta en TPRefacciones",
                        notificationHtml),
                    CancellationToken.None);

                await _notificationsDispatchService.SendPushByActionInBackgroundAsync("registro_usuario");
            }
            catch (Exception ex)
            {
                // Ideal: mapear mensajes más finos
                return BadRequest(ex.Message);
            }

            return Ok("User created and role assigned");
        }

        private const string RuttoApplicationCode = "RUTTO";
        private const string RuttoDenied = "No se pudo iniciar sesión.";
        private const string RuttoUnavailable = "El servicio de autenticación no está disponible.";
        private static readonly byte[] UnmatchedPasswordHash = new byte[32];
        private static readonly byte[] UnmatchedPasswordSalt = RandomNumberGenerator.GetBytes(16);

        private static bool IsRuttoApplication(string? code) =>
            string.Equals(code?.Trim(), RuttoApplicationCode, StringComparison.OrdinalIgnoreCase);

        private async Task<Guid?> ResolveRuttoCompanyAsync(Guid applicationId)
        {
            if (!Guid.TryParse(_config["Auth:RUTTO:DefaultCompanyId"], out var companyId) || companyId == Guid.Empty)
                return null;

            return await _repo.IsRuttoCompanyEnabledAsync(applicationId, companyId) ? companyId : null;
        }

        private async Task<List<string>> GetAuthorizedRuttoRolesAsync(
            AuthRepository.UserWithRoleRow user, List<string> roles, Guid companyId)
        {
            var authorized = new List<string>(2);
            if (roles.Contains("Administrador", StringComparer.OrdinalIgnoreCase))
                authorized.Add("Administrador");
            if (roles.Contains("Operador", StringComparer.OrdinalIgnoreCase)
                && await _repo.IsRuttoOperatorActiveAsync(user.Id, companyId))
                authorized.Add("Operador");

            return authorized;
        }

        private async Task<IActionResult> LoginRuttoAsync(LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrWhiteSpace(request.Password)
                || request.UserName.Trim().Length > 512)
                return BadRequest(RuttoDenied);

            try
            {
                var applicationId = await _repo.ResolveApplicationIdAsync(RuttoApplicationCode);
                if (!applicationId.HasValue)
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, RuttoUnavailable);
                var companyId = await ResolveRuttoCompanyAsync(applicationId.Value);
                if (!companyId.HasValue)
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, RuttoUnavailable);

                var (user, roles) = await _repo.GetRuttoLoginUserAsync(request.UserName.Trim(), applicationId.Value);
                var validPassword = _hasher.VerifyPassword(request.Password,
                    user?.PasswordHash ?? UnmatchedPasswordHash,
                    user?.PasswordSalt ?? UnmatchedPasswordSalt);
                if (user is null || !validPassword || !IsSessionUserActive(user))
                    return Unauthorized(RuttoDenied);

                var authorized = await GetAuthorizedRuttoRolesAsync(user, roles, companyId.Value);
                if (authorized.Count == 0)
                    return Unauthorized(RuttoDenied);

                var accessToken = GenerateJwtToken(user.Id, user.UserName, user.Email, authorized,
                    applicationId.Value, RuttoApplicationCode, companyId);
                var refreshToken = GenerateRuttoRefreshToken(companyId.Value);
                var expiresAt = DateTime.UtcNow.AddDays(int.Parse(_config["Jwt:RefreshTokenDays"]!));

                await _repo.LogLoginAsync(user.Id);
                await _repo.SaveRefreshTokenAsync(user.Id, HashRefreshToken(refreshToken), expiresAt, applicationId.Value);
                return RuttoSession(user.Id, user.UserName, user.Email, authorized, companyId.Value, accessToken, refreshToken);
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, RuttoUnavailable);
            }
        }

        private async Task<IActionResult> RefreshRuttoAsync(string presentedToken)
        {
            if (!TryReadRuttoRefreshCompany(presentedToken, out var issuedCompanyId))
                return Unauthorized(RuttoDenied);

            try
            {
                var applicationId = await _repo.ResolveApplicationIdAsync(RuttoApplicationCode);
                if (!applicationId.HasValue)
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, RuttoUnavailable);
                var companyId = await ResolveRuttoCompanyAsync(applicationId.Value);
                if (!companyId.HasValue)
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, RuttoUnavailable);
                if (companyId.Value != issuedCompanyId)
                    return Unauthorized(RuttoDenied);

                var stored = await _repo.GetRefreshTokenAsync(HashRefreshToken(presentedToken), applicationId.Value);
                if (stored is null || stored.RevokedAt.HasValue || stored.ExpiresAt <= DateTime.UtcNow)
                    return Unauthorized(RuttoDenied);

                var account = await _repo.GetUserByIdAsync(stored.UserId);
                if (account is null || !account.IsActive)
                    return Unauthorized(RuttoDenied);

                var (user, roles) = await _repo.GetUserWithRolesAsync(account.UserName, applicationId.Value);
                if (user is null || user.Id != stored.UserId || !IsSessionUserActive(user))
                    return Unauthorized(RuttoDenied);

                var authorized = await GetAuthorizedRuttoRolesAsync(user, roles, companyId.Value);
                if (authorized.Count == 0)
                    return Unauthorized(RuttoDenied);

                var accessToken = GenerateJwtToken(user.Id, user.UserName, user.Email, authorized,
                    applicationId.Value, RuttoApplicationCode, companyId);
                var refreshToken = GenerateRuttoRefreshToken(companyId.Value);
                var expiresAt = DateTime.UtcNow.AddDays(int.Parse(_config["Jwt:RefreshTokenDays"]!));
                var rotated = await _repo.RotateRuttoRefreshTokenAsync(stored.Id, user.Id, applicationId.Value,
                    HashRefreshToken(refreshToken), expiresAt);
                return rotated
                    ? RuttoSession(user.Id, user.UserName, user.Email, authorized, companyId.Value, accessToken, refreshToken)
                    : Unauthorized(RuttoDenied);
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, RuttoUnavailable);
            }
        }

        private IActionResult RuttoSession(Guid userId, string userName, string email, List<string> roles,
            Guid companyId, string accessToken, string refreshToken) =>
            Ok(new
            {
                token = accessToken,
                accessToken,
                refreshToken,
                user = new { id = userId, userName, email },
                applicationCode = RuttoApplicationCode,
                roles,
                companyId
            });

        // Persist only the hash of the complete token. The embedded context is
        // authenticated by that lookup and is opaque to the browser.
        private static string GenerateRuttoRefreshToken(Guid companyId)
        {
            var bytes = RandomNumberGenerator.GetBytes(80);
            companyId.TryWriteBytes(bytes);
            return Base64UrlEncoder.Encode(bytes);
        }

        private static bool TryReadRuttoRefreshCompany(string token, out Guid companyId)
        {
            companyId = Guid.Empty;
            if (token.Length != 107 || token.Any(static ch =>
                !char.IsAsciiLetterOrDigit(ch) && ch is not '-' and not '_'))
                return false;

            var bytes = Base64UrlEncoder.DecodeBytes(token);
            if (bytes.Length != 80)
                return false;
            companyId = new Guid(bytes.AsSpan(0, 16));
            return companyId != Guid.Empty;
        }

        [HttpPost("login")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status500InternalServerError)]
        public async Task<IActionResult> Login(LoginRequest request)
        {
            if (IsRuttoApplication(request.ApplicationCode))
                return await LoginRuttoAsync(request);

            try
            {
                var isGuestLogin = string.IsNullOrWhiteSpace(request.UserName) &&
                                   string.IsNullOrWhiteSpace(request.Password);
                var applicationCode = request.ApplicationCode;
                Guid? applicationId;

                if (isGuestLogin)
                {
                    applicationId = _repo.ApplicationId;
                    applicationCode = await _repo.GetApplicationCodeAsync(applicationId.Value);
                    if (string.IsNullOrWhiteSpace(applicationCode))
                        return StatusCode(StatusCodes.Status500InternalServerError, "Guest application is not configured.");
                    if (IsRuttoApplication(applicationCode))
                        return Unauthorized(RuttoDenied);
                }
                else if (string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrWhiteSpace(request.Password))
                    return BadRequest("UserName and Password are required for a non-guest login.");
                else if (string.IsNullOrWhiteSpace(applicationCode))
                    return BadRequest("No se pudo iniciar sesion.");

                else
                    applicationId = await _repo.ResolveApplicationIdAsync(applicationCode);

                if (!applicationId.HasValue)
                    return Unauthorized("No se pudo iniciar sesion.");

                // El catálogo activo determina la aplicación; la pertenencia se
                // acredita por Auth_GetUserWithRoles, no por el GUID configurado.
                var userName = isGuestLogin
                    ? _config["Auth:GuestUserName"] ?? "guest"
                    : request.UserName!;

                // Lecturas independientes: ambas deben terminar antes de validar
                // o escribir auditoría/sesiones. No cambiar contratos ni permisos.
                var codeRead = _repo.GetApplicationCodeAsync(applicationId.Value);
                var membershipRead = _repo.GetUserWithRolesAsync(
                    userName,
                    applicationId.Value);
                await Task.WhenAll(codeRead, membershipRead);
                applicationCode = await codeRead;
                if (string.IsNullOrWhiteSpace(applicationCode))
                    return Unauthorized("No se pudo iniciar sesion.");
                // SQL may resolve spellings the route selector does not recognize.
                if (IsRuttoApplication(applicationCode))
                    return Unauthorized(RuttoDenied);
                var (dbUser, roles) = await membershipRead;

                if (dbUser is null)
                    return Unauthorized("No encontramos un usuario registrado con esos datos.");

                if (dbUser.IsDeleted)
                    return Unauthorized("Tu cuenta fue eliminada. Si crees que es un error, contacta a soporte.");

                if (!dbUser.IsActive)
                    return Unauthorized("Tu cuenta esta inactiva. Contacta a soporte para reactivarla.");

                if (dbUser.SalesActivationStatus == null)
                    return Unauthorized("Tu cuenta aun no ha sido verificada por un administrador.");

                if (dbUser.SalesActivationStatus == false)
                    return Unauthorized("Tu cuenta no fue aprobada por un administrador.");

                if (!dbUser.EmailActivated)
                    return Unauthorized("Confirma tu cuenta. Te enviamos un correo para activarla.");

                if (dbUser.IsBlocked)
                    return Unauthorized("Tu cuenta se encuentra bloqueada. Contacta a soporte.");

                if (isGuestLogin && !roles.Contains("GUEST", StringComparer.OrdinalIgnoreCase))
                    return StatusCode(StatusCodes.Status500InternalServerError, "Guest user is not assigned the GUEST role.");

                var isValid = isGuestLogin || _hasher.VerifyPassword(
                    request.Password!,
                    dbUser.PasswordHash,
                    dbUser.PasswordSalt);

                if (!isValid)
                    return Unauthorized("La contrasena es invalida.");

                await _repo.LogLoginAsync(dbUser.Id);

                var accessToken = GenerateJwtToken(
                    dbUser.Id,
                    dbUser.UserName,
                    dbUser.Email,
                    roles,
                    applicationId.Value,
                    applicationCode!);
                var refreshToken = GenerateRefreshToken();
                var refreshTokenHash = HashRefreshToken(refreshToken);
                var refreshDays = int.Parse(_config.GetSection("Jwt")["RefreshTokenDays"]!);

                await _repo.SaveRefreshTokenAsync(
                    dbUser.Id,
                    refreshTokenHash,
                    DateTime.UtcNow.AddDays(refreshDays),
                    applicationId.Value);

                return Ok(new
                {
                    token = accessToken,
                    accessToken,
                    refreshToken,
                    user = new
                    {
                        dbUser.Id,
                        dbUser.UserName,
                        dbUser.Email
                    },
                    applicationCode,
                    roles
                });
            }
            catch
            {
                return StatusCode(StatusCodes.Status500InternalServerError, "No se pudo iniciar sesion.");
            }
        }

        private const string FaroApplicationCode = "ELFARO";

        [HttpPost("login/google/challenge")]
        [AllowAnonymous]
        [ProducesResponseType(typeof(GoogleLoginChallengeResponse), StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        public async Task<IActionResult> CreateGoogleLoginChallenge(
            [FromBody] GoogleLoginChallengeRequest request,
            CancellationToken cancellationToken)
        {
            var isRutto = IsRuttoApplication(request.ApplicationCode);
            if (!HasAllowedGoogleOrigin(isRutto))
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "ORIGIN_NOT_ALLOWED" });

            if (string.IsNullOrWhiteSpace(request.ApplicationCode))
                return BadRequest(new { error = "INVALID_REQUEST" });

            var googleClientId = _config[isRutto ? "Auth:RUTTO:Google:ClientId" : "Auth:Google:ClientId"];
            if (_googleIdTokenValidator is null || string.IsNullOrWhiteSpace(googleClientId))
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });

            try
            {
                var applicationId = await ResolveGoogleApplicationIdAsync(request.ApplicationCode, isRutto);
                if (!applicationId.HasValue)
                    return Unauthorized(new { error = "GOOGLE_LOGIN_DENIED" });
                if (isRutto && !(await ResolveRuttoCompanyAsync(applicationId.Value)).HasValue)
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });

                var nonce = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
                var challengeHash = SHA256.HashData(Encoding.UTF8.GetBytes(nonce));
                var expiresAt = await _repo.StoreGoogleChallengeAsync(applicationId.Value, challengeHash);
                if (!expiresAt.HasValue)
                    return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });

                return Ok(new GoogleLoginChallengeResponse(nonce, DateTime.SpecifyKind(expiresAt.Value, DateTimeKind.Utc)));
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });
            }
        }

        [HttpPost("login/google")]
        [AllowAnonymous]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        [ProducesResponseType(StatusCodes.Status403Forbidden)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        public async Task<IActionResult> LoginWithGoogle(
            [FromBody] GoogleLoginRequest request,
            CancellationToken cancellationToken)
        {
            var isRutto = IsRuttoApplication(request.ApplicationCode);
            if (!HasAllowedGoogleOrigin(isRutto))
                return StatusCode(StatusCodes.Status403Forbidden, new { error = "ORIGIN_NOT_ALLOWED" });

            if (string.IsNullOrWhiteSpace(request.Credential) ||
                string.IsNullOrWhiteSpace(request.ApplicationCode) ||
                request.InvitationCode is { Length: > 512 })
                return BadRequest(new { error = "INVALID_REQUEST" });

            var googleClientId = _config[isRutto ? "Auth:RUTTO:Google:ClientId" : "Auth:Google:ClientId"];
            if (_googleIdTokenValidator is null || string.IsNullOrWhiteSpace(googleClientId))
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });

            Guid? applicationId;
            Guid? companyId = null;
            try
            {
                applicationId = await ResolveGoogleApplicationIdAsync(request.ApplicationCode, isRutto);
                if (isRutto && applicationId.HasValue)
                {
                    companyId = await ResolveRuttoCompanyAsync(applicationId.Value);
                    if (!companyId.HasValue)
                        return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });
                }
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });
            }
            if (!applicationId.HasValue)
                return Unauthorized(new { error = "GOOGLE_LOGIN_DENIED" });

            GoogleVerifiedIdentity? identity;
            try
            {
                identity = isRutto
                    ? await _googleIdTokenValidator.ValidateRuttoAsync(request.Credential, cancellationToken)
                    : await _googleIdTokenValidator.ValidateAsync(request.Credential, cancellationToken);
            }
            catch (HttpRequestException)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });
            }

            if (identity is null)
                return Unauthorized(new { error = "GOOGLE_LOGIN_DENIED" });

            var challengeHash = SHA256.HashData(Encoding.UTF8.GetBytes(identity.Nonce));
            var invitationCodeHash = string.IsNullOrWhiteSpace(request.InvitationCode)
                ? null
                : SHA256.HashData(Encoding.UTF8.GetBytes(request.InvitationCode.Trim()));

            try
            {
                var sessionRows = companyId.HasValue
                    ? await _repo.CompleteRuttoGoogleLoginAsync(applicationId.Value, identity.Subject,
                        challengeHash, invitationCodeHash, companyId.Value)
                    : await _repo.CompleteGoogleLoginAsync(applicationId.Value, identity.Subject,
                        challengeHash, invitationCodeHash);
                if (sessionRows.Count == 0)
                    return Unauthorized(new { error = "GOOGLE_LOGIN_DENIED" });

                var sessionUser = sessionRows[0];
                var roles = sessionRows
                    .Select(row => row.RoleName)
                    .Where(role => !string.IsNullOrWhiteSpace(role))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Cast<string>()
                    .ToList();
                var applicationCode = await _repo.GetApplicationCodeAsync(applicationId.Value);
                var expectedCode = isRutto ? RuttoApplicationCode : FaroApplicationCode;
                if (!string.Equals(applicationCode, expectedCode, StringComparison.OrdinalIgnoreCase))
                    return Unauthorized(new { error = "GOOGLE_LOGIN_DENIED" });

                if (companyId.HasValue)
                {
                    if (roles.Count == 0)
                        return Unauthorized(new { error = "GOOGLE_LOGIN_DENIED" });
                    var ruttoAccessToken = GenerateJwtToken(sessionUser.UserId, sessionUser.UserName, sessionUser.Email,
                        roles, applicationId.Value, RuttoApplicationCode, companyId);
                    var ruttoRefreshToken = GenerateRuttoRefreshToken(companyId.Value);
                    var expiresAt = DateTime.UtcNow.AddDays(int.Parse(_config["Jwt:RefreshTokenDays"]!));
                    await _repo.LogLoginAsync(sessionUser.UserId);
                    await _repo.SaveRefreshTokenAsync(sessionUser.UserId, HashRefreshToken(ruttoRefreshToken),
                        expiresAt, applicationId.Value);
                    return RuttoSession(sessionUser.UserId, sessionUser.UserName, sessionUser.Email,
                        roles, companyId.Value, ruttoAccessToken, ruttoRefreshToken);
                }

                var accessToken = GenerateJwtToken(
                    sessionUser.UserId,
                    sessionUser.UserName,
                    sessionUser.Email,
                    roles,
                    applicationId.Value,
                    applicationCode!);
                var refreshToken = GenerateRefreshToken();
                var refreshTokenHash = HashRefreshToken(refreshToken);
                var refreshDays = int.Parse(_config.GetSection("Jwt")["RefreshTokenDays"]!);

                await _repo.SaveRefreshTokenAsync(
                    sessionUser.UserId,
                    refreshTokenHash,
                    DateTime.UtcNow.AddDays(refreshDays),
                    applicationId.Value);
                await _repo.LogLoginAsync(sessionUser.UserId);

                return Ok(new
                {
                    token = accessToken,
                    accessToken,
                    refreshToken,
                    user = new { id = sessionUser.UserId, sessionUser.UserName, sessionUser.Email },
                    applicationCode,
                    roles
                });
            }
            catch (SqlException ex) when (ex.Number is 51430 or 51431 or 51432 or 2601 or 2627)
            {
                return Unauthorized(new { error = "GOOGLE_LOGIN_DENIED" });
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "GOOGLE_LOGIN_UNAVAILABLE" });
            }
        }

        private bool HasAllowedGoogleOrigin(bool isRutto)
        {
            var requestOrigin = Request.Headers.Origin.ToString();
            var configuredSection = isRutto ? "Auth:RUTTO:Google:AllowedOrigins" : "Cors:AllowedOrigins";
            var allowedOrigins = _config.GetSection(configuredSection).Get<string[]>() ?? Array.Empty<string>();
            return !string.IsNullOrWhiteSpace(requestOrigin) &&
                   allowedOrigins.Any(origin => string.Equals(origin, requestOrigin, StringComparison.Ordinal));
        }

        private async Task<Guid?> ResolveGoogleApplicationIdAsync(string applicationCode, bool isRutto)
        {
            var expectedCode = isRutto ? RuttoApplicationCode : FaroApplicationCode;
            if (!string.Equals(applicationCode.Trim(), expectedCode, StringComparison.OrdinalIgnoreCase))
                return null;

            var applicationId = await _repo.ResolveApplicationIdAsync(expectedCode);
            if (!applicationId.HasValue)
                return null;

            var resolvedCode = await _repo.GetApplicationCodeAsync(applicationId.Value);
            return string.Equals(resolvedCode, expectedCode, StringComparison.OrdinalIgnoreCase)
                ? applicationId
                : null;
        }

        [HttpPost("refresh")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status401Unauthorized)]
        public async Task<IActionResult> Refresh(RefreshRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
                return BadRequest("Refresh token is required");

            if (IsRuttoApplication(request.ApplicationCode))
                return await RefreshRuttoAsync(request.RefreshToken);

            if (string.IsNullOrWhiteSpace(request.ApplicationCode))
                return BadRequest("ApplicationCode is required");

            var applicationId = await _repo.ResolveApplicationIdAsync(request.ApplicationCode);
            if (!applicationId.HasValue)
                return BadRequest("Invalid application");

            var applicationCode = await _repo.GetApplicationCodeAsync(applicationId.Value);
            if (string.IsNullOrWhiteSpace(applicationCode))
                return BadRequest("Invalid application");
            if (IsRuttoApplication(applicationCode))
                return Unauthorized(RuttoDenied);

            var tokenHash = HashRefreshToken(request.RefreshToken);
            var storedToken = await _repo.GetRefreshTokenAsync(tokenHash, applicationId.Value);

            if (storedToken is null)
                return Unauthorized("Invalid refresh token");

            if (storedToken.RevokedAt.HasValue || storedToken.ExpiresAt <= DateTime.UtcNow)
                return Unauthorized("Refresh token expired or revoked");

            var user = await _repo.GetUserByIdAsync(storedToken.UserId);
            if (user is null || !user.IsActive)
                return Unauthorized("User inactive");

            var (member, roles) = await _repo.GetUserWithRolesAsync(user.UserName, applicationId.Value);
            if (member is null || member.Id != user.Id || !IsSessionUserActive(member))
                return Unauthorized("User inactive or application access revoked");

            await _repo.RevokeRefreshTokenAsync(storedToken.Id, applicationId.Value);

            var newRefreshToken = GenerateRefreshToken();
            var newRefreshTokenHash = HashRefreshToken(newRefreshToken);
            var refreshDays = int.Parse(_config.GetSection("Jwt")["RefreshTokenDays"]!);

            await _repo.SaveRefreshTokenAsync(
                user.Id,
                newRefreshTokenHash,
                DateTime.UtcNow.AddDays(refreshDays),
                applicationId.Value);

            await _repo.LogLoginAsync(user.Id);

            var accessToken = GenerateJwtToken(
                user.Id,
                user.UserName,
                user.Email,
                roles,
                applicationId.Value,
                applicationCode);

            return Ok(new
            {
                token = accessToken,
                accessToken,
                refreshToken = newRefreshToken
            });
        }

        [HttpPost("logout")]
        [ProducesResponseType(StatusCodes.Status200OK)]
        [ProducesResponseType(StatusCodes.Status400BadRequest)]
        [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
        public async Task<IActionResult> Logout(RefreshRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.RefreshToken))
                return BadRequest("Refresh token is required");

            if (string.IsNullOrWhiteSpace(request.ApplicationCode))
                return BadRequest("ApplicationCode is required");

            try
            {
                var applicationId = await _repo.ResolveApplicationIdAsync(request.ApplicationCode);
                if (!applicationId.HasValue)
                    return BadRequest("Invalid application");

                var tokenHash = HashRefreshToken(request.RefreshToken);
                var storedToken = await _repo.GetRefreshTokenAsync(tokenHash, applicationId.Value);
                if (storedToken is not null)
                    await _repo.RevokeRefreshTokenAsync(storedToken.Id, applicationId.Value);
                return Ok();
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable, RuttoUnavailable);
            }
        }

        [HttpPost("users-devices-registration")]
        public async Task<IActionResult> UsersDevicesRegistration([FromBody] DeviceRegistrationRequest request)
        {
            if (request.UserId == Guid.Empty)
                return BadRequest("UserId is required.");

            if (string.IsNullOrWhiteSpace(request.InstallationId))
                return BadRequest("InstallationId is required.");

            if (string.IsNullOrWhiteSpace(request.PushToken))
                return BadRequest("PushToken is required.");

            if (string.IsNullOrWhiteSpace(request.Platform))
                return BadRequest("Platform is required.");

            try
            {
                var result = await _repo.UpsertDeviceRegistrationAsync(
                    request.UserId,
                    request.InstallationId,
                    request.PushToken,
                    request.Platform,
                    request.AppVersion);

                if (result == null)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, new
                    {
                        success = false,
                        message = "No response was received from the stored procedure."
                    });
                }

                if (!result.Success)
                {
                    return BadRequest(new
                    {
                        success = result.Success,
                        message = result.Message,
                        action = result.Action
                    });
                }

                return Ok(new
                {
                    success = result.Success,
                    message = result.Message,
                    action = result.Action
                });
            }
            catch (SqlException ex)
            {
                return BadRequest(new
                {
                    success = false,
                    message = ex.Message
                });
            }
        }

        [HttpPost("password-recovery")]
        [AllowAnonymous]
        public async Task<IActionResult> PasswordRecovery([FromBody] PasswordRecoveryRequest request)
        {
            if (request is null)
            {
                return BadRequest(new
                {
                    status = 0,
                    mensaje = "El cuerpo de la solicitud es requerido."
                });
            }

            try
            {
                var normalizedEmail = request.UserEmail?.Trim() ?? string.Empty;
                var result = await _repo.GeneratePasswordRecoveryCodeAsync(normalizedEmail);
                if (result is null)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, new
                    {
                        status = 0,
                        mensaje = "No se recibio respuesta del procedimiento almacenado."
                    });
                }

                if (result.Status == 1)
                {
                    var recoveryHtml = await RenderHtmlTemplateAsync(
                        "recuperaContrasena.html",
                        ("{{codigo}}", result.Codigo ?? string.Empty),
                        ("{{NOMBRE_USUARIO}}", result.Usuario ?? string.Empty));

                    await _emailQueue.QueueAsync(
                        new QueuedEmailMessage(
                            normalizedEmail,
                            Cc: null,
                            Bcc: GetRegistrationEmailBccList(),
                            "Recuperacion de contrasena - TPRefacciones",
                            recoveryHtml),
                        CancellationToken.None);
                }

                return Ok(new
                {
                    status = result.Status,
                    mensaje = result.Mensaje
                });
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    status = 0,
                    mensaje = "Ocurrio un error al procesar la recuperacion de contrasena."
                });
            }
        }

        [HttpPost("password-recovery/reset")]
        [AllowAnonymous]
        public async Task<IActionResult> ResetPasswordByRecoveryCode([FromBody] PasswordRecoveryResetRequest request)
        {
            if (request is null)
            {
                return BadRequest(new
                {
                    status = 0,
                    mensaje = "El cuerpo de la solicitud es requerido."
                });
            }

            try
            {
                var normalizedEmail = request.UserEmail?.Trim() ?? string.Empty;
                var normalizedCode = request.Codigo?.Trim() ?? string.Empty;
                var password = request.NewPassword ?? string.Empty;
                var (newHash, newSalt) = _hasher.HashPassword(password);
                //var (hash, salt) = _hasher.HashPassword(password);


                var result = await _repo.ResetPasswordByRecoveryCodeAsync(
                    normalizedEmail,
                    normalizedCode,
                    password.Length,
                    newHash,
                    newSalt);

                if (result is null)
                {
                    return StatusCode(StatusCodes.Status500InternalServerError, new
                    {
                        status = 0,
                        mensaje = "No se recibio respuesta del procedimiento almacenado."
                    });
                }

                return Ok(new
                {
                    status = result.Status,
                    mensaje = result.Mensaje
                });
            }
            catch (Exception)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    status = 0,
                    mensaje = "Ocurrio un error al restablecer la contrasena."
                });
            }
        }

        [HttpPut("change-password")]
        [Authorize]
        public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.TargetUserId))
                return BadRequest("TargetUserId is required.");

            if (string.IsNullOrWhiteSpace(request.NewPassword))
                return BadRequest("NewPassword is required.");

            if (request.NewPassword.Length < 8)
                return BadRequest("NewPassword must be at least 8 characters.");

            if (!Guid.TryParse(request.TargetUserId, out var targetUserGuid))
                return BadRequest("TargetUserId must be a valid UUID.");

            var user = await _repo.GetUserPasswordDataAsync(targetUserGuid);
            if (user is null || !user.IsActive)
                return Unauthorized("Invalid credentials");

            var (newHash, newSalt) = _hasher.HashPassword(request.NewPassword);
            var updated = await _repo.UpdatePasswordAsync(targetUserGuid, newHash, newSalt);

            if (!updated)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "Password could not be updated."
                });
            }

            return Ok(new
            {
                isSuccess = true,
                message = "Password updated successfully."
            });
        }

        [HttpGet("confirm-email/{token}")]
        [AllowAnonymous]
        public async Task<IActionResult> ConfirmEmail(string token)
        {
            if (string.IsNullOrWhiteSpace(token))
                return await RenderHtmlAsync("LinkExpirado.html");

            try
            {
                var payload = _userUrlConfirmationCipher.Decrypt(token);
                var result = await _repo.ActivateEmailAsync(
                    payload.UserId.ToString(),
                    payload.Email);

                if (result?.Code == 200)
                    return await RenderHtmlAsync(
                        "RegistroVerificado.html",
                        ("{{NOMBRE_USUARIO}}", result.Name ?? string.Empty));
            }
            catch
            {
            }

            return await RenderHtmlAsync("LinkExpirado.html");
        }

        [HttpGet("my-screens")]
        [Authorize]
        public async Task<IActionResult> GetMyScreens()
        {
            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            var applicationIdRaw = User.FindFirst("applicationId")?.Value;

            if (!Guid.TryParse(userIdRaw, out var userId))
                return Unauthorized("Invalid user id in token.");

            if (!Guid.TryParse(applicationIdRaw, out var applicationId))
                return Unauthorized("Invalid application id in token.");

            var screens = await _repo.GetUserScreensAsync(userId, applicationId);

            return Ok(new
            {
                userId,
                applicationId,
                screens
            });
        }

        [HttpPut("sales-activation")]
        [Authorize]
        public async Task<IActionResult> UpdateSalesActivation([FromBody] UpdateSalesActivationRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.TargetUserId))
                return BadRequest("TargetUserId is required.");

            if (request.SalesActivationStatus is < 0 or > 1)
                return BadRequest("SalesActivationStatus must be 0 or 1.");

            var actorUserId =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            var actorEmail =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(actorEmail))
                return Unauthorized("Missing user data in token.");

            var result = await _repo.UpdateSalesActivationAsync(
                actorUserId,
                actorEmail,
                request.TargetUserId,
                request.SalesActivationStatus == 1);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No response was received from the stored procedure."
                });
            }

            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    isSuccess = result.IsSuccess,
                    message = result.Message,
                    errorNumber = result.ErrorNumber
                });
            }

            return Ok(new
            {
                isSuccess = result.IsSuccess,
                message = result.Message,
                errorNumber = result.ErrorNumber,
                targetUserId = result.TargetUserId,
                salesActivationStatus = result.SalesActivationStatus,
                salesActivatedByUserId = result.SalesActivatedByUserId,
                salesActivatedAt = result.SalesActivatedAt
            });
        }

        [HttpPut("user-lock-unlock")]
        [Authorize]
        public async Task<IActionResult> UpdateBlockedStatus([FromBody] UpdateBlockedStatusRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.TargetUserId))
                return BadRequest("TargetUserId is required.");

            if (request.IsBlocked is < 0 or > 1)
                return BadRequest("IsBlocked must be 0 or 1.");

            var actorUserId =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            var actorEmail =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(actorEmail))
                return Unauthorized("Missing user data in token.");

            var result = await _repo.UpdateBlockedStatusAsync(
                actorUserId,
                actorEmail,
                request.TargetUserId,
                request.IsBlocked == 1);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No response was received from the stored procedure."
                });
            }

            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    isSuccess = result.IsSuccess,
                    message = result.Message,
                    errorNumber = result.ErrorNumber
                });
            }

            return Ok(new
            {
                isSuccess = result.IsSuccess,
                message = result.Message,
                errorNumber = result.ErrorNumber,
                targetUserId = result.TargetUserId,
                isBlocked = result.IsBlocked,
                blockedByUserId = result.BlockedByUserId,
                blockedAt = result.BlockedAt
            });
        }

        [HttpPut("user-delete-restore")]
        [Authorize]
        public async Task<IActionResult> UpdateDeletedStatus([FromBody] UpdateDeletedStatusRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.TargetUserId))
                return BadRequest("TargetUserId is required.");

            if (request.IsDeleted is < 0 or > 1)
                return BadRequest("IsDeleted must be 0 or 1.");

            var actorUserId =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            var actorEmail =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(actorEmail))
                return Unauthorized("Missing user data in token.");

            var result = await _repo.UpdateDeletedStatusAsync(
                actorUserId,
                actorEmail,
                request.TargetUserId,
                request.IsDeleted == 1);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No response was received from the stored procedure."
                });
            }

            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    isSuccess = result.IsSuccess,
                    message = result.Message,
                    errorNumber = result.ErrorNumber
                });
            }

            return Ok(new
            {
                isSuccess = result.IsSuccess,
                message = result.Message,
                errorNumber = result.ErrorNumber,
                targetUserId = result.TargetUserId,
                isDeleted = result.IsDeleted,
                deletedByUserId = result.DeletedByUserId,
                deletedAt = result.DeletedAt
            });
        }

        [HttpPut("user-status-action")]
        [Authorize]
        public async Task<IActionResult> UpdateUserByAction([FromBody] UpdateUserByActionRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Action))
                return BadRequest("Action is required.");

            if (string.IsNullOrWhiteSpace(request.TargetUserId))
                return BadRequest("TargetUserId is required.");

            if (request.Value is < 0 or > 1)
                return BadRequest("Value must be 0 or 1.");

            var allowedActions = new[] { "sales-activation", "lock-unlock", "deleted" };
            if (!allowedActions.Contains(request.Action.Trim(), StringComparer.OrdinalIgnoreCase))
                return BadRequest("Action must be one of: sales-activation, lock-unlock, deleted.");

            var actorUserId =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            var actorEmail =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(actorEmail))
                return Unauthorized("Missing user data in token.");

            var result = await _repo.UpdateUserByActionAsync(
                request.Action.Trim(),
                actorUserId,
                actorEmail,
                request.TargetUserId,
                request.Value == 1);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No response was received from the stored procedure."
                });
            }

            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    isSuccess = result.IsSuccess,
                    message = result.Message,
                    errorNumber = result.ErrorNumber
                });
            }

            return Ok(new
            {
                isSuccess = result.IsSuccess,
                message = result.Message,
                errorNumber = result.ErrorNumber,
                targetUserId = result.TargetUserId,
                salesActivationStatus = result.SalesActivationStatus,
                salesActivatedByUserId = result.SalesActivatedByUserId,
                salesActivatedAt = result.SalesActivatedAt,
                isBlocked = result.IsBlocked,
                blockedByUserId = result.BlockedByUserId,
                blockedAt = result.BlockedAt,
                isDeleted = result.IsDeleted,
                deletedByUserId = result.DeletedByUserId,
                deletedAt = result.DeletedAt
            });
        }

        [HttpGet("pending-sales-activation-users")]
        [Authorize]
        public async Task<IActionResult> GetPendingSalesActivationUsers()
        {
            var actorUserId =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            var actorEmail =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(actorEmail))
                return Unauthorized("Missing user data in token.");

            try
            {
                var users = await _repo.GetPendingSalesActivationUsersAsync(actorUserId, actorEmail);
                return Ok(users);
            }
            catch (SqlException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        [HttpGet("sales-activated-users")]
        [Authorize]
        public async Task<IActionResult> GetSalesActivatedUsers()
        {
            var actorUserId =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(ClaimTypes.NameIdentifier)?.Value;

            var actorEmail =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(actorUserId) || string.IsNullOrWhiteSpace(actorEmail))
                return Unauthorized("Missing user data in token.");

            try
            {
                var users = await _repo.GetSalesActivatedUsersAsync(actorUserId, actorEmail);
                return Ok(users);
            }
            catch (SqlException ex)
            {
                return BadRequest(ex.Message);
            }
        }

        private static bool IsSessionUserActive(AuthRepository.UserWithRoleRow user) =>
            user.IsActive && !user.IsDeleted && !user.IsBlocked &&
            user.EmailActivated && user.SalesActivationStatus == true;

        private string GenerateJwtToken(
            Guid userId,
            string userName,
            string email,
            List<string> roles,
            Guid applicationId,
            string applicationCode,
            Guid? companyId = null)
        {
            var jwtSection = _config.GetSection("Jwt");
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSection["Key"]!));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, userId.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, userName),
            new(JwtRegisteredClaimNames.Email, email),
            new("applicationId", applicationId.ToString()),
            new("applicationCode", applicationCode)
        };

            if (companyId.HasValue)
                claims.Add(new Claim("companyId", companyId.Value.ToString()));

            foreach (var role in roles)
            {
                claims.Add(new Claim(ClaimTypes.Role, role));
            }

            var token = new JwtSecurityToken(
                issuer: jwtSection["Issuer"],
                audience: jwtSection["Audience"],
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(double.Parse(jwtSection["ExpiresMinutes"]!)),
                signingCredentials: creds
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }

        private static string GenerateRefreshToken()
        {
            var bytes = RandomNumberGenerator.GetBytes(64);
            return Base64UrlEncoder.Encode(bytes);
        }

        private static byte[] HashRefreshToken(string refreshToken)
        {
            using var sha256 = SHA256.Create();
            return sha256.ComputeHash(Encoding.UTF8.GetBytes(refreshToken));
        }

        private async Task<IActionResult> RenderHtmlAsync(string fileName, params (string Token, string Value)[] replacements)
        {
            var html = await RenderHtmlTemplateAsync(fileName, replacements);
            return Content(html, "text/html; charset=utf-8");
        }

        private string BuildConfirmationUrl(string token)
        {
            var configuredBaseUrl = _config["Auth:ConfirmEmailBaseUrl"];
            if (!string.IsNullOrWhiteSpace(configuredBaseUrl))
            {
                return $"{configuredBaseUrl.TrimEnd('/')}/{Uri.EscapeDataString(token)}";
            }

            var request = HttpContext.Request;
            var baseUrl = $"{request.Scheme}://{request.Host}{request.PathBase}";
            return $"{baseUrl}/api/Auth/confirm-email/{Uri.EscapeDataString(token)}";
        }

        private async Task<string> RenderHtmlTemplateAsync(string fileName, params (string Token, string Value)[] replacements)
        {
            var candidates = new[]
            {
                Path.Combine(_environment.ContentRootPath, "Utilerias", fileName),
                Path.Combine(AppContext.BaseDirectory, "Utilerias", fileName),
                Path.Combine(Directory.GetCurrentDirectory(), "Utilerias", fileName)
            };

            var path = candidates.FirstOrDefault(System.IO.File.Exists);
            if (path == null)
                throw new FileNotFoundException($"HTML template not found: {fileName}");

            var html = await System.IO.File.ReadAllTextAsync(path, Encoding.UTF8);

            foreach (var (token, value) in replacements)
            {
                html = html.Replace(token, value ?? string.Empty, StringComparison.Ordinal);
            }

            return html;
        }

        private List<string>? GetRegistrationEmailBccList()
        {
            var raw = _config["Auth:RegistrationEmailBcc"];
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var recipients = raw
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            return recipients.Count == 0 ? null : recipients;
        }

    }
}
