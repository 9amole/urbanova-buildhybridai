using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Urbanova.Infrastructure.Persistence;

namespace Urbanova.IntegrationTests;

/// <summary>
/// Re-inserts the EF <c>HasData</c> reference rows after a Respawn reset. The insert command is
/// built once from the design-time model (the same source Respawn's deletes run against), then
/// executed over the caller's already-open connection. This avoids creating a DbContext and
/// opening a second connection for what is normally just a handful of reference rows.
/// </summary>
internal sealed class SeedDataRestorer
{
    private readonly string _commandText;
    private readonly IReadOnlyList<(string Name, object Value)> _parameters;

    private SeedDataRestorer(
        string commandText, IReadOnlyList<(string Name, object Value)> parameters)
    {
        _commandText = commandText;
        _parameters = parameters;
    }

    public static SeedDataRestorer Capture(AppDbContext db)
    {
        var statements = new List<string>();
        var parameters = new List<(string Name, object Value)>();

        foreach (var entityType in db.GetService<IDesignTimeModel>().Model.GetEntityTypes())
        {
            var table = entityType.GetTableName();
            var seedRows = entityType.GetSeedData().ToArray();
            File.AppendAllText(
                Path.Combine(Path.GetTempPath(), "urbanova-seed-debug.log"),
                $"entity={entityType.Name} table={table ?? "<null>"} schema={entityType.GetSchema() ?? "<null>"} seeds={seedRows.Length} properties={entityType.GetProperties().Count()}\n");
            if (table is null || seedRows.Length == 0)
                continue;

            var store = StoreObjectIdentifier.Create(entityType, StoreObjectType.Table);
            if (!store.HasValue)
                continue;
            var schema = entityType.GetSchema() ?? "dbo";
            var columns = entityType.GetProperties()
                .Select(property => (Property: property, Column: property.GetColumnName(store.Value)))
                .Where(column => column.Column is not null)
                .ToArray();

            foreach (var seed in seedRows)
            {
                var names = new List<string>();
                var values = new List<string>();

                foreach (var (property, column) in columns)
                {
                    // Navigation entries never appear in GetProperties; null values are left
                    // out so the database default (or NULL) applies exactly as before.
                    if (!seed.TryGetValue(property.Name, out var value) || value is null)
                        continue;

                    var parameterName = $"@seed{parameters.Count}";
                    parameters.Add((parameterName, value));
                    names.Add(Quote(column!));
                    values.Add(parameterName);
                }

                if (names.Count == 0)
                    continue;

                statements.Add(
                    $"INSERT INTO {Quote(schema)}.{Quote(table)} " +
                    $"({string.Join(", ", names)}) VALUES ({string.Join(", ", values)});");
            }
        }

        var restorer = new SeedDataRestorer(string.Join(Environment.NewLine, statements), parameters);
        File.AppendAllText(
            Path.Combine(Path.GetTempPath(), "urbanova-seed-debug.log"),
            $"capture statements={statements.Count} parameters={parameters.Count}\n{restorer._commandText}\n");
        return restorer;
    }

    public async Task RestoreAsync(SqlConnection connection)
    {
        if (_commandText.Length == 0)
            return;

        await using var command = connection.CreateCommand();
        command.CommandText = _commandText;
        foreach (var (name, value) in _parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        await command.ExecuteNonQueryAsync();
    }

    private static string Quote(string identifier) =>
        $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";
}
