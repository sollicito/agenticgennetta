using CodeGenNetta.Security;
using Microsoft.Data.SqlClient;

namespace CodeGenNetta.Database;

public interface ISqlDatabaseService
{
    Task<DatabaseSchemaSnapshot> IntrospectSchemaAsync(
        string connectionString,
        IReadOnlyList<string>? tableFilter = null,
        CancellationToken ct = default);

    Task<(DatabasePreMigrationResult Result, string EffectiveConnectionString)> ExecutePreMigrationAsync(
        string sourceConnectionString,
        DatabasePreMigrationPlan plan,
        bool dryRun,
        CancellationToken ct = default);

    string BuildTargetConnectionString(string sourceConnectionString, string targetDatabase);
}

public sealed class SqlServerDatabaseService : ISqlDatabaseService
{
    public string BuildTargetConnectionString(string sourceConnectionString, string targetDatabase)
    {
        InputValidator.ValidateDatabaseName(targetDatabase);
        var builder = new SqlConnectionStringBuilder(sourceConnectionString)
        {
            InitialCatalog = targetDatabase
        };
        return builder.ConnectionString;
    }

    public async Task<DatabaseSchemaSnapshot> IntrospectSchemaAsync(
        string connectionString,
        IReadOnlyList<string>? tableFilter = null,
        CancellationToken ct = default)
    {
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);

        string dbName = conn.Database;
        int compatLevel = 120;

        await using (var compatCmd = new SqlCommand("SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME();", conn))
        {
            object? val = await compatCmd.ExecuteScalarAsync(ct);
            if (val is not null && val != DBNull.Value)
            {
                compatLevel = Convert.ToInt32(val);
            }
        }

