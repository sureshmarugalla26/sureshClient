using ALG.AI.Agentic.Core;
using ALG.AI.Agentic.Core.DTOs.Packages;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using ModelDataService.Configurations;
using ModelDataService.Interfaces;
using ModelDataService.SqlDataContext;
using System.Data;
using System.Runtime;
using System.Text.RegularExpressions;


namespace ModelDataService.Repositories
{
    public class ChatDataRepository : IChatDataRepository
    {
        #region Constants

        private const string GetChatSuggestionsProcedure = "sp_getchatsuggestions";
        private const string GetInterfaceIdByAppIdProcedure = "sp_GetInterfaceIdByAppId";

        private const string SessionIdParameter = "@SessionId";
        private const string BrandIdParameter = "@BrandId";
        private const string InterfaceIdParameter = "@InterfaceId";
        private const string NameParameter = "@Name";
        private const string CreatedOnParameter = "@CreatedOn";
        private const string ApplicationIdParameter = "@AIApplicationId";
        private const string FIdParameter = "@FId";

        #endregion

        #region Variable Declaration

        private readonly ILogger<ChatDataRepository> _logger;
        private readonly ConnectionStringSettings _connectionStringSettings;
        private readonly SqlDBContext _dbContext;
        private readonly SqlDBConnectionFactory _sqlFactory;

        #endregion

        #region Constructor

        public ChatDataRepository(ILogger<ChatDataRepository> logger, IOptions<ConnectionStringSettings> connectionStringSettings)
        {
            _logger = logger;
            _connectionStringSettings = connectionStringSettings.Value;
            _sqlFactory = new SqlDBConnectionFactory(_connectionStringSettings.SqlConnection);
            _dbContext = new SqlDBContext(_sqlFactory);
        }

        #endregion

        #region Public Methods

        public async Task<string> CreateNewChatSessionAsync(Session session, SessionRequest sessionRequest)
        {
            var sessionId = Guid.NewGuid();

            var appInterfaceId = await GetInterfaceIdByAppIdAsync(sessionRequest);

            if (appInterfaceId == 0)
            {
                return Constants.ERROR_SESSION_REQUEST;
            }

            await InsertChatSessionAsync(sessionId, appInterfaceId, session.Name);

            return sessionId.ToString();
        }

        public async Task<ICollection<ChatSuggestion>> GetChatSuggestions(string promptSessionId)
        {
            if (string.IsNullOrWhiteSpace(promptSessionId))
            {
                throw new ArgumentException("Prompt session ID cannot be null or empty.", nameof(promptSessionId));
            }

            var chatSuggestions = new List<ChatSuggestion>();

            try
            {
                await using var connection = CreateConnection();

                await connection.OpenAsync();

                await using var command = new SqlCommand(GetChatSuggestionsProcedure, connection)
                {
                    CommandType = CommandType.StoredProcedure
                };

                command.Parameters.Add(SessionIdParameter, SqlDbType.VarChar).Value = promptSessionId;

                await using var reader = await command.ExecuteReaderAsync();

                while (await reader.ReadAsync())
                {
                    chatSuggestions.Add(MapChatSuggestion(reader));
                }

                return chatSuggestions;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error retrieving chat suggestions for PromptSessionId: {PromptSessionId}", promptSessionId);

                throw;
            }
        }

        public async Task<bool> ManageChatInputs(ChatInputs chatInputs, bool revertBack)
        {
            try
            {
                NormalizeDates(chatInputs);
                CleanAmenities(chatInputs);

                await using var sqlConnection = new SqlConnection(
                    _connectionStringSettings.SqlConnection);

                await sqlConnection.OpenAsync();

                await using var command = new SqlCommand(
                    "[ai].[sp_Chat_ManageChatInputs]",
                    sqlConnection)
                {
                    CommandType = CommandType.StoredProcedure
                };

                AddChatInputParameters(command, chatInputs, revertBack);

                var result = await command.ExecuteNonQueryAsync();

                return result > 0;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error occurred while managing chat inputs for SessionId: {SessionId}",
                    chatInputs?.SessionId);

                return false;
            }
        }

