using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ALG.AI.Agentic.Core.DTOs.Chat
{
    public class ChatRequest : IValidatableObject
    {
        [Required(ErrorMessage = "SessionId is required.")]
        public string? SessionId { get; set; }

        public string AnonymousId { get; set; } = string.Empty;
        [Required(ErrorMessage = "Origin is required.")]
        public string? Origin { get; set; }

        public string? Message { get; set; }
        public string? SuggestionCd { get; set; }

        [Range(0, int.MaxValue, ErrorMessage = "MinPrice must be 0 or more.")]
        public int MinPrice { get; set; }

        [Range(0, int.MaxValue, ErrorMessage = "MaxPrice must be 0 or more.")]
        public int MaxPrice { get; set; }

        public string? DepartureDate { get; set; }
        public string? ReturnDate { get; set; }

        public List<PreferedActivityList>? PreferedActivityList { get; set; }

        [DefaultValue("Main")]
        public string? RequestSource { get; set; }

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            // Ensure DepartureDate is in valid format if provided
            if (!string.IsNullOrWhiteSpace(DepartureDate) && !IsValidDate(DepartureDate))
            {
                yield return new ValidationResult("DepartureDate must be in yyyy-MM-dd format.", new[] { nameof(DepartureDate) });
            }

            // Ensure ReturnDate is in valid format if provided
            if (!string.IsNullOrWhiteSpace(ReturnDate) && !IsValidDate(ReturnDate))
            {
                yield return new ValidationResult("ReturnDate must be in yyyy-MM-dd format.", new[] { nameof(ReturnDate) });
            }

            // Ensure price range is logically valid
            if (MinPrice > MaxPrice && MaxPrice != 0)
            {
                yield return new ValidationResult("MinPrice cannot be greater than MaxPrice.", new[] { nameof(MinPrice), nameof(MaxPrice) });
            }
        }

        private bool IsValidDate(string? date)
        {
            return DateTime.TryParseExact(date, "yyyy-MM-dd", null, System.Globalization.DateTimeStyles.None, out _);
        }
    }

    public class PreferedActivityList
    {
        public string? PreferedActivity { get; set; }
    }
}
