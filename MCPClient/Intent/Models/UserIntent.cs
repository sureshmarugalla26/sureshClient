
namespace MCPClient.API.Intent.Models;

public enum UserIntent
{
    General = 0,

    Package = 1,

    Resort = 2,

    RestaurantMenu = 3,

    PowerReview = 4,

    ServiceRequest = 5,

    Greeting = 6,

    /// <summary>Spec 0010: nothing to do with travel. Reported as "general" on the wire.</summary>
    OutOfScope = 7,

    /// <summary>
    /// Spec 0013: a service topic answered with its fixed reply. Set only by routing, never by the
    /// classifier, and reported as "service" on the wire.
    /// </summary>
    ServiceRedirect = 8,

    /// <summary>
    /// Spec 0014: a change of departure origin answered with its fixed reply. Set only by routing, never
    /// by the classifier, and reported as "general" on the wire.
    /// </summary>
    OriginChange = 9
}