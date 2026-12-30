using System.Data;
using Dapper;

namespace Plus.HabboHotel.Users;

// Dapper executes a list once per row. Bind a bounded set of rows to a single INSERT instead.
internal sealed class UserSaveBatch : SqlMapper.IDynamicParameters
{
    internal const int Limit = 64;
    private static readonly string[] Names = Enumerable.Range(0, 1 + Limit * 3).Select(i => $"p{i}").ToArray();
    private readonly object[] _values;
    private int _next;

    public UserSaveBatch(int userId, int count, int fields)
    {
        _values = new object[1 + count * fields];
        Add(userId);
    }

    public void Add(object value) => _values[_next++] = value;

    public static string[] Statements(string insert, int fields, string update)
    {
        var statements = new string[Limit + 1];
        var sql = new System.Text.StringBuilder(insert);

        for (var row = 0; row < Limit; row++) {
            sql.Append(row == 0 ? "(@p0" : ",(@p0");

            for (var column = 0; column < fields; column++) {
                sql.Append(",@").Append(Names[1 + row * fields + column]);
            }

            sql.Append(')');
            statements[row + 1] = sql.ToString() + update;
        }

        return statements;
    }

    void SqlMapper.IDynamicParameters.AddParameters(IDbCommand command, SqlMapper.Identity identity)
    {
        for (var i = 0; i < _next; i++) {
            var parameter = command.CreateParameter();
            parameter.ParameterName = Names[i];
            parameter.Value = _values[i];
            command.Parameters.Add(parameter);
        }
    }
}