        public async Task InsertResponse(string sessionId, string prompt, string responseStr, string requestStr, int chatCompletionTokens, int promptTokens, ICollection<Package> packages, SearchItemArguments arguments, bool containesPackages, bool isFlow, string suggestionCd, string requestSource)
        {
            await using var connection = CreateConnection();
            using (SqlConnection sqlConnection = new SqlConnection(_connectionStringSettings.SqlConnection))
            {
                await sqlConnection.OpenAsync();
                SqlTransaction transaction = null;

                try
                {
                    transaction = sqlConnection.BeginTransaction();

                    // Insert the first record and get the inserted ID
                    int promptId = 0;
                    using (SqlCommand command = new SqlCommand(Constants.SP_INSERTCHATPROMPT, sqlConnection, transaction))
                    {
                        command.CommandType = CommandType.StoredProcedure;
                        command.Parameters.AddWithValue("@SessionId", sessionId);
                        command.Parameters.AddWithValue("@Text", prompt);
                        command.Parameters.AddWithValue("@CreatedOn", DateTime.UtcNow);
                        command.Parameters.AddWithValue("@IsFlow", isFlow);
                        command.Parameters.AddWithValue("@SuggestionCd", suggestionCd);

                        // Define an output parameter to retrieve the inserted ID
                        SqlParameter insertedIdParam = new SqlParameter("@InsertedId", SqlDbType.Int);
                        insertedIdParam.Direction = ParameterDirection.Output;
                        command.Parameters.Add(insertedIdParam);

                        await command.ExecuteNonQueryAsync();

                        // Retrieve the inserted ID from the output parameter
                        promptId = (int)insertedIdParam.Value;
                    }

                    // Insert the second record using the obtained ID
                    using (SqlCommand command = new SqlCommand(Constants.SP_INSERTCHATRESPONSE, sqlConnection, transaction))
                    {
                        command.CommandType = CommandType.StoredProcedure;
                        command.Parameters.AddWithValue("@ChatPromptId", promptId);
                        command.Parameters.AddWithValue("@Response", responseStr);
                        command.Parameters.AddWithValue("@PromptTokens", promptTokens);
                        command.Parameters.AddWithValue("@CompletionsTokes", chatCompletionTokens);
                        command.Parameters.AddWithValue("@CreatedOn", DateTime.UtcNow);
                        command.Parameters.AddWithValue("@IsPackages", containesPackages);
                        command.Parameters.AddWithValue("@IsItinerary", false);
                        command.Parameters.AddWithValue("@IsFloatingShelly", string.Equals(requestSource, "Floating", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
                        command.Parameters.AddWithValue("@Request", requestStr);
                        await command.ExecuteNonQueryAsync();
                    }

                    transaction.Commit();

                    InsertChatPackages(sqlConnection, promptId, packages, arguments);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex.Message, ex);
                    transaction?.Rollback();
                }
            }
        }

        #endregion

        #region Private Insert Session and Chat Suggestion
        private static void NormalizeDates(ChatInputs chatInputs)
        {
            if (TryParseFutureDate(chatInputs.DepartureDate, out var departureDate))
            {
                chatInputs.DepartureDate = departureDate.ToString("yyyy-MM-dd");
            }

            if (TryParseFutureDate(chatInputs.ReturnDate, out var returnDate))
            {
                chatInputs.ReturnDate = returnDate.ToString("yyyy-MM-dd");
            }

            // If DepartureDate exists but ReturnDate is missing,
            // calculate ReturnDate using Nights or default to 3 nights.
            if (!string.IsNullOrWhiteSpace(chatInputs.DepartureDate) &&
                string.IsNullOrWhiteSpace(chatInputs.ReturnDate) &&
                DateTime.TryParse(chatInputs.DepartureDate, out departureDate))
            {
                var nights = ParseNights(chatInputs.Nights);

                chatInputs.ReturnDate = departureDate
                    .AddDays(nights)
                    .ToString("yyyy-MM-dd");

                chatInputs.Nights = nights.ToString();
            }
        }

        private static bool TryParseFutureDate(string? dateValue, out DateTime futureDate)
        {
            futureDate = default;

            if (string.IsNullOrWhiteSpace(dateValue))
            {
                return false;
            }

            if (!DateTime.TryParse(dateValue, out var parsedDate))
            {
                return false;
            }

            futureDate = EnsureFutureDate(parsedDate);

            return true;
        }

        private static int ParseNights(string? nights)
        {
            return int.TryParse(nights, out var parsedNights) && parsedNights > 0 ? parsedNights : 3;
        }

        private static void CleanAmenities(ChatInputs chatInputs)
        {
            if (string.IsNullOrWhiteSpace(chatInputs.Amenities))
            {
                return;
            }

            var validThemes = ValidateThemes();
            var amenities = chatInputs.Amenities.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(a => a.Trim()).Where(a => !validThemes.Contains(a, StringComparer.OrdinalIgnoreCase)).ToList();
            chatInputs.Amenities = string.Join(", ", amenities);
        }

        private static void AddChatInputParameters(SqlCommand command, ChatInputs chatInputs, bool revertBack)
        {
            command.Parameters.AddWithValue("@SessionId", chatInputs.SessionId);
            command.Parameters.AddWithValue("@Origin", chatInputs.Origin);
            command.Parameters.AddWithValue("@Destination", chatInputs.Destination);
            command.Parameters.AddWithValue("@Month", chatInputs.Month);
            command.Parameters.AddWithValue("@MinPrice", chatInputs.MinPrice);
            command.Parameters.AddWithValue("@MaxPrice", chatInputs.MaxPrice);

            var hasSuggestionCode = !string.IsNullOrWhiteSpace(chatInputs.SuggestionCode);
            command.Parameters.AddWithValue("@DepartureDate", !hasSuggestionCode && !string.IsNullOrWhiteSpace(chatInputs.DepartureDate) ? chatInputs.DepartureDate : DBNull.Value);
            command.Parameters.AddWithValue("@ReturnDate", !hasSuggestionCode && !string.IsNullOrWhiteSpace(chatInputs.ReturnDate) ? chatInputs.ReturnDate : DBNull.Value);
            command.Parameters.AddWithValue("@SuggestionCode", chatInputs.SuggestionCode); command.Parameters.AddWithValue("@MinHotelRating", chatInputs.MinHotelRating);
            command.Parameters.AddWithValue("@MaxHotelRating", chatInputs.MaxHotelRating); command.Parameters.AddWithValue("@HotelThemes", CleanOptionalValue(chatInputs.HotelThemes));
            command.Parameters.AddWithValue("@Amenities", CleanOptionalValue(chatInputs.Amenities)); command.Parameters.AddWithValue("@Excursions", chatInputs.Excursions);
            command.Parameters.AddWithValue("@Restaurants", CleanName(chatInputs.Restaurants)); command.Parameters.AddWithValue("@Activities", CleanOptionalValue(chatInputs.Activities));
            command.Parameters.AddWithValue("@Nights", string.IsNullOrWhiteSpace(chatInputs.Nights) ? "0" : chatInputs.Nights); command.Parameters.AddWithValue("@RevertBack", revertBack);
            command.Parameters.AddWithValue("@HotelName", CleanName(chatInputs.HotelName));
            command.Parameters.AddWithValue("@StartDay", chatInputs.StartDay);
            command.Parameters.AddWithValue("@EndDay", chatInputs.EndDay);
            command.Parameters.AddWithValue("@CalStartDate", IsTravelDateSuggestion(chatInputs) ? chatInputs.DepartureDate : DBNull.Value);
            command.Parameters.AddWithValue("@CalEndDate", IsTravelDateSuggestion(chatInputs) ? chatInputs.ReturnDate : DBNull.Value);
            // Excluded values
            command.Parameters.AddWithValue("@ExcludedDestinations", CleanExcludedValue(chatInputs.ExcludedDestinations));
            command.Parameters.AddWithValue("@ExcludedThemes", CleanExcludedValue(chatInputs.ExcludedThemes));
            command.Parameters.AddWithValue("@ExcludedAmenities", CleanExcludedValue(chatInputs.ExcludedAmenities));
            command.Parameters.AddWithValue("@ExcludedActivities", CleanExcludedValue(chatInputs.ExcludedActivities));
            command.Parameters.AddWithValue("@ExcludedHotelNames", CleanNameWithPiSymbol(chatInputs.ExcludedHotelNames));
            command.Parameters.AddWithValue("@ExcludedNights", CleanOptionalValue(chatInputs.ExcludedNights));
            command.Parameters.AddWithValue("@ExcludedOrigins", CleanOptionalValue(chatInputs.ExcludedOrigins));
        }

        private async Task<int> GetInterfaceIdByAppIdAsync(SessionRequest sessionRequest)
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync();
            await using var command = new SqlCommand(GetInterfaceIdByAppIdProcedure, connection)
            {
                CommandType = CommandType.StoredProcedure
            };
            command.Parameters.AddWithValue(ApplicationIdParameter, sessionRequest.ApplicationId);
            command.Parameters.AddWithValue(FIdParameter, sessionRequest.InterfaceId);
            var result = await command.ExecuteScalarAsync();
            return result != null && result != DBNull.Value ? Convert.ToInt32(result) : 0;
        }

