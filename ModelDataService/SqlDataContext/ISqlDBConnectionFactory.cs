using Microsoft.Data.SqlClient;

namespace ModelDataService.SqlDataContext
{
    public interface ISqlDBConnectionFactory
    {
        SqlConnection CreateConnection();
    }
}
