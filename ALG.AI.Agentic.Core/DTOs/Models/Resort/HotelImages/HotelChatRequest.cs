using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace ALG.AI.Agentic.Core.DTOs.Models.Resort.HotelImages
{
    public class HotelChatRequest
    {
        public string? SessionId { get; set; }
        public string? Message { get; set; }
        [DefaultValue("CC")]
        public string? Brand { get; set; }
        public string? HotelCode { get; set; }
        public string? HotelName { get; set; }
        public string? Destination { get; set; }
        [DefaultValue("JFK")]
        public string? Origin { get; set; }
        [DefaultValue(3)]
        public int Nights { get; set; }
        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (string.IsNullOrEmpty(Message))
            {
                yield return new ValidationResult("Enter Message", new[] { nameof(Message) });
            }
            if (string.IsNullOrEmpty(HotelCode))
            {
                yield return new ValidationResult("Enter HotelCode", new[] { nameof(HotelCode) });
            }
            if (string.IsNullOrEmpty(HotelName))
            {
                yield return new ValidationResult("Enter Hotel Name", new[] { nameof(HotelName) });
            }
        }
    }
}
