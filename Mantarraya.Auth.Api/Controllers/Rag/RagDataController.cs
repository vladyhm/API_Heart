using System.IdentityModel.Tokens.Jwt;
using System.Text.Json;
using Azure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Mantarraya.Auth.Api.Data;
using Mantarraya.Auth.Api.Models.Inventory;
using Mantarraya.Auth.Api.Services;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Processing;

namespace Mantarraya.Auth.Api.Controllers.Rag
{
    [ApiController]
    [Route("api/rag/data")]
    [ApiExplorerSettings(GroupName = "RAG-Refacciones")]
    public class RagDataController : ControllerBase
    {
        private readonly RagCartRepository _cartRepository;
        private readonly AcsEmailService _acsEmailService;
        private readonly NotificationsDispatchService _notificationsDispatchService;
        private readonly IServiceScopeFactory _serviceScopeFactory;
        private readonly ILogger<RagDataController> _logger;

        public RagDataController(
            RagCartRepository cartRepository,
            AcsEmailService acsEmailService,
            NotificationsDispatchService notificationsDispatchService,
            IServiceScopeFactory serviceScopeFactory,
            ILogger<RagDataController> logger)
        {
            _cartRepository = cartRepository;
            _acsEmailService = acsEmailService;
            _notificationsDispatchService = notificationsDispatchService;
            _serviceScopeFactory = serviceScopeFactory;
            _logger = logger;
        }

        public record AddCartItemRequest(int PartRefaPartId, int Quantity);
        public record UpdateCartItemRequest(int CartItemId, int Quantity);
        public record CreateOrderFromCartRequest(int ShippingType, decimal ShippingCost);
        public record UpdateOrderStatusRequest(int OrderId, int Status);
        public record CreateOrderItemCommentRequest(int OrderItemId, string Comment);
        public record DecrementOrderItemQuantityRequest(int OrderItemId);
        public record UpdateOrderItemRequest(int OrderItemId, string? Comments, int Quantity, int Status);
        public record CreateCompanyRequest(string Name, string? Address, int Status = 1);
        public record SendEmailRequest(string To, string Subject, string Body, List<string>? Cc = null, List<string>? Bcc = null);
        public sealed class CreatePartWithImagesRequest
        {
            public string PartNumber { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public string CategoryName { get; set; } = string.Empty;
            public string BrandName { get; set; } = string.Empty;
            public string ManufacturerName { get; set; } = string.Empty;
            public string? ShortDescription { get; set; }
            public string? Alias { get; set; }
            public bool IsActive { get; set; } = true;
            public int StockQty { get; set; } = 0;
            public decimal Price { get; set; } = 0m;
            public List<IFormFile>? Images { get; set; }
        }

        public sealed class CreatePartImagesRequest
        {
            public int RefaPartId { get; set; }
            public List<IFormFile>? Images { get; set; }
        }

        public sealed class EditPartWithImagesRequest
        {
            public int RefaPartId { get; set; }
            public string PartNumber { get; set; } = string.Empty;
            public string Name { get; set; } = string.Empty;
            public string CategoryName { get; set; } = string.Empty;
            public string BrandName { get; set; } = string.Empty;
            public string ManufacturerName { get; set; } = string.Empty;
            public string? ShortDescription { get; set; }
            public string? Alias { get; set; }
            public bool IsActive { get; set; } = true;
            public int StockQty { get; set; } = 0;
            public decimal Price { get; set; } = 0m;
            public string? ExistingImagesJson { get; set; }
            public List<IFormFile>? Images { get; set; }
        }

        public sealed class ExistingPartImageRequest
        {
            public int ImageId { get; set; }
            public string? SmallImagePath { get; set; }
            public string? LargeImagePath { get; set; }
        }

        private sealed record IndexEndpointExecution(
            string Endpoint,
            int StatusCode,
            bool Succeeded,
            string Response);

        [HttpGet("get-cart")]
        [Authorize]
        public async Task<IActionResult> GetCart()
        {
            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var items = await _cartRepository.GetCartByUserAsync(userIdRaw, email);
            var groupedItems = GroupCartItemsWithImages(items);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                shippingCost = GetCartShippingCost(items),
                items = groupedItems
            });
        }

