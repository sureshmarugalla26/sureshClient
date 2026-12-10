using Microsoft.Extensions.Logging;
using ModelDataService.Interfaces;
using ModelDataService.ModelEntities.PowerReview;

namespace ModelDataService.Services
{
    public sealed class PowerReviewDataService : IPowerReviewReader
    {
        private readonly IPowerReviewDataRepository _repository;
        private readonly ILogger<PowerReviewDataService> _logger;

        public PowerReviewDataService(
            IPowerReviewDataRepository repository,
            ILogger<PowerReviewDataService> logger)
        {
            _repository = repository;
            _logger = logger;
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
            _logger.LogInformation(
                "Reading PowerReview data using vector search. " +
                "City={City}, HotelName={HotelName}, Category={Category}",
                city,
                hotelName,
                category);

            return await _repository.PowerReviewVectorSearch(
                embedding,
                city,
                hotelName,
                category,
                categoryMin,
                categoryMax,
                keyword,
                mode,
                limit);
        }
    }
}
