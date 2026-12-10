using ModelDataService.ModelEntities.PowerReview;

namespace ModelDataService.Interfaces
{
    public interface IPowerReviewDataRepository
    {
        Task<List<PowerReviewResponse>> PowerReviewVectorSearch(
          float[] embedding,
          string? city = null,
          string? hotelName = null,
          string? category = null,
          double? categoryMin = null,
          double? categoryMax = null,
           string? keyword = null,
           string? mode = null,
          int limit = 50
      );
    }
}
