namespace ALG.AI.Agentic.Core
{
    public class DataReponse
    {
        public DataReponse()
        {
            Themes = new List<Theme>();
            Origins = new List<City>();
            Destinations = new List<City>();
            pricerange = new PriceRange();
            ChatSuggestions = new List<ChatSuggestion>();
            BannerSetting = new BannerSetting();
        }
        public string? SystemMessage { get; set; } = "Let's get started planning your beach vacay. Type your message here.";
        public string? Disclaimer { get; set; } = "*Package prices shown are the lowest found within the past 24 hours. Prices and availability subject to change. Additional terms may apply <a href='https://www.cheapcaribbean.com/legal/privacy-policy' aria-label='More information about your privacy, opens in a new tab' rel='noopener' target='_blank'>Privacy Policy</a>";
        public bool IsCookieCenterEnabled { get; set; } = false;
        public ICollection<Question> Questions { get; set; }
        public ICollection<Theme>? Themes { get; set; }
        public ICollection<City>? Origins { get; set; }
        public ICollection<City>? Destinations { get; set; }
        public PriceRange pricerange { get; set; }
        public List<int> lengthofstay { get; set; } = new List<int> { 3, 4, 5, 6, 7 };
        public ICollection<ChatSuggestion> ChatSuggestions { get; set; }
        public BannerSetting BannerSetting { get; set; }
        public bool IsConversionAutoEnabled { get; set; } = false;
        public bool IsConversionIconEnabled { get; set; } = false;

    }

    public class Question
    {
        public int Order { get; set; }
        public string? QuestionText { get; set; }
        public string? DataType { get; set; }
        public int? SelectableOptions { get; set; }
        public string? QuestionFrame { get; set; }
        public string? Icon { get; set; }
        public ICollection<SubQuestion>? SubQuestions { get; set; }
    }
    public class SubQuestion
    {
        public int Order { get; set; }
        public string? QuestionText { get; set; }
        public string? DataType { get; set; }
        public int? SelectableOptions { get; set; }
        public string? Icon { get; set; }
    }

    public class PriceRange
    {
        public int Min { get; set; } = 300;
        public int Max { get; set; } = 6000;
    }

    public class BannerSetting
    {
        public string? Important { get; set; }
        public DateTime? StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public bool Status { get; set; } = false;
    }
}
