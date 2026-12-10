using ModelDataService.ModelEntities.PowerReview;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ModelDataService.Interfaces
{
    public interface IPowerReviewReader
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
            int limit = 50);
    }
}
