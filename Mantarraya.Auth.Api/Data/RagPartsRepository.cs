using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Mantarraya.Auth.Api.Data
{
    public sealed class RagPartsRepository
    {
        private readonly string _connectionString;
        private readonly string _createPartWithImagesProcedure;
        private readonly string _createPartImagesProcedure;
        private readonly string _getPartWithImagesProcedure;
        private readonly string _updatePartWithImagesProcedure;

        public RagPartsRepository(IConfiguration config)
        {
            _connectionString = config["Sql:ConnectionString"]
                ?? config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Missing Sql:ConnectionString configuration.");

            _createPartWithImagesProcedure = config["Rag:Parts:CreateStoredProcedure"]
                ?? "[REFA].[CreatePartWithImages]";

            _createPartImagesProcedure = config["Rag:Parts:CreateImagesStoredProcedure"]
                ?? "[REFA].[CreatePartImages]";

            _getPartWithImagesProcedure = config["Rag:Parts:GetPartWithImagesStoredProcedure"]
                ?? "[REFA].[GetPartWithImages]";

            _updatePartWithImagesProcedure = config["Rag:Parts:UpdateStoredProcedure"]
                ?? "[REFA].[UpdatePartWithImages]";
        }

        public async Task<int> CreatePartWithImagesAsync(
            PartCreateRequest part,
            IReadOnlyList<PartImageCreate> images,
            CancellationToken cancellationToken)
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            var parameters = new DynamicParameters();
            parameters.Add("@part_number", part.PartNumber, DbType.String);
            parameters.Add("@name", part.Name, DbType.String);
            parameters.Add("@category_name", part.CategoryName, DbType.String);
            parameters.Add("@brand_name", part.BrandName, DbType.String);
            parameters.Add("@manufacturer_name", part.ManufacturerName, DbType.String);
            parameters.Add("@short_description", part.ShortDescription, DbType.String);
            parameters.Add("@alias", part.Alias, DbType.String);
            parameters.Add("@is_active", part.IsActive, DbType.Boolean);
            parameters.Add("@stock_qty", part.StockQty, DbType.Int32);
            parameters.Add("@price", part.Price, DbType.Decimal);

            var imageTable = BuildImagesTable(images);
            parameters.Add("@images", imageTable.AsTableValuedParameter("[REFA].[PartImageTableType]"));

            return await connection.QuerySingleAsync<int>(
                _createPartWithImagesProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<int> CreatePartImagesAsync(
            int refaPartId,
            IReadOnlyList<PartImageCreate> images,
            CancellationToken cancellationToken)
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            var parameters = new DynamicParameters();
            parameters.Add("@refa_part_id", refaPartId, DbType.Int32);

            var imageTable = BuildImagesTable(images);
            parameters.Add("@images", imageTable.AsTableValuedParameter("[REFA].[PartImageTableType]"));

            return await connection.QuerySingleAsync<int>(
                _createPartImagesProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);
        }

        public async Task<IReadOnlyList<dynamic>> GetPartWithImagesAsync(
            int refaPartId,
            CancellationToken cancellationToken)
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            var parameters = new DynamicParameters();
            parameters.Add("@refaPartId", refaPartId, DbType.Int32);

            var results = await connection.QueryAsync(
                _getPartWithImagesProcedure,
                parameters,
                commandType: CommandType.StoredProcedure);

            return results.AsList();
        }

        public async Task<PartUpdateResult> UpdatePartWithImagesAsync(
            PartUpdateRequest part,
            IReadOnlyList<int> keepImageIds,
            IReadOnlyList<PartImageCreate> newImages,
            CancellationToken cancellationToken)
        {
            using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync(cancellationToken);

            var parameters = new DynamicParameters();
            parameters.Add("@refa_part_id", part.RefaPartId, DbType.Int32);
            parameters.Add("@part_number", part.PartNumber, DbType.String);
            parameters.Add("@name", part.Name, DbType.String);
            parameters.Add("@category_name", part.CategoryName, DbType.String);
            parameters.Add("@brand_name", part.BrandName, DbType.String);
            parameters.Add("@manufacturer_name", part.ManufacturerName, DbType.String);
            parameters.Add("@short_description", part.ShortDescription, DbType.String);
            parameters.Add("@alias", part.Alias, DbType.String);
            parameters.Add("@is_active", part.IsActive, DbType.Boolean);
            parameters.Add("@stock_qty", part.StockQty, DbType.Int32);
            parameters.Add("@price", part.Price, DbType.Decimal);
            parameters.Add("@keep_image_ids", BuildIdsTable(keepImageIds).AsTableValuedParameter("[REFA].[IntIdTableType]"));
            parameters.Add("@new_images", BuildImagesTable(newImages).AsTableValuedParameter("[REFA].[PartImageTableType]"));

            var removedImages = (await connection.QueryAsync<PartImageRow>(
                _updatePartWithImagesProcedure,
                parameters,
                commandType: CommandType.StoredProcedure)).AsList();

            return new PartUpdateResult(
                part.RefaPartId,
                removedImages);
        }

        private static DataTable BuildImagesTable(IReadOnlyList<PartImageCreate> images)
        {
            var table = new DataTable();
            table.Columns.Add("name", typeof(string));
            table.Columns.Add("small_image_path", typeof(string));
            table.Columns.Add("large_image_path", typeof(string));
            table.Columns.Add("status", typeof(bool));
            table.Columns.Add("created_by", typeof(string));

            foreach (var image in images)
            {
                table.Rows.Add(
                    image.Name,
                    image.SmallImagePath,
                    image.LargeImagePath,
                    image.Status,
                    image.CreatedBy);
            }

            return table;
        }

        private static DataTable BuildIdsTable(IReadOnlyList<int> ids)
        {
            var table = new DataTable();
            table.Columns.Add("id", typeof(int));

            foreach (var id in ids.Distinct())
            {
                table.Rows.Add(id);
            }

            return table;
        }

        public sealed record PartCreateRequest(
            string PartNumber,
            string Name,
            string CategoryName,
            string BrandName,
            string ManufacturerName,
            string? ShortDescription,
            string? Alias,
            bool IsActive,
            int StockQty,
            decimal Price);

        public sealed record PartImageCreate(
            string Name,
            string SmallImagePath,
            string LargeImagePath,
            bool Status,
            string CreatedBy);

        public sealed record PartUpdateRequest(
            int RefaPartId,
            string PartNumber,
            string Name,
            string CategoryName,
            string BrandName,
            string ManufacturerName,
            string? ShortDescription,
            string? Alias,
            bool IsActive,
            int StockQty,
            decimal Price);

        public sealed record PartUpdateResult(
            int RefaPartId,
            IReadOnlyList<PartImageRow> RemovedImages);

        public sealed record PartImageRow(
            int Id,
            string Name,
            string SmallImagePath,
            string LargeImagePath);
    }
}