        private async Task InsertChatSessionAsync(Guid sessionId, int appInterfaceId, string sessionName)
        {
            await using var connection = CreateConnection();
            await connection.OpenAsync();
            await using var command = new SqlCommand(Constants.SP_CHATINSERTSESSION, connection)
            {
                CommandType = CommandType.StoredProcedure
            };
            command.Parameters.AddWithValue(SessionIdParameter, sessionId);
            command.Parameters.AddWithValue(BrandIdParameter, string.Empty);
            command.Parameters.AddWithValue(InterfaceIdParameter, appInterfaceId);
            command.Parameters.AddWithValue(NameParameter, sessionName);
            command.Parameters.AddWithValue(CreatedOnParameter, DateTime.UtcNow);

            await command.ExecuteNonQueryAsync();
        }

        private SqlConnection CreateConnection()
        {
            return new SqlConnection(_connectionStringSettings.SqlConnection);
        }

        private static ChatSuggestion MapChatSuggestion(SqlDataReader reader)
        {
            return new ChatSuggestion
            {
                CounterPrompt = GetString(reader, "CounterPrompt"),
                Order = GetInt32(reader, "Order"),
                SugessionText = GetString(reader, "SugessionText"),
                SuggestionCd = GetString(reader, "SuggestionCd"),
                SuggestionPrompt = GetString(reader, "SuggestionPrompt"),
                NumberOfSelection = GetInt32(reader, "NumberOfSelection"),
                ComponentType = GetString(reader, "ComponentType")
            };
        }

