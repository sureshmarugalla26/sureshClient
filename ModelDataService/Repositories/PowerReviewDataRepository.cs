using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelDataService.Configurations;
using ModelDataService.Interfaces;
using ModelDataService.ModelEntities.PowerReview;
using Npgsql;
using NpgsqlTypes;
using Pgvector;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace ModelDataService.Repositories
{
    public sealed class PowerReviewDataRepository : IPowerReviewDataRepository
    {
        private readonly ConnectionStringSettings _configuration;
        private readonly ILogger<PowerReviewDataRepository> _logger;
        private readonly NpgsqlDataSource _dataSource;

        private string postgressConnString = string.Empty;

        public PowerReviewDataRepository(
            IOptions<ConnectionStringSettings> configuration,
            ILogger<PowerReviewDataRepository> logger)
        {
            _configuration = configuration.Value;
            _logger = logger;
            postgressConnString = _configuration.PostgreSql;
            var dataSourceBuilder = new NpgsqlDataSourceBuilder(postgressConnString);

            dataSourceBuilder.UseVector();

            _dataSource = dataSourceBuilder.Build();
        }


        public async Task<List<PowerReviewResponse>> PowerReviewVectorSearch(
            float[] embedding,
            string? city = null,
            string? hotelName = null,
            string? category = null,
            double? categoryMin = null,
            double? categoryMax = null,
            string? keyword = null,
            string? mode = null,
            int limit = 50)
        {
            var list = new List<PowerReviewResponse>();

            try
            {
                _logger.LogInformation(
                    "PowerReviewVectorSearch started. City={City}, HotelName={HotelName}, Category={Category}",
                    city,
                    hotelName,
                    category);

                await using var connection = await _dataSource.OpenConnectionAsync();

                var sql = ALG.AI.Agentic.Core.Constants.POWER_REVIEW_SEARCH_TOOL;

                await using var cmd = new NpgsqlCommand(sql, connection);

                cmd.Parameters.AddWithValue("embedding", new Pgvector.Vector(embedding));
                cmd.Parameters.Add(new NpgsqlParameter("city", NpgsqlDbType.Text)
                {
                    Value = (object?)city ?? DBNull.Value
                });

                cmd.Parameters.Add(new NpgsqlParameter("hotelName", NpgsqlDbType.Text)
                {
                    Value = (object?)hotelName ?? DBNull.Value
                });

                cmd.Parameters.Add(new NpgsqlParameter("category", NpgsqlDbType.Text)
                {
                    Value = (object?)category ?? DBNull.Value
                });

                cmd.Parameters.Add(new NpgsqlParameter("categoryMin", NpgsqlDbType.Numeric)
                {
                    Value = (object?)categoryMin ?? DBNull.Value
                });

                cmd.Parameters.Add(new NpgsqlParameter("keyword", NpgsqlDbType.Text)
                {
                    Value = (object?)keyword ?? DBNull.Value
                });

                cmd.Parameters.Add(new NpgsqlParameter("mode", NpgsqlDbType.Text)
                {
                    Value = (object?)mode ?? DBNull.Value
                });

                cmd.Parameters.Add(new NpgsqlParameter("categoryMax", NpgsqlDbType.Numeric)
                {
                    Value = (object?)categoryMax ?? DBNull.Value
                });

                cmd.Parameters.Add(new NpgsqlParameter("limit", NpgsqlDbType.Integer)
                {
                    Value = limit
                });

                await using var reader = await cmd.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    list.Add(new PowerReviewResponse
                    {
                        HotelName =
                            reader["hotel_name"]?.ToString(),

                        CityName =
                            reader["city_name"]?.ToString(),

                        ReviewCount =
                            Convert.ToInt32(reader["review_count"]),

                        ReviewComment =
                            reader["review_comment"]?.ToString(),

                        HotelAvgRating =
                            Convert.ToDouble(reader["hotel_avg_rating"]),

                        BarRating =
                            Convert.ToDouble(reader["bar_rating"]),

                        BeachRating =
                            Convert.ToDouble(reader["beach_rating"]),

                        CleanlinessRating =
                            Convert.ToDouble(reader["cleanliness_rating"]),

                        FoodRating =
                            Convert.ToDouble(reader["food_rating"]),

                        DrinksRating =
                            Convert.ToDouble(reader["drinks_rating"]),

                        LocationRating =
                            Convert.ToDouble(reader["location_rating"]),

                        PoolRating =
                            Convert.ToDouble(reader["pool_rating"]),

                        RoomRating =
                            Convert.ToDouble(reader["room_rating"]),

                        ServiceRating =
                            Convert.ToDouble(reader["service_rating"]),

                        RecommendPercent =
                            Convert.ToDouble(reader["recommend_percent"])
                    });
                }

                _logger.LogInformation(
                    "PowerReviewVectorSearch completed. Count={Count}",
                    list.Count);

                return list;
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error in PowerReviewVectorSearch");

                throw;
            }
        }
    }
}
