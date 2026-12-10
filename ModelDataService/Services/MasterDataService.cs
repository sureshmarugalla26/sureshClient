using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Packages;
using ModelDataService.Interfaces;
using ModelDataService.Repositories;
using System.Data;

namespace ModelDataService.Services
{
    public class MasterDataService : IMasterDataService
    {
       private readonly IMasterDataRepository _masterDataRepository;
        public MasterDataService(IMasterDataRepository masterDataRepository)
        {
            _masterDataRepository = masterDataRepository;
        }
        public Task<DataTable> GetChatSessionsAsync(DateTime? startDate, DateTime? endDate)
        {
            throw new NotImplementedException();
        }

        public async Task<CommonResponse> GetData()
        {
            var resp = new CommonResponse();
            var dataResponse = new DataReponse();
            dataResponse.Origins = await _masterDataRepository.GetOrigins();
            dataResponse.Destinations = await _masterDataRepository.GetDestinations();
            dataResponse.Themes = await _masterDataRepository.GetTopThemes();
            dataResponse.ChatSuggestions = await _masterDataRepository.GetChatSuggestions(string.Empty);
            var isCookieCenter = await _masterDataRepository.GetSettingByKey("CookieCenter");
            dataResponse.Disclaimer = dataResponse.Disclaimer!;
            dataResponse.IsCookieCenterEnabled = isCookieCenter?.IsEnabled ?? false;
            dataResponse.Disclaimer = dataResponse.IsCookieCenterEnabled ? dataResponse.Disclaimer + isCookieCenter?.SettingValue : dataResponse.Disclaimer;

            var settings = new Dictionary<string, Setting>
                {
                    { "Important", await _masterDataRepository.GetSettingByKey("Important") },
                    { "StartDate", await _masterDataRepository.GetSettingByKey("StartDate") },
                    { "EndDate", await _masterDataRepository.GetSettingByKey("EndDate") },
                    { "Status", await _masterDataRepository.GetSettingByKey("Status") },
                    { "IsConversionAutoEnabled", await _masterDataRepository.GetSettingByKey("IsConversionAutoEnabled") },
                    { "IsConversionIconEnabled", await _masterDataRepository.GetSettingByKey("IsConversionIconEnabled") },
                    { "PackageDuration", await _masterDataRepository.GetSettingByKey("PackageDuration") }

                };

            dataResponse.BannerSetting = new BannerSetting
            {
                Important = settings["Important"]?.SettingValue ?? string.Empty,
                StartDate = ParseDateTime(settings["StartDate"]),
                EndDate = ParseDateTime(settings["EndDate"]),
                Status = ParseBoolean(settings["Status"])
            };

            if (settings.TryGetValue("IsConversionAutoEnabled", out var autoEnabledSetting) && autoEnabledSetting?.SettingValue != null && settings.TryGetValue("IsConversionIconEnabled", out var iconEnabledSetting) && iconEnabledSetting?.SettingValue != null)
            {
                dataResponse.IsConversionAutoEnabled = ParseBoolean(autoEnabledSetting.SettingValue);
                dataResponse.IsConversionIconEnabled = ParseBoolean(iconEnabledSetting.SettingValue);
            }

            if (settings.ContainsKey("PackageDuration") && settings["PackageDuration"] != null)
            {
                string notExistNights = settings["PackageDuration"]!?.SettingValue!;
                if (!string.IsNullOrEmpty(notExistNights))
                {
                    List<int> packageDurationList = notExistNights
                        .Split(',')
                        .Where(s => int.TryParse(s, out _))
                        .Select(int.Parse)
                        .ToList();

                    // Remove matching values from lengthofstay
                    dataResponse.lengthofstay.RemoveAll(x => packageDurationList.Contains(x));
                }
            }

            resp.Data = dataResponse;
            return resp;
        }

        public Task<CommonResponse?> GetResortInfo(List<ResortRequest> resortRequest)
        {
            throw new NotImplementedException();
        }

        public CommonResponse Inquiries()
        {
            throw new NotImplementedException();
        }

        public Task<CommonResponse> TopQueries()
        {
            throw new NotImplementedException();
        }


        private DateTime ParseDateTime(Setting? setting)
        {
            return DateTime.TryParse(setting?.SettingValue, out var date) ? date : DateTime.MinValue;
        }

        private bool ParseBoolean(Setting? setting)
        {
            return setting?.SettingValue?.Trim() == "1" ||
                   bool.TryParse(setting?.SettingValue, out var value) && value;
        }

        private bool ParseBoolean(string value)
        {
            if (string.IsNullOrEmpty(value))
                return false;


            if (value == "1")
                return true;
            if (value == "0")
                return false;

            bool result;
            return bool.TryParse(value, out result) && result;
        }
    }
}
