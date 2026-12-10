using Microsoft.Data.SqlClient;
using System.Data;

namespace ModelDataService.SqlDataContext
{
    public class SqlDBContext : IDisposable
    {

        private readonly SqlConnection _client;
        private SqlCommand _spCommand = null!;
        private SqlTransaction _transaction = null!;
        private readonly ISqlDBConnectionFactory _sqlClientFactory;
        public SqlDBContext(ISqlDBConnectionFactory sqlClientFactory)
        {
            _sqlClientFactory = sqlClientFactory;
            _client = _sqlClientFactory.CreateConnection();

        }
        public void CreateSPCommand(string storeProc)
        {
            using (_spCommand = new SqlCommand(storeProc, _client))
            {
                _spCommand.CommandType = CommandType.StoredProcedure;
            }
            OpenConn();
        }
        public void CreateSPCommandTransaction(string storeProc)
        {
            BeginTransaction();
            using (_spCommand = new SqlCommand(storeProc, _client, _transaction))
            {
                _spCommand.CommandType = CommandType.StoredProcedure;
            }
        }
        public void SetParameter(string param, SqlDbType type, Object paramValue, ParameterDirection direction = ParameterDirection.Input)
        {
            SqlParameter parameter = _spCommand.Parameters.Add(param, type);
            parameter.Direction = direction;
            parameter.Value = paramValue;
        }
        public void SetParameter(string param, SqlDbType type, int size, Object paramValue, ParameterDirection direction = ParameterDirection.Input)
        {
            SqlParameter parameter = _spCommand.Parameters.Add(param, type, size);
            parameter.Direction = direction;
            parameter.Value = paramValue;
        }
        public IDataReader ExecuteReader()
        {
            IDataReader reader = _spCommand.ExecuteReader();
            return reader;
        }
        public void ExecuteNonQuery()
        {
            _spCommand.ExecuteNonQuery();
            if (_transaction is null)
            {
                CloseConn();
            }

        }
        public T ExecuteNonQuery<T>(string outParam)
        {
            Type type = typeof(T);
            _spCommand.ExecuteNonQuery();
            if (_transaction is null)
            {
                CloseConn();
            }
            return (T)_spCommand.Parameters[outParam].Value;

        }
        public void BeginTransaction()
        {

            OpenConn();
            _transaction = _client.BeginTransaction();


        }
        public void Commit()
        {

            _transaction.Commit();
            CloseConn();


        }
        public void Rollback()
        {
            _transaction.Rollback();
            CloseConn();

        }
        private void OpenConn()
        {

            if (_client.State != ConnectionState.Open)
            {
                _client.Open();
            }

        }
        public void CloseConn()
        {

            if (_client != null)
            {
                if (_client.State == ConnectionState.Open)
                {
                    _client.Close();
                }
            }

        }
        public void Dispose()
        {
            CloseConn();
        }
    }
}
