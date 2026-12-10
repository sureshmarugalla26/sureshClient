
using System.Text.Json.Serialization;

namespace MCPClient.API.StateManagement.Chat;

    public class ExploreSummary
    {
        public string SummaryMessage { get; set; } = string.Empty;

        public string FollowUpQuestion { get; set; } = string.Empty;

        public List<FollowupOptions> FollowupOptions { get; set; } = [];


        //  public List<string> FollowupOptions { get; set; } = [];

         


        
    }

    public class FollowupOptions
    {
        public string Question { get; set; } = string.Empty;

        /// <summary>
        /// A second line under the option (spec 0009: the reason a destination is recommended).
        /// Omitted from the wire when null, so options without it are unchanged.
        /// </summary>
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Sublabel { get; set; }
    }

    public class ExploreSummaryStrings
    {
        public string? SummaryMessage { get; set; }

        public string? FollowUpQuestion { get; set; }

        public List<string> FollowupOptions { get; set; } = [];
    }