using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data
{
    public class RagCartRepository
    {
        private readonly string _connectionString;
        private readonly string _getCartProcedure;
        private readonly string _getCartByUserProcedure;
        private readonly string _addCartItemProcedure;
        private readonly string _updateCartItemProcedure;
        private readonly string _deleteCartItemProcedure;
        private readonly string _createOrderFromCartProcedure;
        private readonly string _getOrdersByStatusProcedure;
        private readonly string _updateOrderStatusProcedure;
        private readonly string _getRecommendedPartsProcedure;
        private readonly string _createOrderItemCommentProcedure;
        private readonly string _getOrderDashboardMetricsProcedure;
        private readonly string _getMonthlyMexicoSalesHealthProcedure;
        private readonly string _decrementOrderItemQuantityProcedure;
        private readonly string _updateOrderItemProcedure;
        private readonly string _createCompanyProcedure;
        private readonly string _getActiveCompaniesProcedure;

        public RagCartRepository(IConfiguration config)
        {
            _connectionString = config["Sql:ConnectionString"]
                ?? config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing Sql:ConnectionString configuration.");

            _getCartProcedure = config["Rag:Cart:GetStoredProcedure"] ?? "refa.sp_cart_get";
            _getCartByUserProcedure = "[REFA].[GetCartItems]";
            _addCartItemProcedure = "[REFA].[AddCartItem]";
            _updateCartItemProcedure = "[REFA].[UpdateCartItem]";
            _deleteCartItemProcedure = "[REFA].[DeleteCartItem]";
            _createOrderFromCartProcedure = "[REFA].[CreateOrderFromCart]";
            _getOrdersByStatusProcedure = "[REFA].[GetOrdersByStatus]";
            _updateOrderStatusProcedure = "[REFA].[UpdateOrderStatus]";
            _getRecommendedPartsProcedure = "[REFA].[GetRecommendedParts]";
            _createOrderItemCommentProcedure = "[REFA].[CreateOrderItemComment]";
            _getOrderDashboardMetricsProcedure = "[REFA].[GetOrderDashboardMetrics]";
            _getMonthlyMexicoSalesHealthProcedure = "[REFA].[GetMonthlyMexicoSalesHealth]";
            _decrementOrderItemQuantityProcedure = "[REFA].[DecrementOrderItemQuantity]";
            _updateOrderItemProcedure = "[REFA].[UpdateOrderItem]";
            _createCompanyProcedure = "[REFA].[CreateCompany]";
            _getActiveCompaniesProcedure = "[REFA].[GetActiveCompanies]";
        }

        public async Task<IReadOnlyList<dynamic>> GetCartAsync(Guid cartId)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@CartId", cartId, DbType.Guid);

            var results = await connection.QueryAsync(
                _getCartProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            return results.AsList();
        }

        public async Task<IReadOnlyList<dynamic>> GetCartByUserAsync(string userId, string email)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);

            var results = await connection.QueryAsync(
                _getCartByUserProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            return results.AsList();
        }

        public async Task<int> AddCartItemAsync(
            string userId,
            string email,
            int partRefaPartId,
            int quantity)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);
            parameters.Add("@partRefaPartId", partRefaPartId, DbType.Int32);
            parameters.Add("@quantity", quantity, DbType.Int32);

            return await connection.ExecuteAsync(
                _addCartItemProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<int> UpdateCartItemAsync(
            string userId,
            string email,
            int cartItemId,
            int quantity)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);
            parameters.Add("@cartItemId", cartItemId, DbType.Int32);
            parameters.Add("@quantity", quantity, DbType.Int32);

            return await connection.ExecuteAsync(
                _updateCartItemProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<int> DeleteCartItemAsync(string userId, string email, int cartItemId)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);
            parameters.Add("@cartItemId", cartItemId, DbType.Int32);

            return await connection.ExecuteAsync(
                _deleteCartItemProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<int> CreateOrderFromCartAsync(
            string userId,
            string email,
            int shippingType,
            decimal shippingCost)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);
            parameters.Add("@shippingType", shippingType, DbType.Int32);
            parameters.Add("@shippingCost", shippingCost, DbType.Decimal);

            return await connection.QuerySingleAsync<int>(
                _createOrderFromCartProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<IReadOnlyList<dynamic>> GetOrdersByStatusAsync(
            string userId,
            string email,
            int status)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);
            parameters.Add("@status", status, DbType.Int32);

            var results = await connection.QueryAsync(
                _getOrdersByStatusProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            return results.AsList();
        }


        public async Task<IReadOnlyList<dynamic>> GetRecommendedPartsAsync(Guid userId, int top)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@UserId", userId, DbType.Guid);
            parameters.Add("@Top", top, DbType.Int32);

            var results = await connection.QueryAsync(
                _getRecommendedPartsProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            return results.AsList();
        }
        public async Task<UpdateOrderStatusResult?> UpdateOrderStatusAsync(
            string userId,
            string email,
            int orderId,
            int status)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);
            parameters.Add("@orderId", orderId, DbType.Int32);
            parameters.Add("@status", status, DbType.Int32);

            return await connection.QueryFirstOrDefaultAsync<UpdateOrderStatusResult>(
                _updateOrderStatusProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<CreateOrderItemCommentResult?> CreateOrderItemCommentAsync(
            string userId,
            string email,
            int orderItemId,
            string comment)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@email", email, DbType.String);
            parameters.Add("@orderItemId", orderItemId, DbType.Int32);
            parameters.Add("@comment", comment, DbType.String);

            return await connection.QueryFirstOrDefaultAsync<CreateOrderItemCommentResult>(
                _createOrderItemCommentProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<OrderDashboardMetricsResult> GetOrderDashboardMetricsAsync(DateTime? requestedDate)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@RequestedDate", requestedDate?.Date, DbType.Date);

            using var grid = await connection.QueryMultipleAsync(
                _getOrderDashboardMetricsProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            var generalMetrics = (await grid.ReadAsync()).AsList();
            var topProducts = (await grid.ReadAsync()).AsList();
            var topBuyer = (await grid.ReadAsync()).AsList();
            var statusMetrics = (await grid.ReadAsync()).AsList();

            return new OrderDashboardMetricsResult
            {
                GeneralMetrics = generalMetrics,
                TopProducts = topProducts,
                TopBuyer = topBuyer,
                StatusMetrics = statusMetrics
            };
        }

        public async Task<MonthlyMexicoSalesHealthResult> GetMonthlyMexicoSalesHealthAsync(
            DateTime? referenceDateMexico,
            int topUsers,
            int topLowStockParts)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@ReferenceDateMexico", referenceDateMexico?.Date, DbType.Date);
            parameters.Add("@TopUsers", topUsers, DbType.Int32);
            parameters.Add("@TopLowStockParts", topLowStockParts, DbType.Int32);

            using var grid = await connection.QueryMultipleAsync(
                _getMonthlyMexicoSalesHealthProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            var summary = (await grid.ReadAsync()).AsList();
            var users = (await grid.ReadAsync()).AsList();
            var lowStockProducts = (await grid.ReadAsync()).AsList();

            return new MonthlyMexicoSalesHealthResult
            {
                Summary = summary,
                UsersWithoutPurchaseOrLogin = users,
                LowStockProductsWithOrders = lowStockProducts
            };
        }

        public async Task<dynamic?> DecrementOrderItemQuantityAsync(int orderItemId)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@orderItemId", orderItemId, DbType.Int32);

            return await connection.QueryFirstOrDefaultAsync(
                _decrementOrderItemQuantityProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<UpdateOrderItemResult?> UpdateOrderItemAsync(
            string userId,
            int orderItemId,
            string? comments,
            int quantity,
            int status)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@userId", userId, DbType.String);
            parameters.Add("@orderItemId", orderItemId, DbType.Int32);
            parameters.Add("@comments", comments, DbType.String);
            parameters.Add("@quantity", quantity, DbType.Int32);
            parameters.Add("@status", status == 1, DbType.Boolean);

            return await connection.QueryFirstOrDefaultAsync<UpdateOrderItemResult>(
                _updateOrderItemProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<CreateCompanyResult?> CreateCompanyAsync(
            string name,
            string? address,
            bool status)
        {
            using var connection = new SqlConnection(_connectionString);

            var parameters = new DynamicParameters();
            parameters.Add("@name", name, DbType.String);
            parameters.Add("@address", address, DbType.String);
            parameters.Add("@status", status, DbType.Boolean);

            return await connection.QueryFirstOrDefaultAsync<CreateCompanyResult>(
                _createCompanyProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<IReadOnlyList<dynamic>> GetActiveCompaniesAsync()
        {
            using var connection = new SqlConnection(_connectionString);

            var results = await connection.QueryAsync(
                _getActiveCompaniesProcedure,
                commandType: CommandType.StoredProcedure);

            return results.AsList();
        }

        public sealed class CreateOrderItemCommentResult
        {
            public bool IsSuccess { get; set; }
            public string Message { get; set; } = string.Empty;
            public int? CommentId { get; set; }
        }

        public sealed class UpdateOrderStatusResult
        {
            public bool IsSuccess { get; set; }
            public string Message { get; set; } = string.Empty;
            public int? ErrorNumber { get; set; }
            public Guid? OrderUserId { get; set; }
            public string NotificationMessage { get; set; } = string.Empty;
            public bool SendNotification { get; set; }
        }

        public sealed class UpdateOrderItemResult
        {
            public bool IsSuccess { get; set; }
            public string Message { get; set; } = string.Empty;
            public int? ErrorNumber { get; set; }
            public int? OrderId { get; set; }
            public int? OrderItemId { get; set; }
            public int? Quantity { get; set; }
            public bool? ItemStatus { get; set; }
            public decimal? LineTotal { get; set; }
            public int? TotalItems { get; set; }
            public decimal? TotalAmount { get; set; }
            public bool? CommentInserted { get; set; }
            public Guid? OrderUserId { get; set; }
            public string NotificationMessage { get; set; } = string.Empty;
            public bool SendNotification { get; set; }
        }

        public sealed class CreateCompanyResult
        {
            public bool IsSuccess { get; set; }
            public string Message { get; set; } = string.Empty;
            public int? CompanyId { get; set; }
            public int? ErrorNumber { get; set; }
        }

        public sealed class OrderDashboardMetricsResult
        {
            public IReadOnlyList<dynamic> GeneralMetrics { get; init; } = Array.Empty<dynamic>();
            public IReadOnlyList<dynamic> TopProducts { get; init; } = Array.Empty<dynamic>();
            public IReadOnlyList<dynamic> TopBuyer { get; init; } = Array.Empty<dynamic>();
            public IReadOnlyList<dynamic> StatusMetrics { get; init; } = Array.Empty<dynamic>();
        }

        public sealed class MonthlyMexicoSalesHealthResult
        {
            public IReadOnlyList<dynamic> Summary { get; init; } = Array.Empty<dynamic>();
            public IReadOnlyList<dynamic> UsersWithoutPurchaseOrLogin { get; init; } = Array.Empty<dynamic>();
            public IReadOnlyList<dynamic> LowStockProductsWithOrders { get; init; } = Array.Empty<dynamic>();
        }
    }
}



