using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Chat;
using ALG.AI.Agentic.Core.DTOs.Packages;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelDataService.Configurations;
using ModelDataService.Interfaces;
using ModelDataService.Utilities;
using System.Data;

namespace ModelDataService.Repositories
{
    public sealed class PackageDataRepository : IPackageDataRepository
    {
        private readonly ConnectionStringSettings _connectionStrings;
        private readonly AzureStorageSettings _azureStorageSettings;
        private readonly ILogger<PackageDataRepository> _logger;

        public PackageDataRepository(IOptions<ConnectionStringSettings> connectionStrings, IOptions<AzureStorageSettings> azureStorageSettings, ILogger<PackageDataRepository> logger)
        {
            _connectionStrings = connectionStrings.Value;
            _azureStorageSettings = azureStorageSettings.Value;
            _logger = logger;

            if (string.IsNullOrWhiteSpace(_connectionStrings.SqlConnection))
            {
                throw new InvalidOperationException("SQL connection string is not configured.");
            }
        }
        public async Task<ICollection<Package>> GetSuggestionPackages(ChatRequest request, ChatInputs inputs)
        {
            var excursionDt = new DataTable();
            excursionDt.Columns.Add("Dest_Code", typeof(string));
            excursionDt.Columns.Add("Week_Day", typeof(string));
            var packages = new List<Package>();
            var connectionString = _connectionStrings.SqlConnection;
            await using var sqlConnection = new SqlConnection(connectionString);
            await sqlConnection.OpenAsync();
            await using var command = new SqlCommand(Constants.SP_GET_PACKAGES_VIA_AI, sqlConnection);
            command.CommandType = CommandType.StoredProcedure;
            command.CommandTimeout = 300;
            command.Parameters.AddWithValue("@SessionId", request.SessionId ?? (object)DBNull.Value);
            using var adapter = new SqlDataAdapter(command);
            var dataSet = new DataSet();
            adapter.Fill(dataSet);
            if (dataSet.Tables.Count > 0)
            {
                var packagesTable = dataSet.Tables[0];
                foreach (DataRow row in packagesTable.Rows)
                {
                    var package = PackageUtility.GetPackage(row);
                    packages.Add(package);
                    if (string.IsNullOrWhiteSpace(package.DestinationCode) || string.IsNullOrWhiteSpace(package.DepartureDate))
                    {
                        continue;
                    }
                    var departureDay = PackageUtility.GetDayName(package.DepartureDate);
                    var exists = excursionDt.AsEnumerable().SingleOrDefault(r => r.Field<string>("Dest_Code") == package.DestinationCode && r.Field<string>("Week_Day") == departureDay);
                    if (exists is null)
                    {
                        excursionDt.Rows.Add(package.DestinationCode, departureDay);
                    }
                }
            }
            if (excursionDt.Rows.Count > 0)
            {
                if (!string.IsNullOrEmpty(inputs.Activities))
                {
                    inputs.Activities = inputs.Activities.Replace(",", "");
                }
                var excursions = await GetExcursions(excursionDt, inputs.Activities ?? string.Empty);
                foreach (var package in packages)
                {
                    if (!string.IsNullOrEmpty(package.DepartureDate) && !string.IsNullOrEmpty(package.DestinationCode))
                    {
                        var departureDay = PackageUtility.GetDayName(package.DepartureDate);
                        package.Excursions = excursions.Where(e => e.Week_Day == departureDay && e.Dest_Code == package.DestinationCode).ToList();
                    }
                    
                    package.HotelImage = $"{Constants.HotelImageBaseUrl}/{package.DestinationCode}/{package.HotelCode}/1.jpg";

                    if (!string.IsNullOrEmpty(package.HotelName))
                    {
                        package.HotelName = package.HotelName.Replace("Adults Only", "", StringComparison.OrdinalIgnoreCase).Trim();

                        if (package.HotelName.EndsWith("-"))
                        {
                            package.HotelName = package.HotelName.TrimEnd('-').Trim();
                        }
                        package.OnlyHotelName = package.HotelName.Contains("-") ? package.HotelName.Split('-')[0].Trim() : package.HotelName;
                    }
                    if (!string.IsNullOrEmpty(package.DestinationName))
                    {
                        var destinationShortName = PackageUtility.GetDestinationShortName(package.DestinationName);
                        package.DestinationShortName = !string.IsNullOrEmpty(destinationShortName) ? destinationShortName : package.DestinationName;
                        if (string.Equals(package.DestinationShortName, "Dominican Republic-Santiago", StringComparison.OrdinalIgnoreCase))
                        {
                            package.DestinationShortName = "Santiago";
                        }
                    }
                    if (string.IsNullOrEmpty(package.HotelImage))
                    {
                    }
                }
                packages = packages.Where(p => !string.IsNullOrEmpty(p.PackagePrice)).OrderBy(p => decimal.TryParse(p.PackagePrice, out var price) ? price : decimal.MaxValue).ToList();
            }
            if (inputs.IsLowest)
            {
                return packages.Where(p => !string.IsNullOrEmpty(p.PackagePrice)).OrderBy(p => decimal.TryParse(p.PackagePrice, out var price) ? price : decimal.MaxValue).ToList();
            }
            if (inputs.IsHighest)
            {
                return packages.Where(p => !string.IsNullOrEmpty(p.PackagePrice)).OrderByDescending(p => decimal.TryParse(p.PackagePrice, out var price) ? price : decimal.MinValue).ToList();
            }
            if (!string.IsNullOrEmpty(inputs.HotelName))
            {
                var hotelNameInputWords = inputs.HotelName.ToLower().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                return packages.Where(p => !string.IsNullOrEmpty(p.PackagePrice)).OrderByDescending(p =>
                {
                    var hotelName = p.OnlyHotelName?.ToLower() ?? string.Empty;
                    return hotelNameInputWords.Count(word => hotelName.Contains(word));
                }).ThenBy(p => p.OnlyHotelName).ToList();
            }
            return packages;
        }
        public async Task<ICollection<Excursion>> GetExcursions(DataTable dataTable, string excursionName = "")
        {
            var excursions = new List<Excursion>();
            var connectionString = _connectionStrings.SqlConnection;
            await using var sqlConnection = new SqlConnection(connectionString);
            await sqlConnection.OpenAsync();
            await using var command = new SqlCommand(Constants.SP_GETEXCURSIONS, sqlConnection);
            command.CommandType = CommandType.StoredProcedure;
            SqlParameter sqlParam = command.Parameters.AddWithValue("@ExcursionTable", dataTable);
            sqlParam.SqlDbType = SqlDbType.Structured;
            sqlParam.TypeName = "dbo.ExcursionType";
            command.Parameters.AddWithValue("@Name", string.IsNullOrEmpty(excursionName) ? string.Empty : excursionName);
            await using SqlDataReader reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var excursion = PackageUtility.GetExcursion(reader);
                excursions.Add(excursion);
            }
            return excursions;
        }
    }
}
