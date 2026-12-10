using System.ComponentModel;
using System.ComponentModel.DataAnnotations;

namespace ALG.AI.Agentic.Core
{
    public class SessionRequest : IValidatableObject
    {
        [DefaultValue(1)]
        public int ApplicationId { get; set; }
        [DefaultValue(1)]
        public int InterfaceId { get; set; }

        public string AnonymousId { get; set; } = string.Empty;

        public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
        {
            if (ApplicationId <= 0)
                yield return new ValidationResult("Enter valid ApplicationId", new[] { nameof(ApplicationId) });

            if (InterfaceId <= 0)
                yield return new ValidationResult("Enter valid InterfaceId", new[] { nameof(InterfaceId) });
        }
    }
}
