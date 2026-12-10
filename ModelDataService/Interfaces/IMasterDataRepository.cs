using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Packages;
using System.Data;

namespace ModelDataService
{
    public interface IMasterDataRepository
    {
        Task<ICollection<City>> GetOrigins();
        Task<ICollection<City>> GetDestinations();
        Task<ICollection<Theme>> GetTopThemes();
        Task<ICollection<string>> GetTopAmenities();
        Task<ICollection<string>> GetTopActivities();
        Task<ICollection<string>> GetCityDestinations();
        Task<ICollection<Excursion>> GetExcursions(DataTable dt, string excursionName = "");
        Task<ICollection<string>> GetAmenitiesList();
        Task<ICollection<string>> GetActivitiesList();
        Task<DataTable> GetChatSessionsAsync(DateTime? startDate, DateTime? endDate);
        Task<Setting> GetSettingByKey(string settingKey);
        Task<ICollection<ChatSuggestion>> GetChatSuggestions(string promptSessionId);

    }
}
