namespace ModelDataService.Interfaces
{
    public interface IResortDataService
    {
        Task<ResortInfo?> GetResortAsync(string hotelCode, string? destinationCode, CancellationToken cancellationToken = default);
    }
}