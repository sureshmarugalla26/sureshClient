namespace ALG.AI.Agentic.Core
{
    public class City
    {
        public string? CityCode { get; set; }
        public string? CityName { get; set; }
    }

    public class Theme
    {
        public string? ThemeName { get; set; }
    }

    public class Setting
    {
        public string? SettingKey { get; set; } = string.Empty;
        public string? SettingValue { get; set; } = string.Empty;
        public bool IsEnabled { get; set; } = true;
    }

}
