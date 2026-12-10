namespace ModelDataService.SqlDataContext
{
    public class SqlDBConnection : ISqlDBConnection
    {
        public string? SqlConnectionString { get; set; }
    }

    public interface ISqlDBConnection
    {
        public string? SqlConnectionString { get; set; }
    }
}
