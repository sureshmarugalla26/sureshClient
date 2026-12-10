using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ModelDataService.Interfaces
{
    public interface IResortShellyImageDataRepository
    {
        Task<string?> GetSchemaJsonAsync(string hotelCode, string destinationCode, CancellationToken cancellationToken = default);
    }
}
