using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Packages;
using System.Data;

namespace ModelDataService.Interfaces
{
    public interface IMasterDataService
    {
        Task<CommonResponse> GetData();
        CommonResponse Inquiries();
        Task<CommonResponse> TopQueries();
        Task<DataTable> GetChatSessionsAsync(DateTime? startDate, DateTime? endDate);
        Task<CommonResponse?> GetResortInfo(List<ResortRequest> resortRequest);
    }
}
