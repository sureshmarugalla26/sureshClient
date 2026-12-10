using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Packages;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelDataService.Configurations;
using System.Data;

namespace ModelDataService.Repositories
{
    public class MasterDataRepository : IMasterDataRepository
    {
        private readonly ILogger<MasterDataRepository> _logger;
        private readonly ConnectionStringSettings _connectionStringSettings;

        public MasterDataRepository(ILogger<MasterDataRepository> logger, IOptions<ConnectionStringSettings> connectionStringSettings)
        {
            _logger = logger;
            _connectionStringSettings = connectionStringSettings.Value;
        }

        public async Task<ICollection<City>> GetOrigins()
        {
            var cities = new List<City>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GET_ORIGINS);

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    cities.Add(MapCity(reader));
                }

                return cities;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving origin cities.");

                throw;
            }
        }

        public async Task<ICollection<City>> GetDestinations()
        {
            var cities = new List<City>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GETDESTINATIONS);
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    cities.Add(MapDestinationCity(reader));
                }

                return cities;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving destination cities.");

                throw;
            }
        }

        public async Task<ICollection<Theme>> GetTopThemes()
        {
            var themes = new List<Theme>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();
                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GET_THEMES);
                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    themes.Add(MapTheme(reader));
                }

                return themes;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving top themes.");

                throw;
            }
        }

        public async Task<ICollection<string>> GetTopAmenities()
        {
            var amenities = new List<string>();

            try
            {
                await using var connection = CreateConnection();
                await connection.OpenAsync();
                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GETAMENITIES);
                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    var amenity = MapAmenity(reader);

                    if (!string.IsNullOrWhiteSpace(amenity))
                    {
                        amenities.Add(amenity);
                    }
                }

                return amenities;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving top amenities.");

                throw;
            }
        }

        public async Task<ICollection<string>> GetTopActivities()
        {
            var activities = new List<string>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GETACTIVITIES);

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    var activity = MapActivity(reader);

                    if (!string.IsNullOrWhiteSpace(activity))
                    {
                        activities.Add(activity);
                    }
                }

                return activities;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving top activities.");

                throw;
            }
        }

        public async Task<ICollection<string>> GetCityDestinations()
        {
            var cityDestinations = new List<string>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GETDESTINATIONS);

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    var cityDestination = MapCityDestination(reader);

                    if (!string.IsNullOrWhiteSpace(cityDestination))
                    {
                        cityDestinations.Add(cityDestination);
                    }
                }

                return cityDestinations;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving city destinations.");

                throw;
            }
        }


        public async Task<ICollection<Excursion>> GetExcursions(DataTable dt, string excursionName = "")
        {
            var excursions = new List<Excursion>();

            try
            {
                await using var connection = CreateConnection();
                await connection.OpenAsync();
                await using var command = CreateStoredProcedureCommand(connection, Constants.SP_GETEXCURSIONS);
                var excursionParameter = command.Parameters.Add("@ExcursionTable", SqlDbType.Structured);
                excursionParameter.Value = dt;
                excursionParameter.TypeName = "dbo.ExcursionType";
                command.Parameters.Add("@Name", SqlDbType.NVarChar).Value = string.IsNullOrWhiteSpace(excursionName) ? string.Empty : excursionName;
                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    excursions.Add(MapExcursion(reader));
                }

                return excursions;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving excursions. ExcursionName: {ExcursionName}", excursionName);

                throw;
            }
        }

        public async Task<ICollection<string>> GetAmenitiesList()
        {
            var hotelAmenities = new List<string>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GETHOTELAMENITIESLIST);

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    var amenity = MapAmenityList(reader);

                    if (!string.IsNullOrWhiteSpace(amenity))
                    {
                        hotelAmenities.Add(amenity);
                    }
                }

                hotelAmenities.Add("Pickleball");

                return hotelAmenities;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving hotel amenities list.");

                throw;
            }
        }
        public async Task<ICollection<string>> GetActivitiesList()
        {
            var hotelActivities = new List<string>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.DB_SCHEMA_DATA + Constants.SP_GETHOTELACTIVITIESLIST);
                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    var activity = MapActivityList(reader);

                    if (!string.IsNullOrWhiteSpace(activity))
                    {
                        hotelActivities.Add(activity);
                    }
                }

                return hotelActivities;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving hotel activities list.");

                throw;
            }
        }

        public async Task<DataTable> GetChatSessionsAsync(DateTime? startDate, DateTime? endDate)
        {
            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.SP_GETCHATSESSIONS);

                command.Parameters.Add(CreateDateParameter("@StartDate", startDate));

                command.Parameters.Add(CreateDateParameter("@EndDate", endDate));

                await using var reader = await command.ExecuteReaderAsync();

                var dataTable = new DataTable();

                dataTable.Load(reader);

                return dataTable;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving chat sessions. StartDate: {StartDate}, EndDate: {EndDate}", startDate, endDate);

                throw;
            }
        }

        public async Task<Setting> GetSettingByKey(string settingKey)
        {
            if (string.IsNullOrWhiteSpace(settingKey))
            {
                throw new ArgumentException("Setting key cannot be null or empty.", nameof(settingKey));
            }

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = CreateStoredProcedureCommand(connection, Constants.SP_GETSETTINGBYKEY);

                command.Parameters.Add(new SqlParameter("@SettingKey", SqlDbType.NVarChar)
                {
                    Value = settingKey
                });

                await using var reader =
                    await command.ExecuteReaderAsync();

                if (await reader.ReadAsync())
                {
                    return MapSetting(reader);
                }

                return new Setting();
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error occurred while retrieving setting for key: {SettingKey}",
                    settingKey);

                throw;
            }
        }

        public async Task<ICollection<ChatSuggestion>> GetChatSuggestions(string promptSessionId)
        {
            var chatSuggestions = new List<ChatSuggestion>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();
                await using var command = CreateStoredProcedureCommand(connection, "sp_getchatsuggestions");
                command.Parameters.Add(new SqlParameter("@SessionId", SqlDbType.NVarChar)
                {
                    Value = promptSessionId ?? string.Empty
                });

                await using var reader = await command.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    chatSuggestions.Add(MapChatSuggestion(reader));
                }

                return chatSuggestions;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while retrieving chat suggestions. SessionId: {SessionId}", promptSessionId);

                throw;
            }
        }

        private static ChatSuggestion MapChatSuggestion(SqlDataReader reader)
        {
            return new ChatSuggestion
            {
                CounterPrompt = reader["CounterPrompt"]?.ToString() ?? string.Empty,
                Order = reader["Order"] != DBNull.Value ? Convert.ToInt32(reader["Order"]) : 0,
                SugessionText = reader["SugessionText"]?.ToString() ?? string.Empty,
                SuggestionCd = reader["SuggestionCd"]?.ToString() ?? string.Empty,
                SuggestionPrompt = reader["SuggestionPrompt"]?.ToString() ?? string.Empty,
                NumberOfSelection = reader["NumberOfSelection"] != DBNull.Value ? Convert.ToInt32(reader["NumberOfSelection"]) : 0,
                ComponentType = reader["ComponentType"]?.ToString() ?? string.Empty
            };
        }

        private static Setting MapSetting(SqlDataReader reader)
        {
            return new Setting
            {
                SettingKey = reader["SettingKey"]?.ToString() ?? string.Empty,
                SettingValue = reader["SettingValue"]?.ToString() ?? string.Empty,
                IsEnabled = reader["IsEnabled"] != DBNull.Value && Convert.ToBoolean(reader["IsEnabled"])
            };
        }

        private static SqlParameter CreateDateParameter(string parameterName, DateTime? value)
        {
            return new SqlParameter(parameterName, SqlDbType.DateTime)
            {
                Value = value ?? (object)DBNull.Value
            };
        }

        private static string MapActivityList(SqlDataReader reader)
        {
            return reader["VALUE"]?.ToString() ?? string.Empty;
        }

        private static string MapAmenityList(SqlDataReader reader)
        {
            return reader["VALUE"]?.ToString()?.Replace("†", "") ?? string.Empty;
        }

        private static Excursion MapExcursion(SqlDataReader reader)
        {
            return new Excursion
            {
                Dest_Code = reader["Dest_Code"]?.ToString() ?? string.Empty,
                Week_Day = reader["Week_Day"]?.ToString() ?? string.Empty,
                ProductName = reader["ProductName"]?.ToString() ?? string.Empty,
                BookLink = reader["BookLink"]?.ToString() ?? string.Empty
            };
        }

        private static string MapCityDestination(SqlDataReader reader)
        {
            return reader["City"]?.ToString() ?? string.Empty;
        }

        private static string MapActivity(SqlDataReader reader)
        {
            return reader["Name"]?.ToString() ?? string.Empty;
        }

        private static string MapAmenity(SqlDataReader reader)
        {
            return reader["HotelAmenities"]?.ToString() ?? string.Empty;
        }


        private static City MapCity(SqlDataReader reader)
        {
            return new City
            {
                CityCode = GetString(reader, "CityCode"),
                CityName = GetString(reader, "CityName")
            };
        }

        private static City MapDestinationCity(SqlDataReader reader)
        {
            return new City
            {
                CityCode = reader["CityCode"]?.ToString() ?? string.Empty,
                CityName = reader["City"]?.ToString() ?? string.Empty
            };
        }

        private static Theme MapTheme(SqlDataReader reader)
        {
            return new Theme
            {
                ThemeName = reader["ThemeName"]?.ToString() ?? string.Empty
            };
        }

        private SqlConnection CreateConnection()
        {
            return new SqlConnection(_connectionStringSettings.SqlConnection);
        }

        private static SqlCommand CreateStoredProcedureCommand(SqlConnection connection, string storedProcedureName)
        {
            return new SqlCommand(storedProcedureName, connection)
            {
                CommandType = CommandType.StoredProcedure
            };
        }

        private static string GetString(SqlDataReader reader, string columnName)
        {
            return reader[columnName]?.ToString() ?? string.Empty;
        }
    }
}