        private static string GetString(SqlDataReader reader, string columnName)
        {
            return reader[columnName] == DBNull.Value ? string.Empty : reader[columnName]?.ToString() ?? string.Empty;
        }

        private static int GetInt32(SqlDataReader reader, string columnName)
        {
            return reader[columnName] == DBNull.Value ? 0 : Convert.ToInt32(reader[columnName]);
        }

        #endregion

        #region Manage Inputs Private

        private static bool IsTravelDateSuggestion(ChatInputs chatInputs)
        {
            return string.Equals(chatInputs.SuggestionCode, "TD", StringComparison.OrdinalIgnoreCase);
        }

        private static string CleanOptionalValue(string? value)
        {
            if (string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), "false", StringComparison.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            return value.Trim();
        }

        private static string CleanExcludedValue(string? value)
        {
            var cleanedValue = CleanOptionalValue(value);
            if (string.IsNullOrEmpty(cleanedValue))
            {
                return string.Empty;
            }
            return cleanedValue.Replace(",", "|");
        }

        private static string CleanNameWithPiSymbol(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }
            input = input.Replace(",", "|");

            var unwantedWords = new[]
            {
                "resort",
                "resorts",
                "restaurant",
                "restaurants"
            };

            var pattern = $@"\b({string.Join("|", unwantedWords)})\b";
            var cleaned = Regex.Replace(input, pattern, string.Empty, RegexOptions.IgnoreCase);

