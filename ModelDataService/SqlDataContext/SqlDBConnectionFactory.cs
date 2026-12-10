using Microsoft.Data.SqlClient;

namespace ModelDataService.SqlDataContext
{
    public class SqlDBConnectionFactory : ISqlDBConnectionFactory
    {
        private readonly string dbConnectionString;

        public SqlDBConnectionFactory(string dbConnectionString)
        {
            this.dbConnectionString = dbConnectionString;
        }

        public SqlConnection CreateConnection()
        {
            return new SqlConnection(this.dbConnectionString);
        }
    }
}