        [HttpPost("add-item")]
        [Authorize]
        public async Task<IActionResult> AddItem([FromBody] AddCartItemRequest request)
        {
            if (request.Quantity <= 0)
            {
                return BadRequest("Quantity must be greater than zero.");
            }

            if (request.PartRefaPartId <= 0)
            {
                return BadRequest("PartRefaPartId is required.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var affected = await _cartRepository.AddCartItemAsync(
                userIdRaw,
                email,
                request.PartRefaPartId,
                request.Quantity);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                affected
            });
        }

        [HttpPut("update-item")]
        [Authorize]
        public async Task<IActionResult> UpdateItem([FromBody] UpdateCartItemRequest request)
        {
            if (request.CartItemId <= 0)
            {
                return BadRequest("CartItemId is required.");
            }

            if (request.Quantity <= 0)
            {
                return BadRequest("Quantity must be greater than zero.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var affected = await _cartRepository.UpdateCartItemAsync(
                userIdRaw,
                email,
                request.CartItemId,
                request.Quantity);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                affected
            });
        }

        [HttpDelete("delete-item")]
        [Authorize]
        public async Task<IActionResult> DeleteItem([FromQuery] int cartItemId)
        {
            if (cartItemId <= 0)
            {
                return BadRequest("cartItemId is required.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var affected = await _cartRepository.DeleteCartItemAsync(
                userIdRaw,
                email,
                cartItemId);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                affected
            });
        }

        [HttpPost("create-order")]
        [Authorize]
        public async Task<IActionResult> CreateOrder([FromBody] CreateOrderFromCartRequest request)
        {
            if (request.ShippingType <= 0)
            {
                return BadRequest("ShippingType is required.");
            }

            if (request.ShippingCost < 0)
            {
                return BadRequest("ShippingCost must be greater or equal to zero.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var orderId = await _cartRepository.CreateOrderFromCartAsync(
                userIdRaw,
                email,
                request.ShippingType,
                request.ShippingCost);

            await _notificationsDispatchService.SendPushByActionInBackgroundAsync("orden_creada");

            return Ok(new
            {
                userId = userIdRaw,
                email,
                orderId
            });
        }

        [HttpGet("orders")]
        [Authorize]
        public async Task<IActionResult> GetOrders([FromQuery] int status)
        {
            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var items = await _cartRepository.GetOrdersByStatusAsync(userIdRaw, email, status);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                status,
                items = GroupOrdersByStatusAndOrder(items)
            });
        }

        [HttpPost("add-order-item-comment")]
        [Authorize]
        public async Task<IActionResult> AddOrderItemComment([FromBody] CreateOrderItemCommentRequest request)
        {
            if (request.OrderItemId <= 0)
            {
                return BadRequest("OrderItemId is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Comment))
            {
                return BadRequest("Comment is required.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var result = await _cartRepository.CreateOrderItemCommentAsync(
                userIdRaw,
                email,
                request.OrderItemId,
                request.Comment);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "There was an error saving the comment."
                });
            }

            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    isSuccess = result.IsSuccess,
                    message = result.Message
                });
            }

            return Ok(new
            {
                isSuccess = result.IsSuccess,
                message = result.Message,
                commentId = result.CommentId
            });
        }


        [HttpGet("recommended-parts")]
        [Authorize(Policy = "PartSearch")]
        public async Task<IActionResult> GetRecommendedParts([FromQuery] int top = 10)
        {
            if (top <= 0)
            {
                top = 10;
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            if (!Guid.TryParse(userIdRaw, out var userId))
            {
                return Unauthorized("Invalid user id in token.");
            }

            var items = await _cartRepository.GetRecommendedPartsAsync(userId, top);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                top,
                items = NormalizeRecommendedParts(items, hidePrices: User.IsInRole("GUEST"))
            });
        }

        [HttpGet("orders-dashboard-metrics")]
        [Authorize]
        public async Task<IActionResult> GetOrderDashboardMetrics([FromQuery] DateTime? requestedDate = null)
        {
            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var metrics = await _cartRepository.GetOrderDashboardMetricsAsync(requestedDate?.Date);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                requestedDate = requestedDate?.Date,
                generalMetrics = metrics.GeneralMetrics,
                topProducts = metrics.TopProducts,
                topBuyer = metrics.TopBuyer,
                statusMetrics = metrics.StatusMetrics
            });
        }

        [HttpGet("monthly-sales-health")]
        [Authorize]
        public async Task<IActionResult> GetMonthlySalesHealth(
            [FromQuery] DateTime? referenceDateMexico = null,
            [FromQuery] int topUsers = 5,
            [FromQuery] int topLowStockParts = 5)
        {
            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            if (topUsers <= 0)
            {
                topUsers = 5;
            }

            if (topLowStockParts <= 0)
            {
                topLowStockParts = 5;
            }

            var metrics = await _cartRepository.GetMonthlyMexicoSalesHealthAsync(
                referenceDateMexico?.Date,
                topUsers,
                topLowStockParts);

            return Ok(new
            {
                userId = userIdRaw,
                email,
                referenceDateMexico = referenceDateMexico?.Date,
                topUsers,
                topLowStockParts,
                summary = metrics.Summary,
                usersWithoutPurchaseOrLogin = metrics.UsersWithoutPurchaseOrLogin,
                lowStockProductsWithOrders = metrics.LowStockProductsWithOrders
            });
        }
        [HttpPut("order-status")]
        [Authorize]
        public async Task<IActionResult> UpdateOrderStatus([FromBody] UpdateOrderStatusRequest request)
        {
            if (request.OrderId <= 0)
            {
                return BadRequest("OrderId is required.");
            }

            if (request.Status <= 0)
            {
                return BadRequest("Status is required.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var result = await _cartRepository.UpdateOrderStatusAsync(
                userIdRaw,
                email,
                request.OrderId,
                request.Status);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No se recibio respuesta del procedimiento almacenado."
                });
            }

            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    isSuccess = result.IsSuccess,
                    message = result.Message,
                    errorNumber = result.ErrorNumber,
                    orderUserId = result.OrderUserId,
                    notificationMessage = result.NotificationMessage,
                    sendNotification = result.SendNotification
                });
            }

            if (result.SendNotification &&
                result.OrderUserId.HasValue &&
                !string.IsNullOrWhiteSpace(result.NotificationMessage) &&
                !string.Equals(result.NotificationMessage, "undefined", StringComparison.OrdinalIgnoreCase))
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var scope = _serviceScopeFactory.CreateScope();
                        var notificationsDispatchService = scope.ServiceProvider.GetRequiredService<NotificationsDispatchService>();
                        await notificationsDispatchService.SendPushToUserAsync(
                            result.OrderUserId.Value,
                            result.NotificationMessage,
                            CancellationToken.None);
                    }
                    catch
                    {
                    }
                });
            }

            return Ok(new
            {
                isSuccess = result.IsSuccess,
                message = result.Message,
                errorNumber = result.ErrorNumber,
                orderUserId = result.OrderUserId,
                notificationMessage = result.NotificationMessage,
                sendNotification = result.SendNotification,
                userId = userIdRaw,
                email
            });
        }

        [HttpPut("decrement-order-item")]
        [Authorize]
        public async Task<IActionResult> DecrementOrderItemQuantity([FromBody] DecrementOrderItemQuantityRequest request)
        {
            if (request.OrderItemId <= 0)
            {
                return BadRequest("OrderItemId is required.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            try
            {
                var result = await _cartRepository.DecrementOrderItemQuantityAsync(request.OrderItemId);

                return Ok(new
                {
                    userId = userIdRaw,
                    email,
                    result
                });
            }
            catch (SqlException ex) when (ex.Number == 50000 && ex.Message.Contains("Quantity cannot be decremented below zero", StringComparison.OrdinalIgnoreCase))
            {
                return BadRequest(new
                {
                    isSuccess = false,
                    message = "La cantidad no puede ser menor que cero."
                });
            }
            catch (SqlException ex) when (ex.Number == 50000 && ex.Message.Contains("Order item not found", StringComparison.OrdinalIgnoreCase))
            {
                return NotFound(new
                {
                    isSuccess = false,
                    message = "No se encontro el item de la orden."
                });
            }
        }

        [HttpPut("update-order-item")]
        [Authorize]
        public async Task<IActionResult> UpdateOrderItem([FromBody] UpdateOrderItemRequest request)
        {
            if (request.OrderItemId <= 0)
            {
                return BadRequest("OrderItemId is required.");
            }

            if (request.Quantity < 0)
            {
                return BadRequest("Quantity cannot be negative.");
            }

            if (request.Status is < 0 or > 1)
            {
                return BadRequest("Status must be 0 or 1.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var result = await _cartRepository.UpdateOrderItemAsync(
                userIdRaw,
                request.OrderItemId,
                request.Comments,
                request.Quantity,
                request.Status);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No se recibio respuesta del procedimiento almacenado."
                });
            }

            if (!result.IsSuccess)
            {
                return BadRequest(new
                {
                    isSuccess = result.IsSuccess,
                    message = result.Message,
                    errorNumber = result.ErrorNumber,
                    orderUserId = result.OrderUserId,
                    notificationMessage = result.NotificationMessage,
                    sendNotification = result.SendNotification
                });
            }

            if (result.SendNotification &&
                result.OrderUserId.HasValue &&
                !string.IsNullOrWhiteSpace(result.NotificationMessage) &&
                !string.Equals(result.NotificationMessage, "undefined", StringComparison.OrdinalIgnoreCase))
            {
                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var scope = _serviceScopeFactory.CreateScope();
                        var notificationsDispatchService = scope.ServiceProvider.GetRequiredService<NotificationsDispatchService>();
                        await notificationsDispatchService.SendPushToUserAsync(
                            result.OrderUserId.Value,
                            result.NotificationMessage,
                            CancellationToken.None);
                    }
                    catch
                    {
                    }
                });
            }

            return Ok(new
            {
                isSuccess = result.IsSuccess,
                message = result.Message,
                errorNumber = result.ErrorNumber,
                orderUserId = result.OrderUserId,
                notificationMessage = result.NotificationMessage,
                sendNotification = result.SendNotification,
                userId = userIdRaw,
                email,
                orderId = result.OrderId,
                orderItemId = result.OrderItemId,
                quantity = result.Quantity,
                itemStatus = result.ItemStatus,
                lineTotal = result.LineTotal,
                totalItems = result.TotalItems,
                totalAmount = result.TotalAmount,
                commentInserted = result.CommentInserted
            });
        }

        [HttpPost("create-company")]
        public async Task<IActionResult> CreateCompany([FromBody] CreateCompanyRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return BadRequest("Name is required.");
            }

            if (request.Status is < 0 or > 1)
            {
                return BadRequest("Status must be 0 or 1.");
            }

            var result = await _cartRepository.CreateCompanyAsync(
                request.Name,
                request.Address,
                request.Status == 1);

            if (result == null)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No se recibio respuesta del procedimiento almacenado."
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
                companyId = result.CompanyId,
                errorNumber = result.ErrorNumber
            });
        }

        [HttpGet("active-companies")]
        public async Task<IActionResult> GetActiveCompanies()
        {
            var items = await _cartRepository.GetActiveCompaniesAsync();

            return Ok(new
            {
                items
            });
        }

        [HttpPost("send-email")]
        [Authorize]
        public async Task<IActionResult> SendEmail([FromBody] SendEmailRequest request, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.To))
            {
                return BadRequest("To is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Subject))
            {
                return BadRequest("Subject is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Body))
            {
                return BadRequest("Body is required.");
            }

            try
            {
                var sendResult = await _acsEmailService.SendHtmlAsync(
                    request.To,
                    request.Cc,
                    request.Bcc,
                    request.Subject,
                    request.Body,
                    cancellationToken);

                return Ok(new
                {
                    isSuccess = true,
                    message = "Correo enviado correctamente.",
                    to = request.To,
                    cc = request.Cc ?? new List<string>(),
                    bcc = request.Bcc ?? new List<string>(),
                    subject = request.Subject,
                    sendStatus = sendResult?.Status.ToString()
                });
            }
            catch (InvalidOperationException ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, ex.Message);
            }
            catch (RequestFailedException ex)
            {
                return StatusCode(StatusCodes.Status500InternalServerError, new
                {
                    isSuccess = false,
                    message = "No se pudo enviar el correo.",
                    detail = ex.Message,
                    errorCode = ex.ErrorCode,
                    status = ex.Status
                });
            }
        }

        [HttpGet("part")]
        [Authorize(Policy = "PartSearch")]
        public async Task<IActionResult> GetPartWithImages(
            [FromQuery] int refaPartId,
            [FromServices] RagPartsRepository partsRepository,
            CancellationToken cancellationToken)
        {
            if (refaPartId <= 0)
            {
                return BadRequest("refaPartId is required.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var rows = await partsRepository.GetPartWithImagesAsync(refaPartId, cancellationToken);
            var item = GroupPartWithImages(rows);

            if (item == null)
            {
                return NotFound($"Part with refaPartId {refaPartId} was not found.");
            }

            return Ok(new
            {
                userId = userIdRaw,
                email,
                item
            });
        }

        [HttpPost("create-part")]
        [Authorize]
        [RequestSizeLimit(25 * 1024 * 1024)]
        public async Task<IActionResult> CreatePartWithImages(
            [FromForm] CreatePartWithImagesRequest request,
            [FromServices] RagPartsRepository partsRepository,
            [FromServices] AzureBlobStorageService blobStorageService,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(request.PartNumber))
            {
                return BadRequest("PartNumber is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return BadRequest("Name is required.");
            }

            if (string.IsNullOrWhiteSpace(request.CategoryName))
            {
                return BadRequest("CategoryName is required.");
            }

            if (string.IsNullOrWhiteSpace(request.BrandName))
            {
                return BadRequest("BrandName is required.");
            }

            if (request.StockQty < 0)
            {
                return BadRequest("StockQty must be greater or equal to zero.");
            }

            if (request.Price < 0)
            {
                return BadRequest("Price must be greater or equal to zero.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var images = new List<RagPartsRepository.PartImageCreate>();
            var uploadedUrls = new List<string>();
            var uploadFolder = Guid.NewGuid().ToString("N");

            if (request.Images != null && request.Images.Count > 0)
            {
                foreach (var file in request.Images)
                {
                    if (file == null || file.Length <= 0)
                    {
                        return BadRequest("One or more images are empty.");
                    }

                    if (file.Length > 5 * 1024 * 1024)
                    {
                        return BadRequest("Each image must be 5MB or smaller.");
                    }

                    var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
                    if (extension is not ".jpg" and not ".jpeg" and not ".png")
                    {
                        return BadRequest("Only jpg, jpeg, or png images are allowed.");
                    }

                    var blobId = Guid.NewGuid().ToString("N");
                    var blobName = $"parts/{uploadFolder}/{blobId}{extension}";
                    await using var stream = file.OpenReadStream();

                    var url = await blobStorageService.UploadAsync(
                        stream,
                        blobName,
                        file.ContentType ?? "application/octet-stream",
                        cancellationToken);

                    uploadedUrls.Add(url);

                    var smallImage = await CreateSmallImageAsync(file, cancellationToken);
                    var smallBlobName = $"parts/{uploadFolder}/{blobId}_360x360{smallImage.Extension}";

                    await using var smallStream = new MemoryStream(smallImage.Content);
                    var smallUrl = await blobStorageService.UploadAsync(
                        smallStream,
                        smallBlobName,
                        smallImage.ContentType,
                        cancellationToken);

                    var fileName = Path.GetFileName(file.FileName);
                    if (fileName.Length > 150)
                    {
                        fileName = fileName[..150];
                    }

                    images.Add(new RagPartsRepository.PartImageCreate(
                        Name: fileName,
                        SmallImagePath: smallUrl,
                        LargeImagePath: url,
                        Status: true,
                        CreatedBy: email));
                }
            }

            try
            {
                var part = new RagPartsRepository.PartCreateRequest(
                    PartNumber: request.PartNumber,
                    Name: request.Name,
                    CategoryName: request.CategoryName,
                    BrandName: request.BrandName,
                    ManufacturerName: request.ManufacturerName,
                    ShortDescription: request.ShortDescription,
                    Alias: request.Alias,
                    IsActive: request.IsActive,
                    StockQty: request.StockQty,
                    Price: request.Price);

                var refaPartId = await partsRepository.CreatePartWithImagesAsync(
                    part,
                    images,
                    cancellationToken);

                var authorizationHeader = Request.Headers.Authorization.ToString();
                var syncUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api/rag/index/sync";

                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var scope = _serviceScopeFactory.CreateScope();
                        var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
                        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, syncUrl);

                        if (!string.IsNullOrWhiteSpace(authorizationHeader))
                        {
                            requestMessage.Headers.TryAddWithoutValidation("Authorization", authorizationHeader);
                        }

                        var client = httpClientFactory.CreateClient();
                        using var response = await client.SendAsync(requestMessage, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to trigger asynchronous sync after create-part.");
                    }
                });

                return Ok(new
                {
                    refaPartId,
                    images = uploadedUrls
                });
            }
            catch (InvalidOperationException ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        [HttpPost("create-part-images")]
        [Authorize]
        [RequestSizeLimit(25 * 1024 * 1024)]
        public async Task<IActionResult> CreatePartImages(
            [FromForm] CreatePartImagesRequest request,
            [FromServices] RagPartsRepository partsRepository,
            [FromServices] AzureBlobStorageService blobStorageService,
            CancellationToken cancellationToken)
        {
            if (request.RefaPartId <= 0)
            {
                return BadRequest("RefaPartId is required.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            var images = new List<RagPartsRepository.PartImageCreate>();
            var uploadedUrls = new List<string>();

            if (request.Images != null && request.Images.Count > 0)
            {
                foreach (var file in request.Images)
                {
                    if (file == null || file.Length <= 0)
                    {
                        return BadRequest("One or more images are empty.");
                    }

                    if (file.Length > 5 * 1024 * 1024)
                    {
                        return BadRequest("Each image must be 5MB or smaller.");
                    }

                    var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
                    if (extension is not ".jpg" and not ".jpeg" and not ".png")
                    {
                        return BadRequest("Only jpg, jpeg, or png images are allowed.");
                    }

                    var blobId = Guid.NewGuid().ToString("N");
                    var blobName = $"parts/{request.RefaPartId}/{blobId}{extension}";
                    await using var stream = file.OpenReadStream();

                    var url = await blobStorageService.UploadAsync(
                        stream,
                        blobName,
                        file.ContentType ?? "application/octet-stream",
                        cancellationToken);

                    uploadedUrls.Add(url);

                    var smallImage = await CreateSmallImageAsync(file, cancellationToken);
                    var smallBlobName = $"parts/{request.RefaPartId}/{blobId}_360x360{smallImage.Extension}";

                    await using var smallStream = new MemoryStream(smallImage.Content);
                    var smallUrl = await blobStorageService.UploadAsync(
                        smallStream,
                        smallBlobName,
                        smallImage.ContentType,
                        cancellationToken);

                    var fileName = Path.GetFileName(file.FileName);
                    if (fileName.Length > 150)
                    {
                        fileName = fileName[..150];
                    }

                    images.Add(new RagPartsRepository.PartImageCreate(
                        Name: fileName,
                        SmallImagePath: smallUrl,
                        LargeImagePath: url,
                        Status: true,
                        CreatedBy: email));
                }
            }

            try
            {
                var refaPartId = await partsRepository.CreatePartImagesAsync(
                    request.RefaPartId,
                    images,
                    cancellationToken);

                return Ok(new
                {
                    refaPartId,
                    images = uploadedUrls
                });
            }
            catch (InvalidOperationException ex)
            {
                return StatusCode(500, ex.Message);
            }
        }

        [HttpPut("edit-part")]
        [Authorize]
        [RequestSizeLimit(25 * 1024 * 1024)]
        public async Task<IActionResult> EditPartWithImages(
            [FromForm] EditPartWithImagesRequest request,
            [FromServices] RagPartsRepository partsRepository,
            [FromServices] AzureBlobStorageService blobStorageService,
            CancellationToken cancellationToken)
        {
            if (request.RefaPartId <= 0)
            {
                return BadRequest("RefaPartId is required.");
            }

            if (string.IsNullOrWhiteSpace(request.PartNumber))
            {
                return BadRequest("PartNumber is required.");
            }

            if (string.IsNullOrWhiteSpace(request.Name))
            {
                return BadRequest("Name is required.");
            }

            if (string.IsNullOrWhiteSpace(request.CategoryName))
            {
                return BadRequest("CategoryName is required.");
            }

            if (string.IsNullOrWhiteSpace(request.BrandName))
            {
                return BadRequest("BrandName is required.");
            }

            if (request.StockQty < 0)
            {
                return BadRequest("StockQty must be greater or equal to zero.");
            }

            if (request.Price < 0)
            {
                return BadRequest("Price must be greater or equal to zero.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (string.IsNullOrWhiteSpace(userIdRaw) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing user data in token.");
            }

            List<ExistingPartImageRequest> existingImages;
            try
            {
                existingImages = ParseExistingImages(request.ExistingImagesJson);
            }
            catch (JsonException)
            {
                return BadRequest("ExistingImagesJson must be a valid JSON array.");
            }

            var newImages = new List<RagPartsRepository.PartImageCreate>();
            var uploadedUrls = new List<string>();
            var uploadedBlobUrls = new List<string>();

            if (request.Images != null && request.Images.Count > 0)
            {
                foreach (var file in request.Images)
                {
                    if (file == null || file.Length <= 0)
                    {
                        return BadRequest("One or more images are empty.");
                    }

                    if (file.Length > 5 * 1024 * 1024)
                    {
                        return BadRequest("Each image must be 5MB or smaller.");
                    }

                    var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
                    if (extension is not ".jpg" and not ".jpeg" and not ".png")
                    {
                        return BadRequest("Only jpg, jpeg, or png images are allowed.");
                    }

                    var blobId = Guid.NewGuid().ToString("N");
                    var blobName = $"parts/{request.RefaPartId}/{blobId}{extension}";
                    await using var stream = file.OpenReadStream();

                    var url = await blobStorageService.UploadAsync(
                        stream,
                        blobName,
                        file.ContentType ?? "application/octet-stream",
                        cancellationToken);

                    uploadedUrls.Add(url);
                    uploadedBlobUrls.Add(url);

                    var smallImage = await CreateSmallImageAsync(file, cancellationToken);
                    var smallBlobName = $"parts/{request.RefaPartId}/{blobId}_360x360{smallImage.Extension}";

                    await using var smallStream = new MemoryStream(smallImage.Content);
                    var smallUrl = await blobStorageService.UploadAsync(
                        smallStream,
                        smallBlobName,
                        smallImage.ContentType,
                        cancellationToken);
                    uploadedBlobUrls.Add(smallUrl);

                    var fileName = Path.GetFileName(file.FileName);
                    if (fileName.Length > 150)
                    {
                        fileName = fileName[..150];
                    }

                    newImages.Add(new RagPartsRepository.PartImageCreate(
                        Name: fileName,
                        SmallImagePath: smallUrl,
                        LargeImagePath: url,
                        Status: true,
                        CreatedBy: email));
                }
            }

            try
            {
                var part = new RagPartsRepository.PartUpdateRequest(
                    RefaPartId: request.RefaPartId,
                    PartNumber: request.PartNumber,
                    Name: request.Name,
                    CategoryName: request.CategoryName,
                    BrandName: request.BrandName,
                    ManufacturerName: request.ManufacturerName,
                    ShortDescription: request.ShortDescription,
                    Alias: request.Alias,
                    IsActive: request.IsActive,
                    StockQty: request.StockQty,
                    Price: request.Price);

                var updateResult = await partsRepository.UpdatePartWithImagesAsync(
                    part,
                    existingImages.Select(x => x.ImageId).ToList(),
                    newImages,
                    cancellationToken);

                var authorizationHeader = Request.Headers.Authorization.ToString();
                var syncUrl = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/api/rag/index/sync";

                _ = Task.Run(async () =>
                {
                    try
                    {
                        using var scope = _serviceScopeFactory.CreateScope();
                        var httpClientFactory = scope.ServiceProvider.GetRequiredService<IHttpClientFactory>();
                        using var requestMessage = new HttpRequestMessage(HttpMethod.Post, syncUrl);

                        if (!string.IsNullOrWhiteSpace(authorizationHeader))
                        {
                            requestMessage.Headers.TryAddWithoutValidation("Authorization", authorizationHeader);
                        }

                        var client = httpClientFactory.CreateClient();
                        using var response = await client.SendAsync(requestMessage, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to trigger asynchronous sync after edit-part.");
                    }
                });

                var blobDeleteWarnings = new List<string>();
                foreach (var removedImage in updateResult.RemovedImages)
                {
                    try
                    {
                        await blobStorageService.DeleteByUrlAsync(removedImage.SmallImagePath, cancellationToken);
                        await blobStorageService.DeleteByUrlAsync(removedImage.LargeImagePath, cancellationToken);
                    }
                    catch (RequestFailedException ex)
                    {
                        blobDeleteWarnings.Add($"ImageId {removedImage.Id}: {ex.Message}");
                    }
                }

                var rows = await partsRepository.GetPartWithImagesAsync(request.RefaPartId, cancellationToken);
                var item = GroupPartWithImages(rows);

                return Ok(new
                {
                    refaPartId = request.RefaPartId,
                    keptImages = existingImages,
                    newImages = uploadedUrls,
                    removedImageIds = updateResult.RemovedImages.Select(x => x.Id).ToList(),
                    blobDeleteWarnings,
                    item
                });
            }
            catch (InvalidOperationException ex)
            {
                foreach (var blobUrl in uploadedBlobUrls)
                {
                    try
                    {
                        await blobStorageService.DeleteByUrlAsync(blobUrl, cancellationToken);
                    }
                    catch
                    {
                    }
                }

                if (ex.Message.Contains("was not found", StringComparison.OrdinalIgnoreCase))
                {
                    return NotFound(ex.Message);
                }

                return StatusCode(500, ex.Message);
            }
            catch
            {
                foreach (var blobUrl in uploadedBlobUrls)
                {
                    try
                    {
                        await blobStorageService.DeleteByUrlAsync(blobUrl, cancellationToken);
                    }
                    catch
                    {
                    }
                }

                throw;
            }
        }

        [HttpPost("update-inventory")]
        [Authorize]
        public async Task<IActionResult> UpdateInventory(
            [FromBody] InventoryUpdateRequest request,
            [FromServices] RagInventoryRepository inventoryRepository,
            [FromServices] IHttpClientFactory httpClientFactory,
            CancellationToken cancellationToken)
        {
            if (request == null)
            {
                return BadRequest("A request body is required.");
            }

            if (string.IsNullOrWhiteSpace(request.SourceFile) || request.SourceFile.Length > 260)
            {
                return BadRequest("sourceFile is required and must be 260 characters or fewer.");
            }

            if (string.IsNullOrWhiteSpace(request.Sheet) || request.Sheet.Length > 128)
            {
                return BadRequest("sheet is required and must be 128 characters or fewer.");
            }

            if (request.Items == null || request.Items.Count == 0)
            {
                return BadRequest("items must contain at least one element.");
            }

            for (var index = 0; index < request.Items.Count; index++)
            {
                var item = request.Items[index];
                if (string.IsNullOrWhiteSpace(item.Clave2) || item.Clave2.Trim().Length > 100)
                {
                    return BadRequest($"items[{index}].CLAVE2 is required and must be 100 characters or fewer.");
                }

                if (!item.Existencia.HasValue)
                {
                    return BadRequest($"items[{index}].EXISTENCIA is required.");
                }

                if (!item.PrecioPublico.HasValue)
                {
                    return BadRequest($"items[{index}].PRECIOP is required.");
                }

                item.Clave2 = item.Clave2.Trim();
            }

            var duplicatePartNumber = request.Items
                .GroupBy(item => item.Clave2, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1)?.Key;

            if (duplicatePartNumber != null)
            {
                return BadRequest($"CLAVE2 '{duplicatePartNumber}' appears more than once in items.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (!Guid.TryParse(userIdRaw, out var userId) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing or invalid user data in token.");
            }

            var payloadJson = JsonSerializer.Serialize(request);
            var inventoryResult = await inventoryRepository.UpdateInventoryAsync(
                payloadJson,
                userId,
                email,
                cancellationToken);

            var indexExecutions = new List<IndexEndpointExecution>();
            if (inventoryResult.Summary.UpdatedParts > 0)
            {
                var authorizationHeader = Request.Headers.Authorization.ToString();
                var indexEndpoints = new[]
                {
                    "/api/rag/index/recreate-index",
                    "/api/rag/index/sync"
                };

                foreach (var endpoint in indexEndpoints)
                {
                    var execution = await ExecuteIndexEndpointAsync(
                        httpClientFactory,
                        $"{Request.Scheme}://{Request.Host}{Request.PathBase}{endpoint}",
                        endpoint,
                        authorizationHeader,
                        CancellationToken.None);

                    indexExecutions.Add(execution);

                    if (!execution.Succeeded)
                    {
                        _logger.LogError(
                            "Inventory import {InventoryImportId} completed, but index endpoint {Endpoint} returned {StatusCode}.",
                            inventoryResult.Summary.InventoryImportId,
                            endpoint,
                            execution.StatusCode);

                        return StatusCode(StatusCodes.Status502BadGateway, new
                        {
                            totalRecordsProcessed = inventoryResult.Summary.ReceivedItems,
                            successfulRecords = inventoryResult.Summary.MatchedItems,
                            failedRecords = inventoryResult.Summary.UnmatchedItems,
                            successfulItems = inventoryResult.SuccessfulItems,
                            failedItems = inventoryResult.FailedItems
                        });
                    }
                }
            }

            return Ok(new
            {
                totalRecordsProcessed = inventoryResult.Summary.ReceivedItems,
                successfulRecords = inventoryResult.Summary.MatchedItems,
                failedRecords = inventoryResult.Summary.UnmatchedItems,
                successfulItems = inventoryResult.SuccessfulItems,
                failedItems = inventoryResult.FailedItems
            });
        }

        [HttpPost("update-price-quantity")]
        [Authorize]
        public async Task<IActionResult> UpdatePriceQuantity(
            [FromBody] PriceQuantityUpdateRequest request,
            [FromServices] RagInventoryRepository inventoryRepository,
            [FromServices] IHttpClientFactory httpClientFactory,
            CancellationToken cancellationToken)
        {
            if (request == null)
            {
                return BadRequest("A request body is required.");
            }

            if (request.Items == null || request.Items.Count == 0)
            {
                return BadRequest("items must contain at least one element.");
            }

            for (var index = 0; index < request.Items.Count; index++)
            {
                var item = request.Items[index];
                if (string.IsNullOrWhiteSpace(item.Clave2) || item.Clave2.Trim().Length > 100)
                {
                    return BadRequest($"items[{index}].CLAVE2 is required and must be 100 characters or fewer.");
                }

                if (string.IsNullOrWhiteSpace(item.Producto) || item.Producto.Length > 1000)
                {
                    return BadRequest($"items[{index}].PRODUCTO is required and must be 1000 characters or fewer.");
                }

                if (!item.Existencia.HasValue)
                {
                    return BadRequest($"items[{index}].EXISTENCIA is required.");
                }

                if (!item.Costo.HasValue)
                {
                    return BadRequest($"items[{index}].COSTO is required.");
                }

                item.Clave2 = item.Clave2.Trim();
                item.Producto = item.Producto.Trim();
            }

            var duplicatePartNumber = request.Items
                .GroupBy(item => item.Clave2, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault(group => group.Count() > 1)?.Key;

            if (duplicatePartNumber != null)
            {
                return BadRequest($"CLAVE2 '{duplicatePartNumber}' appears more than once in items.");
            }

            var userIdRaw =
                User.FindFirst(JwtRegisteredClaimNames.Sub)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value;

            var email =
                User.FindFirst(JwtRegisteredClaimNames.Email)?.Value ??
                User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;

            if (!Guid.TryParse(userIdRaw, out var userId) || string.IsNullOrWhiteSpace(email))
            {
                return Unauthorized("Missing or invalid user data in token.");
            }

            RagInventoryRepository.PriceQuantityUpdateResult updateResult;
            try
            {
                var payloadJson = JsonSerializer.Serialize(request);
                updateResult = await inventoryRepository.UpdatePriceQuantityAsync(
                    payloadJson,
                    userId,
                    email,
                    cancellationToken);
            }
            catch (SqlException ex) when (ex.Number == 51003)
            {
                _logger.LogWarning(
                    "User {UserId} attempted update-price-quantity without the Admin role.",
                    userId);

                return StatusCode(StatusCodes.Status403Forbidden, new
                {
                    success = false,
                    message = "Only an administrator can update price and quantity."
                });
            }

            if (updateResult.Summary.UpdatedParts > 0)
            {
                var authorizationHeader = Request.Headers.Authorization.ToString();
                var indexEndpoints = new[]
                {
                    "/api/rag/index/recreate-index",
                    "/api/rag/index/sync"
                };

                foreach (var endpoint in indexEndpoints)
                {
                    var execution = await ExecuteIndexEndpointAsync(
                        httpClientFactory,
                        $"{Request.Scheme}://{Request.Host}{Request.PathBase}{endpoint}",
                        endpoint,
                        authorizationHeader,
                        CancellationToken.None);

                    if (!execution.Succeeded)
                    {
                        _logger.LogError(
                            "Price/quantity import {InventoryImportId} completed, but index endpoint {Endpoint} returned {StatusCode}.",
                            updateResult.Summary.InventoryImportId,
                            endpoint,
                            execution.StatusCode);

                        return StatusCode(StatusCodes.Status502BadGateway, new
                        {
                            success = false,
                            totalRecibidos = updateResult.Summary.ReceivedItems,
                            totalProcesados = updateResult.Summary.MatchedItems,
                            totalNoEncontrados = updateResult.Summary.UnmatchedItems,
                            noEncontrados = updateResult.NotFoundItems
                        });
                    }
                }
            }

            return Ok(new
            {
                success = true,
                totalRecibidos = updateResult.Summary.ReceivedItems,
                totalProcesados = updateResult.Summary.MatchedItems,
                totalNoEncontrados = updateResult.Summary.UnmatchedItems,
                noEncontrados = updateResult.NotFoundItems
            });
        }

        private static async Task<IndexEndpointExecution> ExecuteIndexEndpointAsync(
            IHttpClientFactory httpClientFactory,
            string url,
            string endpoint,
            string authorizationHeader,
            CancellationToken cancellationToken)
        {
            try
            {
                using var requestMessage = new HttpRequestMessage(HttpMethod.Post, url);
                if (!string.IsNullOrWhiteSpace(authorizationHeader))
                {
                    requestMessage.Headers.TryAddWithoutValidation("Authorization", authorizationHeader);
                }

                var client = httpClientFactory.CreateClient();
                using var response = await client.SendAsync(requestMessage, cancellationToken);
                var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);

                return new IndexEndpointExecution(
                    endpoint,
                    (int)response.StatusCode,
                    response.IsSuccessStatusCode,
                    responseBody);
            }
            catch (Exception ex)
            {
                return new IndexEndpointExecution(endpoint, 0, false, ex.Message);
            }
        }

        private static async Task<(byte[] Content, string ContentType, string Extension)> CreateSmallImageAsync(
            IFormFile file,
            CancellationToken cancellationToken)
        {
            await using var sourceStream = file.OpenReadStream();
            using var image = await Image.LoadAsync(sourceStream, cancellationToken);

            image.Mutate(ctx => ctx.Resize(new ResizeOptions
            {
                Size = new Size(360, 360),
                Mode = ResizeMode.Crop,
                Position = AnchorPositionMode.Center
            }));

            var originalExtension = Path.GetExtension(file.FileName).ToLowerInvariant();
            using var output = new MemoryStream();

            if (originalExtension == ".png")
            {
                await image.SaveAsPngAsync(output, cancellationToken);
                return (output.ToArray(), "image/png", ".png");
            }

            await image.SaveAsJpegAsync(output, cancellationToken);
            return (output.ToArray(), "image/jpeg", ".jpg");
        }

        private static List<ExistingPartImageRequest> ParseExistingImages(string? existingImagesJson)
        {
            if (string.IsNullOrWhiteSpace(existingImagesJson))
            {
                return new List<ExistingPartImageRequest>();
            }

            return JsonSerializer.Deserialize<List<ExistingPartImageRequest>>(existingImagesJson, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            }) ?? new List<ExistingPartImageRequest>();
        }

        private static Dictionary<string, object>? GroupPartWithImages(IReadOnlyList<dynamic> items)
        {
            if (items == null || items.Count == 0)
            {
                return null;
            }

            var first = items[0] as IDictionary<string, object>;
            if (first == null)
            {
                return null;
            }

            var part = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
            {
                ["refaPartId"] = GetValue(first, "refaPartId"),
                ["partId"] = GetValue(first, "partId"),
                ["partNumber"] = GetValue(first, "partNumber"),
                ["partName"] = GetValue(first, "partName"),
                ["categoryName"] = GetValue(first, "categoryName"),
                ["brandName"] = GetValue(first, "brandName"),
                ["manufacturerName"] = GetValue(first, "manufacturerName"),
                ["shortDescription"] = GetValue(first, "shortDescription"),
                ["alias"] = GetValue(first, "alias"),
                ["isActive"] = GetValue(first, "isActive"),
                ["stockQty"] = GetValue(first, "stockQty"),
                ["price"] = GetValue(first, "price"),
                ["lastSynced"] = GetValue(first, "lastSynced"),
                ["lastUpdated"] = GetValue(first, "lastUpdated"),
                ["images"] = new List<Dictionary<string, object?>>()
            };

            var images = (List<Dictionary<string, object?>>)part["images"];

            foreach (var item in items)
            {
                if (item is not IDictionary<string, object> dict)
                {
                    continue;
                }

                var imageId = GetValue(dict, "imageId");
                var imageName = GetValue(dict, "imageName");
                var small = GetValue(dict, "smallImagePath");
                var large = GetValue(dict, "largeImagePath");

                if (imageId == null && imageName == null && small == null && large == null)
                {
                    continue;
                }

                var exists = images.Any(i =>
                    Equals(GetValue(i, "imageId"), imageId) &&
                    Equals(GetValue(i, "smallImagePath"), small) &&
                    Equals(GetValue(i, "largeImagePath"), large));

                if (exists)
                {
                    continue;
                }

                images.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                {
                    ["imageId"] = imageId,
                    ["imageName"] = imageName,
                    ["smallImagePath"] = small,
                    ["largeImagePath"] = large
                });
            }

            return part;
        }


        private static decimal? GetCartShippingCost(IReadOnlyList<dynamic> items)
        {
            if (items == null || items.Count == 0)
            {
                return null;
            }

            decimal? maxShippingCost = null;

            foreach (var item in items)
            {
                decimal cost;
                if (!TryGetDecimal(item, "shippingCost", out cost) &&
                    !TryGetDecimal(item, "ShippingCost", out cost))
                {
                    continue;
                }

                maxShippingCost = maxShippingCost.HasValue
                    ? Math.Max(maxShippingCost.Value, cost)
                    : cost;
            }

            return maxShippingCost;
        }

        private static bool TryGetDecimal(dynamic item, string key, out decimal value)
        {
            value = default;

            if (item is not IDictionary<string, object> dict)
            {
                return false;
            }

            if (!dict.TryGetValue(key, out var raw) || raw == null)
            {
                return false;
            }

            try
            {
                value = Convert.ToDecimal(raw);
                return true;
            }
            catch (FormatException)
            {
                return false;
            }
            catch (InvalidCastException)
            {
                return false;
            }
        }

        private static IReadOnlyList<dynamic> RemoveShippingCostFromItems(IReadOnlyList<dynamic> items)
        {
            if (items == null || items.Count == 0)
            {
                return items;
            }

            var sanitized = new List<dynamic>(items.Count);

            foreach (var item in items)
            {
                if (item is IDictionary<string, object> dict)
                {
                    var copy = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                    foreach (var kvp in dict)
                    {
                        if (kvp.Key.Equals("shippingCost", StringComparison.OrdinalIgnoreCase))
                        {
                            continue;
                        }

                        copy[kvp.Key] = kvp.Value;
                    }

                    sanitized.Add(copy);
                }
                else
                {
                    sanitized.Add(item);
                }
            }

            return sanitized;
        }

        private static IReadOnlyList<dynamic> GroupCartItemsWithImages(IReadOnlyList<dynamic> items)
        {
            if (items == null || items.Count == 0)
            {
                return Array.Empty<dynamic>();
            }

            var byId = new Dictionary<int, Dictionary<string, object>>();

            foreach (var item in items)
            {
                if (item is not IDictionary<string, object> dict)
                {
                    continue;
                }

                var id = Convert.ToInt32(GetValue(dict, "id") ?? 0);
                if (id == 0)
                {
                    continue;
                }

                 if (!byId.TryGetValue(id, out var entry))
                 {
                     entry = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                     {
                         ["id"] = GetValue(dict, "id"),
                         ["userId"] = GetValue(dict, "userId"),
                         ["userEmail"] = GetValue(dict, "userEmail"),
                         ["quantity"] = GetValue(dict, "quantity"),
                         ["unitPrice"] = GetValue(dict, "unitPrice"),
                         ["lineTotal"] = GetValue(dict, "lineTotal"),
                         ["partId"] = GetValue(dict, "partId"),
                         ["partNumber"] = GetValue(dict, "partNumber"),
                         ["partName"] = GetValue(dict, "partName"),
                         ["categoryName"] = GetValue(dict, "categoryName"),
                         ["brandName"] = GetValue(dict, "brandName"),
                         ["shortDescription"] = GetValue(dict, "shortDescription"),
                         ["alias"] = GetValue(dict, "alias"),
                         ["isAvailable"] = GetValue(dict, "isAvailable"),
                         ["stockQty"] = GetValue(dict, "stockQty"),
                         ["images"] = new List<Dictionary<string, object?>>()
                     };

                    byId[id] = entry;
                }

                var small = GetValue(dict, "smallImagePath");
                var large = GetValue(dict, "largeImagePath");

                if (small != null || large != null)
                {
                    var images = (List<Dictionary<string, object?>>)entry["images"];
                    images.Add(new Dictionary<string, object?>
                    {
                        ["smallImagePath"] = small,
                        ["largeImagePath"] = large
                    });
                }
            }

            return byId.Values.Cast<dynamic>().ToList();
        }


        private static IReadOnlyList<dynamic> NormalizeRecommendedParts(IReadOnlyList<dynamic> items, bool hidePrices = false)
        {
            if (items == null || items.Count == 0)
            {
                return Array.Empty<dynamic>();
            }

            var normalized = new List<dynamic>(items.Count);

            foreach (var item in items)
            {
                if (item is not IDictionary<string, object> dict)
                {
                    normalized.Add(item);
                    continue;
                }

                var entry = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                foreach (var kvp in dict)
                {
                    if (hidePrices && IsPriceField(kvp.Key))
                    {
                        continue;
                    }

                    entry[kvp.Key] = kvp.Value;
                }

                entry["smallImagePaths"] = SplitPipeList(Convert.ToString(GetValue(dict, "smallImagePaths")));
                entry["largeImagePaths"] = SplitPipeList(Convert.ToString(GetValue(dict, "largeImagePaths")));

                normalized.Add(entry);
            }

            return normalized;
        }

        private static bool IsPriceField(string fieldName) =>
            fieldName.Equals("price", StringComparison.OrdinalIgnoreCase) ||
            fieldName.Equals("discountPercentage", StringComparison.OrdinalIgnoreCase) ||
            fieldName.Equals("discountedPrice", StringComparison.OrdinalIgnoreCase) ||
            fieldName.Equals("realDiscount", StringComparison.OrdinalIgnoreCase) ||
            fieldName.Equals("hasDiscount", StringComparison.OrdinalIgnoreCase);

        private static List<string> SplitPipeList(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return new List<string>();
            }

            return raw
                .Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .ToList();
        }
        private static object? GetValue(IDictionary<string, object> dict, string key)
        {
            if (dict.TryGetValue(key, out var value))
            {
                return value;
            }

            foreach (var kvp in dict)
            {
                if (string.Equals(kvp.Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return kvp.Value;
                }
            }

            return null;
        }

        private static IReadOnlyList<dynamic> GroupOrdersByStatusAndOrder(IReadOnlyList<dynamic> items)
        {
            if (items == null || items.Count == 0)
            {
                return Array.Empty<dynamic>();
            }

            var grouped = new Dictionary<string, Dictionary<int, Dictionary<string, object>>>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in items)
            {
                if (item is not IDictionary<string, object> dict)
                {
                    continue;
                }

                var status = Convert.ToInt32(GetValue(dict, "status") ?? 0);
                var statusName = Convert.ToString(GetValue(dict, "statusName") ?? string.Empty) ?? string.Empty;
                var statusKey = $"{status}:{statusName}";

                var orderId = Convert.ToInt32(GetValue(dict, "orderId") ?? 0);
                if (orderId == 0)
                {
                    continue;
                }

                if (!grouped.TryGetValue(statusKey, out var ordersById))
                {
                    ordersById = new Dictionary<int, Dictionary<string, object>>();
                    grouped[statusKey] = ordersById;
                }

                if (!ordersById.TryGetValue(orderId, out var order))
                {
                    order = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                    {
                        ["orderId"] = GetValue(dict, "orderId"),
                        ["userId"] = GetValue(dict, "userId"),
                        ["userName"] = GetValue(dict, "userName"),
                        ["userEmail"] = GetValue(dict, "userEmail"),
                        ["companyName"] = GetValue(dict, "companyName"),
                        ["shippingType"] = GetValue(dict, "shippingType"),
                        ["shippingTypeName"] = GetValue(dict, "shippingTypeName"),
                        ["shippingCost"] = GetValue(dict, "shippingCost"),
                        ["status"] = status,
                        ["statusName"] = statusName,
                        ["totalItems"] = GetValue(dict, "totalItems"),
                        ["totalAmount"] = GetValue(dict, "totalAmount"),
                        ["createdAt"] = GetValue(dict, "createdAt"),
                        ["updatedAt"] = GetValue(dict, "updatedAt"),
                        ["items"] = new List<Dictionary<string, object?>>()
                    };

                    ordersById[orderId] = order;
                }

                var orderItems = (List<Dictionary<string, object?>>)order["items"];
                var orderItemId = Convert.ToInt32(GetValue(dict, "orderItemId") ?? 0);
                var existing = orderItems.FirstOrDefault(i =>
                {
                    if (i.TryGetValue("orderItemId", out var raw) && raw != null)
                    {
                        return Convert.ToInt32(raw) == orderItemId;
                    }
                    return false;
                });

                 if (existing == null)
                 {
                     existing = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                     {
                         ["orderItemId"] = GetValue(dict, "orderItemId"),
                         ["partId"] = GetValue(dict, "partId"),
                         ["partNumber"] = GetValue(dict, "partNumber"),
                         ["partName"] = GetValue(dict, "partName"),
                         ["categoryName"] = GetValue(dict, "categoryName"),
                         ["brandName"] = GetValue(dict, "brandName"),
                         ["shortDescription"] = GetValue(dict, "shortDescription"),
                         ["alias"] = GetValue(dict, "alias"),
                         ["quantity"] = GetValue(dict, "quantity"),
                         ["itemStatus"] = GetValue(dict, "itemStatus"),
                         ["unitPrice"] = GetValue(dict, "unitPrice"),
                         ["lineTotal"] = GetValue(dict, "lineTotal"),
                         ["images"] = new List<Dictionary<string, object?>>(),
                        ["comments"] = new List<Dictionary<string, object?>>()
                    };
                    orderItems.Add(existing);
                }

                var small = GetValue(dict, "smallImagePath");
                var large = GetValue(dict, "largeImagePath");
                if (small != null || large != null)
                {
                    var images = (List<Dictionary<string, object?>>)existing["images"]!;
                    var imageExists = images.Any(i =>
                        Equals(GetValue(i, "smallImagePath"), small) &&
                        Equals(GetValue(i, "largeImagePath"), large));

                    if (!imageExists)
                    {
                        images.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["smallImagePath"] = small,
                            ["largeImagePath"] = large
                        });
                    }
                }

                var commentIdRaw = GetValue(dict, "commentId");
                var commentId = commentIdRaw == null ? 0 : Convert.ToInt32(commentIdRaw);
                if (commentId > 0)
                {
                    var comments = (List<Dictionary<string, object?>>)existing["comments"]!;
                    var commentExists = comments.Any(c =>
                    {
                        if (c.TryGetValue("commentId", out var raw) && raw != null)
                        {
                            return Convert.ToInt32(raw) == commentId;
                        }
                        return false;
                    });

                    if (!commentExists)
                    {
                        comments.Add(new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
                        {
                            ["commentId"] = commentIdRaw,
                            ["userId"] = GetValue(dict, "commentUserId"),
                            ["userName"] = GetValue(dict, "commentUserName"),
                            ["userEmail"] = GetValue(dict, "commentUserEmail"),
                            ["comment"] = GetValue(dict, "comment"),
                            ["createdAt"] = GetValue(dict, "commentCreatedAt")
                        });
                    }
                }
            }

            var result = new List<Dictionary<string, object>>();

            foreach (var statusGroup in grouped)
            {
                var parts = statusGroup.Key.Split(':', 2);
                var status = int.TryParse(parts[0], out var parsed) ? parsed : 0;
                var statusName = parts.Length > 1 ? parts[1] : string.Empty;

                result.Add(new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase)
                {
                    ["status"] = status,
                    ["statusName"] = statusName,
                    ["orders"] = statusGroup.Value.Values.Cast<object>().ToList()
                });
            }

            return result.Cast<dynamic>().ToList();
        }
    }
}