        var filterSet = (tableFilter ?? [])
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.Trim())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        bool MatchesFilter(string schema, string name) =>
            filterSet.Count == 0 ||
            filterSet.Contains(name) ||
            filterSet.Contains($"{schema}.{name}");

        // 1. Tables & views
        var tableOrder = new List<(string Schema, string Name, bool IsView)>();
        const string tablesSql = """
            SELECT s.name AS SchemaName, o.name AS ObjectName, CASE WHEN o.type = 'V' THEN 1 ELSE 0 END AS IsView
            FROM sys.objects o
            INNER JOIN sys.schemas s ON o.schema_id = s.schema_id
            WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
            ORDER BY s.name, o.name;
            """;

        await using (var cmd = new SqlCommand(tablesSql, conn))
        await using (SqlDataReader r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                string schema = r.GetString(0);
                string name = r.GetString(1);
                bool isView = r.GetInt32(2) == 1;
                if (MatchesFilter(schema, name))
                {
                    tableOrder.Add((schema, name, isView));
                }
            }
        }

        // 2. Columns
        var colsByTable = new Dictionary<string, List<ColumnSchema>>(StringComparer.OrdinalIgnoreCase);
        const string colsSql = """
            SELECT
                s.name AS SchemaName,
                o.name AS TableName,
                c.name AS ColumnName,
                t.name AS TypeName,
                CAST(c.max_length AS INT) AS MaxLength,
                CAST(c.precision AS INT) AS PrecisionVal,
                CAST(c.scale AS INT) AS ScaleVal,
                c.is_nullable,
                c.is_identity,
                c.is_computed,
                dc.definition AS DefaultDef
            FROM sys.columns c
            INNER JOIN sys.objects o ON c.object_id = o.object_id
            INNER JOIN sys.schemas s ON o.schema_id = s.schema_id
            INNER JOIN sys.types t ON c.user_type_id = t.user_type_id
            LEFT JOIN sys.default_constraints dc ON c.default_object_id = dc.object_id
            WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
            ORDER BY s.name, o.name, c.column_id;
            """;

        await using (var cmd = new SqlCommand(colsSql, conn))
        await using (SqlDataReader r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                string key = $"{r.GetString(0)}.{r.GetString(1)}";
                if (!colsByTable.TryGetValue(key, out List<ColumnSchema>? list))
                {
                    list = [];
                    colsByTable[key] = list;
                }

                string typeName = r.GetString(3);
                int rawLen = r.GetInt32(4);
                int? charLen = rawLen < 0
                    ? -1
                    : (typeName.Equals("nvarchar", StringComparison.OrdinalIgnoreCase) || typeName.Equals("nchar", StringComparison.OrdinalIgnoreCase))
                        ? rawLen / 2
                        : rawLen;

                list.Add(new ColumnSchema(
                    Name: r.GetString(2),
                    DataType: typeName,
                    MaxLength: charLen,
                    Precision: r.GetInt32(5),
                    Scale: r.GetInt32(6),
                    IsNullable: r.GetBoolean(7),
                    IsIdentity: r.GetBoolean(8),
                    IsComputed: r.GetBoolean(9),
                    DefaultDefinition: r.IsDBNull(10) ? null : r.GetString(10)));
            }
        }

        // 3. Primary keys
        var pksByTable = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        const string pkSql = """
            SELECT s.name, t.name, c.name
            FROM sys.indexes i
            INNER JOIN sys.index_columns ic ON i.object_id = ic.object_id AND i.index_id = ic.index_id
            INNER JOIN sys.columns c ON ic.object_id = c.object_id AND ic.column_id = c.column_id
            INNER JOIN sys.tables t ON i.object_id = t.object_id
            INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
            WHERE i.is_primary_key = 1 AND t.is_ms_shipped = 0
            ORDER BY s.name, t.name, ic.key_ordinal;
            """;

        await using (var cmd = new SqlCommand(pkSql, conn))
        await using (SqlDataReader r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                string key = $"{r.GetString(0)}.{r.GetString(1)}";
                if (!pksByTable.TryGetValue(key, out List<string>? list))
                {
                    list = [];
                    pksByTable[key] = list;
                }
                list.Add(r.GetString(2));
            }
        }

        // 4. Foreign keys
        var fksByTable = new Dictionary<string, List<ForeignKeySchema>>(StringComparer.OrdinalIgnoreCase);
        const string fkSql = """
            SELECT
                fk.name,
                ps.name AS ChildSchema,
                pt.name AS ChildTable,
                pc.name AS ChildColumn,
                rs.name AS ParentSchema,
                rt.name AS ParentTable,
                rc.name AS ParentColumn,
                fk.delete_referential_action_desc
            FROM sys.foreign_keys fk
            INNER JOIN sys.foreign_key_columns fkc ON fk.object_id = fkc.constraint_object_id
            INNER JOIN sys.tables pt ON fkc.parent_object_id = pt.object_id
            INNER JOIN sys.schemas ps ON pt.schema_id = ps.schema_id
            INNER JOIN sys.columns pc ON fkc.parent_object_id = pc.object_id AND fkc.parent_column_id = pc.column_id
            INNER JOIN sys.tables rt ON fkc.referenced_object_id = rt.object_id
            INNER JOIN sys.schemas rs ON rt.schema_id = rs.schema_id
            INNER JOIN sys.columns rc ON fkc.referenced_object_id = rc.object_id AND fkc.referenced_column_id = rc.column_id
            ORDER BY fk.name, fkc.constraint_column_id;
            """;

        await using (var cmd = new SqlCommand(fkSql, conn))
        await using (SqlDataReader r = await cmd.ExecuteReaderAsync(ct))
        {
            while (await r.ReadAsync(ct))
            {
                string key = $"{r.GetString(1)}.{r.GetString(2)}";
                if (!fksByTable.TryGetValue(key, out List<ForeignKeySchema>? list))
                {
                    list = [];
                    fksByTable[key] = list;
                }
                list.Add(new ForeignKeySchema(
                    Name: r.GetString(0),
                    FromColumn: r.GetString(3),
                    ReferencedSchema: r.GetString(4),
                    ReferencedTable: r.GetString(5),
                    ReferencedColumn: r.GetString(6),
                    DeleteAction: r.GetString(7)));
            }
        }

        // 5. Best-effort approximate row counts
        var rowCounts = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            const string rowsSql = """
                SELECT s.name, t.name, SUM(p.rows)
                FROM sys.tables t
                INNER JOIN sys.schemas s ON t.schema_id = s.schema_id
                INNER JOIN sys.partitions p ON t.object_id = p.object_id AND p.index_id IN (0, 1)
                WHERE t.is_ms_shipped = 0
                GROUP BY s.name, t.name;
                """;
            await using var cmd = new SqlCommand(rowsSql, conn);
            await using SqlDataReader r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                rowCounts[$"{r.GetString(0)}.{r.GetString(1)}"] = r.IsDBNull(2) ? 0L : r.GetInt64(2);
            }
        }
        catch
        {
            // Non-fatal when login lacks sys.partitions metadata permissions.
        }

        var tables = new List<TableSchema>(tableOrder.Count);
        foreach ((string schema, string name, bool isView) in tableOrder)
        {
            string key = $"{schema}.{name}";
            tables.Add(new TableSchema(
                schema,
                name,
                isView,
                colsByTable.GetValueOrDefault(key) ?? [],
                pksByTable.GetValueOrDefault(key) ?? [],
                fksByTable.GetValueOrDefault(key) ?? [],
                rowCounts.GetValueOrDefault(key)));
        }

        return new DatabaseSchemaSnapshot(dbName, compatLevel, tables);
    }

    public async Task<(DatabasePreMigrationResult Result, string EffectiveConnectionString)> ExecutePreMigrationAsync(
        string sourceConnectionString,
        DatabasePreMigrationPlan plan,
        bool dryRun,
        CancellationToken ct = default)
    {
        InputValidator.ValidateDatabaseName(plan.TargetDatabase);
        string targetConn = BuildTargetConnectionString(sourceConnectionString, plan.TargetDatabase);
        string redactedTarget = SecretRedactor.Redact(targetConn);

        if (dryRun)
        {
            var dryResult = new DatabasePreMigrationResult(
                Executed: false,
                DryRun: true,
                SourceDatabase: plan.SourceDatabase,
                TargetDatabase: plan.TargetDatabase,
                TablesCreated: plan.Tables.Count,
                RowsCopied: 0,
                EffectiveConnectionStringRedacted: redactedTarget,
                Summary: $"[dry-run] Would create new database '{plan.TargetDatabase}' with {plan.Tables.Count} modernized table(s) (copyData={plan.CopyData}) without modifying '{plan.SourceDatabase}'.",
                Warnings: plan.Warnings);
            return (dryResult, sourceConnectionString);
        }

        var warnings = new List<string>(plan.Warnings);

        // 1. Create the new database via master (refuse if it already exists so we never overwrite an existing database)
        string masterConn = BuildTargetConnectionString(sourceConnectionString, "master");
        await using (var master = new SqlConnection(masterConn))
        {
            await master.OpenAsync(ct);
            await using (var existsCmd = new SqlCommand("SELECT DB_ID(@dbName);", master))
            {
                existsCmd.Parameters.AddWithValue("@dbName", plan.TargetDatabase);
                object? existingId = await existsCmd.ExecuteScalarAsync(ct);
                if (existingId is not null && existingId != DBNull.Value)
                {
                    throw new InvalidOperationException(
                        $"Target database '{plan.TargetDatabase}' already exists. Choose a new target database name so existing data is never overwritten.");
                }
            }

            string createSql = $"CREATE DATABASE {LegacySchemaAuditor.QuoteSqlIdentifier(plan.TargetDatabase)};";
            await using var createCmd = new SqlCommand(createSql, master) { CommandTimeout = 120 };
            await createCmd.ExecuteNonQueryAsync(ct);
        }

        // 2. Apply modernized DDL inside the new database
        long totalRowsCopied = 0;
        await using (var target = new SqlConnection(targetConn))
        {
            await target.OpenAsync(ct);
            await using (var ddlCmd = new SqlCommand(plan.DdlScript, target) { CommandTimeout = 300 })
            {
                await ddlCmd.ExecuteNonQueryAsync(ct);
            }

            // 3. Copy data if requested
            if (plan.CopyData && plan.Tables.Count > 0 && !string.IsNullOrWhiteSpace(plan.DataCopyScript))
            {
                await using var copyCmd = new SqlCommand(plan.DataCopyScript, target) { CommandTimeout = 600 };
                await copyCmd.ExecuteNonQueryAsync(ct);

                // 4. Verify row counts
                try
                {
                    await using var verCmd = new SqlCommand(plan.VerificationScript, target) { CommandTimeout = 120 };
                    await using SqlDataReader reader = await verCmd.ExecuteReaderAsync(ct);
                    while (await reader.ReadAsync(ct))
                    {
                        string srcTbl = reader.GetString(0);
                        string dstTbl = reader.GetString(1);
                        long srcRows = Convert.ToInt64(reader.GetValue(2));
                        long dstRows = Convert.ToInt64(reader.GetValue(3));
                        totalRowsCopied += dstRows;
                        if (srcRows != dstRows)
                        {
                            warnings.Add($"Row-count mismatch on {srcTbl} -> {dstTbl}: source={srcRows}, target={dstRows}.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    warnings.Add($"Row-count verification query could not complete: {SecretRedactor.Redact(ex.Message)}");
                }
            }
        }

        var result = new DatabasePreMigrationResult(
            Executed: true,
            DryRun: false,
            SourceDatabase: plan.SourceDatabase,
            TargetDatabase: plan.TargetDatabase,
            TablesCreated: plan.Tables.Count,
            RowsCopied: totalRowsCopied,
            EffectiveConnectionStringRedacted: redactedTarget,
            Summary: $"Created modernized staging database '{plan.TargetDatabase}' ({plan.Tables.Count} table(s), {totalRowsCopied} row(s) copied). Original '{plan.SourceDatabase}' was not modified.",
            Warnings: warnings);

        return (result, targetConn);
    }
}