            // Normalize spaces around pipes.
            cleaned = Regex.Replace(cleaned, @"\s*\|\s*", "|");

            // Collapse duplicate pipes.
            cleaned = Regex.Replace(cleaned, @"\|{2,}", "|");

            // Collapse duplicate spaces.
            cleaned = Regex.Replace(cleaned, @"\s{2,}", " ");
            return cleaned.Trim('|', ' ');
        }

        private static string CleanName(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            var unwantedWords = new[]
            {
                "resort",
                "resorts",
                "restaurant",
                "restaurants"
            };

            var pattern = $@"\b({string.Join("|", unwantedWords)})\b";

            var result = Regex.Replace(input, pattern, string.Empty, RegexOptions.IgnoreCase);

            return Regex.Replace(result, @"\s{2,}", " ").Trim();
        }

        private static readonly IReadOnlyList<string> Themes =
            new List<string>
            {
            "All-Inclusive",
            "Adults Only",
            "Family",
            "Luxury",
            "Romance",
            "Wedding",
            "Golf",
            "Culture",
            "On the Beach",
            "Nightlife",
            "Dining",
            "Diving",
            "Snorkeling",
            "Shopping",
            "Gaming",
            "Mystery Deal"
            };

        private static List<string> ValidateThemes()
        {
            return Themes.ToList();
        }

        private static readonly IReadOnlyList<string> Destinations = new List<string>
            {
            "antigua",
            "aruba",
            "curacao",
            "jamaica - montego bay",
            "nassau/paradise island - nassau - bahamas",
            "turks and caicos",
            "dominican republic - puerto plata",
            "dominican republic - punta cana",
            "puerto rico - san juan",
            "st. martin/st. maarten",
            "cancun - cancun and riviera maya",
            "cozumel",
            "puerto vallarta - riviera nayarit",
            "los cabos",
            "cartagena",
            "costa rica-liberia",
            "costa rica-san jose",
            "panama city-panama",
            "st.lucia",
            "hawaii-honolulu-oahu",
            "hawaii-maui"
            };

        private static List<string> ValidDestinations()
        {
            return Destinations.ToList();
        }

        private static DateTime EnsureFutureDate(DateTime date)
        {
            var currentDate = DateTime.Now;

            while (date < currentDate)
            {
                date = date.AddYears(1);
            }

            return date;
        }

        #endregion


        #region  Insert Chat Response

        private void InsertChatPackages(SqlConnection sqlConnection, int promptId, ICollection<Package> packages, SearchItemArguments arguments)
        {
            try
            {
                //Insert to ChatPackages tables
                if (packages.Any())
                {
                    DataTable packaesTbl = new DataTable();

                    packaesTbl.Columns.Add(new DataColumn("ChatPromptId", typeof(int)));
                    packaesTbl.Columns.Add(new DataColumn("OriginCode", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("DestinationCode", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("DepartureDate", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("ReturnDate", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("HotelName", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("HotelAddress", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("HotelThemes", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("HotelRating", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("HotelCode", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("OriginName", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("DestinationName", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("PackagePrice", typeof(int)));
                    packaesTbl.Columns.Add(new DataColumn("Nights", typeof(int)));

                    //user inputs:
                    packaesTbl.Columns.Add(new DataColumn("U_Origin", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("U_Destination", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("U_Month", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("U_HotelTheme", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("U_HotelRating", typeof(string)));
                    packaesTbl.Columns.Add(new DataColumn("U_Price", typeof(int)));
                    packaesTbl.Columns.Add(new DataColumn("U_Nights", typeof(int)));


                    foreach (var package in packages)
                    {
                        DataRow dr = packaesTbl.NewRow();

                        dr["ChatPromptId"] = Convert.ToInt32(promptId);
                        dr["OriginCode"] = package.OriginCode;
                        dr["DestinationCode"] = package.DestinationCode;
                        dr["DepartureDate"] = package.DepartureDate;
                        dr["ReturnDate"] = package.ReturnDate;
                        dr["HotelName"] = package.HotelName;
                        dr["HotelAddress"] = package.HotelAddress;
                        dr["HotelThemes"] = package.HotelThemes;
                        dr["HotelRating"] = package.HotelRating;
                        dr["HotelCode"] = package.HotelCode;
                        dr["HotelAddress"] = package.HotelAddress;
                        dr["OriginName"] = package.OriginName;
                        dr["DestinationName"] = package.DestinationName;
                        dr["PackagePrice"] = Convert.ToInt32(package.PackagePrice);
                        dr["Nights"] = Convert.ToInt32(package.Nights);

                        //userinputs
                        dr["U_Origin"] = arguments.OriginName;
                        dr["U_Destination"] = arguments.DestinationName;
                        dr["U_Month"] = arguments.TravelMonth;
                        dr["U_HotelTheme"] = arguments.HotelThemes;
                        // dr["U_HotelRating"] = arguments.HotelRating;

                        int price = 0;
                        int.TryParse(arguments.Price, out price);

                        dr["U_Price"] = price;
                        dr["U_Nights"] = Convert.ToInt32(arguments.Nights);

                        packaesTbl.Rows.Add(dr);
                    }

                    SqlBulkCopy objbulk = new SqlBulkCopy(sqlConnection);

                    objbulk.DestinationTableName = "[dbo].[ChatPackages]";

                    objbulk.ColumnMappings.Add("ChatPromptId", "ChatPromptId");
                    objbulk.ColumnMappings.Add("OriginCode", "OriginCode");
                    objbulk.ColumnMappings.Add("DestinationCode", "DestinationCode");
                    objbulk.ColumnMappings.Add("DepartureDate", "DepartureDate");
                    objbulk.ColumnMappings.Add("ReturnDate", "ReturnDate");
                    objbulk.ColumnMappings.Add("HotelName", "HotelName");
                    objbulk.ColumnMappings.Add("HotelAddress", "HotelAddress");
                    objbulk.ColumnMappings.Add("HotelThemes", "HotelThemes");
                    objbulk.ColumnMappings.Add("HotelRating", "HotelRating");
                    objbulk.ColumnMappings.Add("HotelCode", "HotelCode");
                    objbulk.ColumnMappings.Add("OriginName", "OriginName");
                    objbulk.ColumnMappings.Add("DestinationName", "DestinationName");
                    objbulk.ColumnMappings.Add("PackagePrice", "PackagePrice");
                    objbulk.ColumnMappings.Add("Nights", "Nights");

                    //user inputs
                    objbulk.ColumnMappings.Add("U_Origin", "U_Origin");
                    objbulk.ColumnMappings.Add("U_Destination", "U_Destination");
                    objbulk.ColumnMappings.Add("U_Month", "U_Month");
                    objbulk.ColumnMappings.Add("U_HotelTheme", "U_HotelTheme");
                    objbulk.ColumnMappings.Add("U_HotelRating", "U_HotelRating");
                    objbulk.ColumnMappings.Add("U_Price", "U_Price");
                    objbulk.ColumnMappings.Add("U_Nights", "U_Nights");

                    objbulk.WriteToServer(packaesTbl);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex.Message, ex);
            }
        }


        #endregion
    }
}
