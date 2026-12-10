using ModelDataService.ModelEntities.RestaurantMenu;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ModelDataService.Interfaces
{
    public interface IRestaurantMenuDataRepository
    {
        Task<HotelMenuData?> GetRestaurantMenuAsync(
            string hotelCode,
            string destinationCode,
            CancellationToken cancellationToken = default);
    }
}
