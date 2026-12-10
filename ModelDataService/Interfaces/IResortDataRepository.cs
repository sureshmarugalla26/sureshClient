
namespace ModelDataService.Interfaces
{
    public interface IResortDataRepository
    {
        Task<ResortInfo?> GetResortAsync(string hotelCode, string? destinationCode, CancellationToken cancellationToken = default);
    }
}