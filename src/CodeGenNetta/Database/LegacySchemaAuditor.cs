using System.Text;
using System.Text.RegularExpressions;
using CodeGenNetta.Security;

namespace CodeGenNetta.Database;

/// <summary>
/// Audits poorly designed or legacy SQL Server schemas for EF Core 8 and ASP.NET Core scaffolding
/// hazards and synthesizes a non-destructive pre-migration plan targeting a brand-new modernized database.
/// </summary>
public static partial class LegacySchemaAuditor
{
    private static readonly HashSet<string> LegacyTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "text", "ntext", "image", "datetime", "smalldatetime", "money", "smallmoney", "timestamp"
    };

    private static readonly HashSet<string> UnsupportedTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "sql_variant", "hierarchyid", "geometry", "geography"
    };

    private static readonly HashSet<string> ReservedKeywords = new(StringComparer.OrdinalIgnoreCase)
    {
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked",
        "class", "const", "continue", "decimal", "default", "delegate", "do", "double", "else",
        "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for",
        "foreach", "goto", "group", "if", "implicit", "in", "index", "int", "interface", "internal",
        "is", "key", "lock", "long", "namespace", "new", "null", "object", "operator", "order",
        "out", "override", "params", "private", "protected", "public", "readonly", "ref", "return",
        "sbyte", "sealed", "select", "short", "sizeof", "stackalloc", "static", "string", "struct",
        "switch", "table", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked",
        "unsafe", "user", "ushort", "using", "value", "values", "virtual", "void", "volatile", "where", "while"
    };

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$", RegexOptions.Compiled)]
    private static partial Regex CleanIdentifierRegex();

    [GeneratedRegex(@"[^A-Za-z0-9]+", RegexOptions.Compiled)]
    private static partial Regex SeparatorRegex();

    public static DatabaseAuditReport Audit(DatabaseSchemaSnapshot snapshot)
    {
        var issues = new List<SchemaIssue>();
        List<TableSchema> baseTables = snapshot.Tables.Where(t => !t.IsView).ToList();
        List<TableSchema> views = snapshot.Tables.Where(t => t.IsView).ToList();

        if (snapshot.CompatibilityLevel > 0 && snapshot.CompatibilityLevel < 120)
        {
            issues.Add(new SchemaIssue(
                SchemaIssueKind.LowCompatibilityLevel,
                SchemaIssueSeverity.Warning,
                "sys",
                snapshot.DatabaseName,
                null,
                $"Database compatibility level is {snapshot.CompatibilityLevel} (older than SQL Server 2014 / level 120).",
                "Stage into a new database at compatibility level 120+ and configure EF Core UseCompatibilityLevel."));
        }

        // Cross-schema table name collisions (e.g., dbo.Users and sales.Users)
        foreach (IGrouping<string, TableSchema> group in baseTables.GroupBy(t => NormalizeIdentifier(t.Name, "Entity"), StringComparer.OrdinalIgnoreCase))
        {
            if (group.Count() > 1)
            {
                string colliding = string.Join(", ", group.Select(g => g.FullName));
                foreach (TableSchema tbl in group)
                {
                    issues.Add(new SchemaIssue(
                        SchemaIssueKind.CrossSchemaNameCollision,
                        SchemaIssueSeverity.Blocking,
                        tbl.Schema,
                        tbl.Name,
                        null,
                        $"Table '{tbl.FullName}' collides with another table after identifier normalization ({colliding}).",
                        "Prefix colliding non-dbo table names in the modernized staging database."));
                }
            }
        }

        // Known table lookup for missing-FK heuristic
        var tableNames = new HashSet<string>(baseTables.Select(t => NormalizeIdentifier(t.Name, "Entity")), StringComparer.OrdinalIgnoreCase);

        foreach (TableSchema table in baseTables)
        {
            if (!IsCleanIdentifier(table.Name))
            {
                issues.Add(new SchemaIssue(
                    SchemaIssueKind.ProblematicTableName,
                    SchemaIssueSeverity.Warning,
                    table.Schema,
                    table.Name,
                    null,
                    $"Table '{table.FullName}' contains spaces, symbols, a leading digit, or a reserved keyword.",
                    $"Normalize table name to '{NormalizeIdentifier(table.Name, "Entity")}' in a modernized staging database."));
            }

            if (table.PrimaryKeyColumns.Count == 0)
            {
                issues.Add(new SchemaIssue(
                    SchemaIssueKind.NoPrimaryKey,
                    SchemaIssueSeverity.Blocking,
                    table.Schema,
                    table.Name,
                    null,
                    $"Heap table '{table.FullName}' has no primary key; EF Core treats it as keyless (read-only) and aspnet-codegenerator cannot scaffold CRUD.",
                    "Add a surrogate INT IDENTITY(1,1) primary key column in a new modernized database."));
            }
            else if (table.PrimaryKeyColumns.Count > 1)
            {
                issues.Add(new SchemaIssue(
                    SchemaIssueKind.CompositePrimaryKey,
                    SchemaIssueSeverity.Blocking,
                    table.Schema,
                    table.Name,
                    null,
                    $"Table '{table.FullName}' has a {table.PrimaryKeyColumns.Count}-column composite primary key ({string.Join(", ", table.PrimaryKeyColumns)}); standard ASP.NET Core MVC/API CRUD scaffolding fails on composite keys.",
                    "Add a surrogate INT IDENTITY(1,1) primary key and preserve the natural composite key as a UNIQUE index in a modernized database."));
            }

            if (table.Columns.Count > 40)
            {
                issues.Add(new SchemaIssue(
                    SchemaIssueKind.WideTable,
                    SchemaIssueSeverity.Info,
                    table.Schema,
                    table.Name,
                    null,
                    $"Table '{table.FullName}' has {table.Columns.Count} columns; wide denormalized tables create cluttered CRUD forms.",
                    "Review generated Razor views or consider projecting into view models after scaffolding."));
            }

            var fkFromCols = new HashSet<string>(table.ForeignKeys.Select(f => f.FromColumn), StringComparer.OrdinalIgnoreCase);
            var pkCols = new HashSet<string>(table.PrimaryKeyColumns, StringComparer.OrdinalIgnoreCase);

            foreach (ColumnSchema col in table.Columns)
            {
                if (!IsCleanIdentifier(col.Name))
                {
                    issues.Add(new SchemaIssue(
                        SchemaIssueKind.ProblematicColumnName,
                        SchemaIssueSeverity.Warning,
                        table.Schema,
                        table.Name,
                        col.Name,
                        $"Column '{table.FullName}.{col.Name}' contains spaces, symbols, a leading digit, or a reserved keyword.",
                        $"Rename column to '{NormalizeIdentifier(col.Name, "Col")}' in the modernized staging database."));
                }

                string dt = col.DataType.Trim().ToLowerInvariant();
                if (UnsupportedTypes.Contains(dt))
                {
                    issues.Add(new SchemaIssue(
                        SchemaIssueKind.UnsupportedDataType,
                        SchemaIssueSeverity.Blocking,
                        table.Schema,
                        table.Name,
                        col.Name,
                        $"Column '{table.FullName}.{col.Name}' uses '{col.DataType}', which EF Core 8 cannot scaffold cleanly into standard SQL Server CRUD models.",
                        $"Convert '{col.DataType}' to NVARCHAR(MAX) in the modernized staging database."));
                }
                else if (LegacyTypes.Contains(dt))
                {
                    issues.Add(new SchemaIssue(
                        SchemaIssueKind.LegacyDataType,
                        SchemaIssueSeverity.Warning,
                        table.Schema,
                        table.Name,
                        col.Name,
                        $"Column '{table.FullName}.{col.Name}' uses legacy SQL Server type '{col.DataType}'.",
                        $"Modernize '{col.DataType}' to '{MapModernSqlType(col, out _)}' in the staging database."));
                }

                if (!pkCols.Contains(col.Name) && !fkFromCols.Contains(col.Name) && LooksLikeMissingForeignKey(col.Name, tableNames, NormalizeIdentifier(table.Name, "Entity")))
                {
                    issues.Add(new SchemaIssue(
                        SchemaIssueKind.MissingForeignKeyCandidate,
                        SchemaIssueSeverity.Info,
                        table.Schema,
                        table.Name,
                        col.Name,
                        $"Column '{table.FullName}.{col.Name}' looks like a foreign key reference but has no FOREIGN KEY constraint.",
                        "Verify referential integrity and consider adding a foreign key constraint so EF Core generates navigation properties."));
                }
            }

            // Detect cascade delete cycles or multiple cascade paths
            int cascadeCount = table.ForeignKeys.Count(f => f.DeleteAction.Equals("CASCADE", StringComparison.OrdinalIgnoreCase));
            bool selfCascade = table.ForeignKeys.Any(f =>
                f.DeleteAction.Equals("CASCADE", StringComparison.OrdinalIgnoreCase) &&
                f.ReferencedSchema.Equals(table.Schema, StringComparison.OrdinalIgnoreCase) &&
                f.ReferencedTable.Equals(table.Name, StringComparison.OrdinalIgnoreCase));

            if (selfCascade || cascadeCount >= 2)
            {
                issues.Add(new SchemaIssue(
                    SchemaIssueKind.CascadeCycleRisk,
                    SchemaIssueSeverity.Warning,
                    table.Schema,
                    table.Name,
                    null,
                    $"Table '{table.FullName}' has {(selfCascade ? "a self-referencing ON DELETE CASCADE" : $"{cascadeCount} ON DELETE CASCADE paths")} that can cause SQL Server multiple-cascade-path errors.",
                    "Recreate foreign keys with ON DELETE NO ACTION in the modernized staging database."));
            }
        }

        int score = 100;
        foreach (SchemaIssue issue in issues)
        {
            score -= issue.Severity switch
            {
                SchemaIssueSeverity.Blocking => 14,
                SchemaIssueSeverity.Warning => 5,
                _ => 1
            };
        }
        score = Math.Clamp(score, 0, 100);

        int blocking = issues.Count(i => i.Severity == SchemaIssueSeverity.Blocking);
        int warnings = issues.Count(i => i.Severity == SchemaIssueSeverity.Warning);
        bool preMigrateRecommended = blocking > 0 || warnings >= 3;

        string summary = issues.Count == 0
            ? $"Database '{snapshot.DatabaseName}' passed schema audit ({baseTables.Count} table(s), {views.Count} view(s), health {score}/100). Ready for direct code generation."
            : $"Database '{snapshot.DatabaseName}' scored {score}/100 ({baseTables.Count} table(s), {views.Count} view(s)): {blocking} blocking, {warnings} warning, {issues.Count - blocking - warnings} info issue(s)." +
              (preMigrateRecommended ? " Pre-migrating to a new modernized database is recommended (requires explicit approval)." : " Direct scaffolding is viable with minor warnings.");

        return new DatabaseAuditReport(
            snapshot.DatabaseName,
            snapshot.CompatibilityLevel,
            baseTables.Count,
            views.Count,
            score,
            preMigrateRecommended,
            issues,
            summary);
    }

    public static DatabasePreMigrationPlan BuildPreMigrationPlan(
        DatabaseSchemaSnapshot snapshot,
        DatabaseAuditReport audit,
        string? targetDatabaseName = null,
        bool copyData = true)
    {
        string defaultTarget = SuggestModernizedDatabaseName(snapshot.DatabaseName);
        string targetDb = string.IsNullOrWhiteSpace(targetDatabaseName) ? defaultTarget : targetDatabaseName.Trim();
        InputValidator.ValidateDatabaseName(targetDb);

        if (targetDb.Equals(snapshot.DatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                $"Target database '{targetDb}' must be different from source database '{snapshot.DatabaseName}' so the original database is never modified in place.",
                nameof(targetDatabaseName));
        }

        List<TableSchema> baseTables = snapshot.Tables.Where(t => !t.IsView).ToList();
        var warnings = new List<string>();
        int viewCount = snapshot.Tables.Count(t => t.IsView);
        if (viewCount > 0)
        {
            warnings.Add($"{viewCount} SQL view(s) in '{snapshot.DatabaseName}' are excluded from base-table staging and remain untouched in the source database.");
        }

        // Resolve target table names (avoid collisions across schemas and after normalization)
        var rawNormalizedGroups = baseTables
            .GroupBy(t => NormalizeIdentifier(t.Name, "Entity"), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        var usedTargetTables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var tableMappings = new List<TableMigrationMapping>();
        var tableLookup = new Dictionary<string, TableMigrationMapping>(StringComparer.OrdinalIgnoreCase);

        foreach (TableSchema table in baseTables)
        {
            string normalizedBase = NormalizeIdentifier(table.Name, "Entity");
            string candidate = normalizedBase;
            if (rawNormalizedGroups.GetValueOrDefault(normalizedBase) > 1 &&
                !table.Schema.Equals("dbo", StringComparison.OrdinalIgnoreCase))
            {
                candidate = NormalizeIdentifier($"{table.Schema}_{table.Name}", "Entity");
            }
            string targetTable = DeduplicateIdentifier(candidate, usedTargetTables);

            bool needsSurrogate = table.PrimaryKeyColumns.Count == 0 || table.PrimaryKeyColumns.Count > 1;
            bool convertedComposite = table.PrimaryKeyColumns.Count > 1;

            var usedColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var colMappings = new List<ColumnMigrationMapping>();

            // Reserve normalized source column names first, then pick non-colliding surrogate key name
            foreach (ColumnSchema col in table.Columns)
            {
                string normCol = DeduplicateIdentifier(NormalizeIdentifier(col.Name, "Col"), usedColumns);
                string targetType = MapModernSqlType(col, out bool typeModernized);
                colMappings.Add(new ColumnMigrationMapping(
                    col.Name,
                    normCol,
                    FormatSourceSqlType(col),
                    targetType,
                    col.IsNullable,
                    !normCol.Equals(col.Name, StringComparison.Ordinal),
                    typeModernized,
                    col.IsIdentity,
                    col.IsComputed));
            }

            string? surrogateCol = null;
            if (needsSurrogate)
            {
                string preferredSurrogate = usedColumns.Contains("SurrogateId") ? $"{targetTable}SurrogateId" : "SurrogateId";
                surrogateCol = DeduplicateIdentifier(preferredSurrogate, usedColumns);
            }

            var colBySource = colMappings.ToDictionary(c => c.SourceColumn, c => c.TargetColumn, StringComparer.OrdinalIgnoreCase);
            List<string> naturalKeyTargets = table.PrimaryKeyColumns
                .Where(colBySource.ContainsKey)
                .Select(pk => colBySource[pk])
                .ToList();

            var mapping = new TableMigrationMapping(
                table.Schema,
                table.Name,
                "dbo",
                targetTable,
                needsSurrogate,
                surrogateCol,
                convertedComposite,
                naturalKeyTargets,
                colMappings);

            tableMappings.Add(mapping);
            tableLookup[table.FullName] = mapping;
        }

        // Topologically sort tables so referenced parents are created/copied before children where acyclic
        List<TableSchema> orderedTables = TopologicalSortTables(baseTables);
        int targetCompat = Math.Max(120, snapshot.CompatibilityLevel);

        string ddl = BuildDdlScript(snapshot.DatabaseName, targetDb, targetCompat, orderedTables, tableLookup, warnings);
        string dataCopy = copyData
            ? BuildDataCopyScript(snapshot.DatabaseName, targetDb, orderedTables, tableLookup)
            : "-- Data copy disabled by user; schema-only modernized staging database.\n";
        string verify = BuildVerificationScript(snapshot.DatabaseName, targetDb, orderedTables, tableLookup);

        // Compute honest projected health score by auditing the modernized schema
        DatabaseSchemaSnapshot projectedSnapshot = BuildProjectedSnapshot(targetDb, targetCompat, orderedTables, tableLookup);
        DatabaseAuditReport projectedAudit = Audit(projectedSnapshot);

        return new DatabasePreMigrationPlan(
            snapshot.DatabaseName,
            targetDb,
            copyData,
            audit.HealthScore,
            projectedAudit.HealthScore,
            tableMappings,
            warnings,
            ddl,
            dataCopy,
            verify);
    }

    public static string SuggestModernizedDatabaseName(string sourceDatabase)
    {
        string clean = NormalizeIdentifier(sourceDatabase, "LegacyDb");
        if (clean.Length > 105) clean = clean[..105];
        return $"{clean}_Modernized";
    }

    public static string NormalizeIdentifier(string raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        string[] parts = SeparatorRegex().Split(raw.Trim());
        var sb = new StringBuilder();
        foreach (string part in parts)
        {
            if (part.Length == 0) continue;
            sb.Append(char.ToUpperInvariant(part[0]));
            if (part.Length > 1) sb.Append(part[1..]);
        }

        if (sb.Length == 0)
        {
            return fallback;
        }

        if (char.IsDigit(sb[0]))
        {
            sb.Insert(0, 'N');
        }

        string candidate = sb.ToString();
        if (ReservedKeywords.Contains(candidate))
        {
            candidate += "Value";
        }

        if (candidate.Length > 110)
        {
            candidate = candidate[..110];
        }

        return candidate;
    }

    public static bool IsCleanIdentifier(string name) =>
        !string.IsNullOrWhiteSpace(name) &&
        CleanIdentifierRegex().IsMatch(name) &&
        !ReservedKeywords.Contains(name);

    public static string QuoteSqlIdentifier(string identifier) =>
        $"[{identifier.Replace("]", "]]", StringComparison.Ordinal)}]";

    private static string BuildDdlScript(
        string sourceDb,
        string targetDb,
        int targetCompat,
        List<TableSchema> orderedTables,
        Dictionary<string, TableMigrationMapping> tableLookup,
        List<string> warnings)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"-- CodeGenNetta Non-Destructive Schema Modernization DDL");
        sb.AppendLine($"-- Source database (read-only, untouched): {QuoteSqlIdentifier(sourceDb)}");
        sb.AppendLine($"-- Target staging database (new):          {QuoteSqlIdentifier(targetDb)}");
        sb.AppendLine($"-- Compatibility level:                    {targetCompat}");
        sb.AppendLine();

        foreach (TableSchema table in orderedTables)
        {
            TableMigrationMapping map = tableLookup[table.FullName];
            sb.AppendLine($"-- Source: {QuoteSqlIdentifier(table.Schema)}.{QuoteSqlIdentifier(table.Name)} -> {QuoteSqlIdentifier(map.TargetSchema)}.{QuoteSqlIdentifier(map.TargetTable)}");
            sb.AppendLine($"CREATE TABLE {QuoteSqlIdentifier(map.TargetSchema)}.{QuoteSqlIdentifier(map.TargetTable)} (");

            var colLines = new List<string>();
            if (map.AddedSurrogateKey && map.SurrogateKeyColumn is not null)
            {
                colLines.Add($"    {QuoteSqlIdentifier(map.SurrogateKeyColumn)} INT IDENTITY(1,1) NOT NULL");
            }

            foreach (ColumnMigrationMapping col in map.Columns)
            {
                // If table gained a surrogate IDENTITY key, avoid a second IDENTITY column (SQL Server permits only 1 per table)
                bool keepIdentity = col.IsIdentity && !map.AddedSurrogateKey;
                string identityClause = keepIdentity ? " IDENTITY(1,1)" : string.Empty;
                bool forceNotNull = !map.AddedSurrogateKey && map.NaturalKeyTargetColumns.Contains(col.TargetColumn, StringComparer.OrdinalIgnoreCase);
                string nullability = (col.IsNullable && !forceNotNull && !keepIdentity) ? "NULL" : "NOT NULL";
                colLines.Add($"    {QuoteSqlIdentifier(col.TargetColumn)} {col.TargetType}{identityClause} {nullability}");
            }

            if (map.AddedSurrogateKey && map.SurrogateKeyColumn is not null)
            {
                colLines.Add($"    CONSTRAINT {QuoteSqlIdentifier($"PK_{map.TargetTable}")} PRIMARY KEY CLUSTERED ({QuoteSqlIdentifier(map.SurrogateKeyColumn)})");
            }
            else if (map.NaturalKeyTargetColumns.Count == 1)
            {
                colLines.Add($"    CONSTRAINT {QuoteSqlIdentifier($"PK_{map.TargetTable}")} PRIMARY KEY CLUSTERED ({QuoteSqlIdentifier(map.NaturalKeyTargetColumns[0])})");
            }

            sb.AppendLine(string.Join(",\n", colLines));
            sb.AppendLine(");");

            if (map.ConvertedCompositeKeyToUnique && map.NaturalKeyTargetColumns.Count > 1)
            {
                string cols = string.Join(", ", map.NaturalKeyTargetColumns.Select(QuoteSqlIdentifier));
                sb.AppendLine($"CREATE UNIQUE NONCLUSTERED INDEX {QuoteSqlIdentifier($"UQ_{map.TargetTable}_NaturalKey")} ON {QuoteSqlIdentifier(map.TargetSchema)}.{QuoteSqlIdentifier(map.TargetTable)} ({cols});");
            }

            sb.AppendLine();
        }

        // Foreign keys emitted after all tables exist; use ON DELETE NO ACTION to prevent cascade cycles
        int fkIndex = 0;
        foreach (TableSchema table in orderedTables)
        {
            TableMigrationMapping childMap = tableLookup[table.FullName];
            var childCols = childMap.Columns.ToDictionary(c => c.SourceColumn, c => c.TargetColumn, StringComparer.OrdinalIgnoreCase);

            foreach (ForeignKeySchema fk in table.ForeignKeys)
            {
                string parentKey = $"{fk.ReferencedSchema}.{fk.ReferencedTable}";
                if (!tableLookup.TryGetValue(parentKey, out TableMigrationMapping? parentMap))
                {
                    warnings.Add($"Skipped FK '{fk.Name}' on '{table.FullName}': referenced table '{parentKey}' is not in the staging table list.");
                    continue;
                }

                if (!childCols.TryGetValue(fk.FromColumn, out string? childTargetCol))
                {
                    continue;
                }

                ColumnMigrationMapping? parentCol = parentMap.Columns.FirstOrDefault(c => c.SourceColumn.Equals(fk.ReferencedColumn, StringComparison.OrdinalIgnoreCase));
                if (parentCol is null)
                {
                    continue;
                }

                // Only emit FK if referenced column is a single-column PK or unique key on target
                bool parentIsSingleNaturalPk = !parentMap.AddedSurrogateKey &&
                    parentMap.NaturalKeyTargetColumns.Count == 1 &&
                    parentMap.NaturalKeyTargetColumns[0].Equals(parentCol.TargetColumn, StringComparison.OrdinalIgnoreCase);

                if (!parentIsSingleNaturalPk)
                {
                    warnings.Add($"FK '{fk.Name}' ({table.FullName}.{fk.FromColumn} -> {parentKey}.{fk.ReferencedColumn}) was omitted in staging because parent '{parentMap.TargetTable}' now uses a surrogate key or composite unique index.");
                    continue;
                }

                string fkName = $"FK_{childMap.TargetTable}_{parentMap.TargetTable}_{++fkIndex}";
                if (fkName.Length > 120) fkName = fkName[..120];
                sb.AppendLine($"ALTER TABLE {QuoteSqlIdentifier(childMap.TargetSchema)}.{QuoteSqlIdentifier(childMap.TargetTable)} ADD CONSTRAINT {QuoteSqlIdentifier(fkName)} FOREIGN KEY ({QuoteSqlIdentifier(childTargetCol)}) REFERENCES {QuoteSqlIdentifier(parentMap.TargetSchema)}.{QuoteSqlIdentifier(parentMap.TargetTable)} ({QuoteSqlIdentifier(parentCol.TargetColumn)}) ON DELETE NO ACTION;");
            }
        }

        return sb.ToString();
    }

    private static string BuildDataCopyScript(
        string sourceDb,
        string targetDb,
        List<TableSchema> orderedTables,
        Dictionary<string, TableMigrationMapping> tableLookup)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"-- CodeGenNetta Safe Data Copy Script ({QuoteSqlIdentifier(sourceDb)} -> {QuoteSqlIdentifier(targetDb)})");
        sb.AppendLine();

        foreach (TableSchema table in orderedTables)
        {
            TableMigrationMapping map = tableLookup[table.FullName];
            List<ColumnMigrationMapping> copyable = map.Columns
                .Where(c => !c.IsComputed && !c.TargetType.Equals("ROWVERSION", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (copyable.Count == 0) continue;

            bool needsIdentityInsert = !map.AddedSurrogateKey && copyable.Any(c => c.IsIdentity);
            string targetFull = $"{QuoteSqlIdentifier(targetDb)}.{QuoteSqlIdentifier(map.TargetSchema)}.{QuoteSqlIdentifier(map.TargetTable)}";
            string sourceFull = $"{QuoteSqlIdentifier(sourceDb)}.{QuoteSqlIdentifier(map.SourceSchema)}.{QuoteSqlIdentifier(map.SourceTable)}";

            sb.AppendLine($"-- Copy {sourceFull} -> {targetFull}");
            if (needsIdentityInsert)
            {
                sb.AppendLine($"SET IDENTITY_INSERT {targetFull} ON;");
            }

            string targetColList = string.Join(", ", copyable.Select(c => QuoteSqlIdentifier(c.TargetColumn)));
            string selectList = string.Join(", ", copyable.Select(BuildSelectExpression));
            sb.AppendLine($"INSERT INTO {targetFull} ({targetColList})");
            sb.AppendLine($"SELECT {selectList}");
            sb.AppendLine($"FROM {sourceFull};");

            if (needsIdentityInsert)
            {
                sb.AppendLine($"SET IDENTITY_INSERT {targetFull} OFF;");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string BuildSelectExpression(ColumnMigrationMapping col)
    {
        string quoted = QuoteSqlIdentifier(col.SourceColumn);
        if (!col.TypeModernized)
        {
            return quoted;
        }

        return $"CAST({quoted} AS {col.TargetType})";
    }

    private static string BuildVerificationScript(
        string sourceDb,
        string targetDb,
        List<TableSchema> orderedTables,
        Dictionary<string, TableMigrationMapping> tableLookup)
    {
        if (orderedTables.Count == 0)
        {
            return "-- No base tables to verify.\n";
        }

        var sb = new StringBuilder();
        sb.AppendLine($"-- Row-count verification ({QuoteSqlIdentifier(sourceDb)} vs {QuoteSqlIdentifier(targetDb)})");
        for (int i = 0; i < orderedTables.Count; i++)
        {
            TableSchema table = orderedTables[i];
            TableMigrationMapping map = tableLookup[table.FullName];
            string src = $"{QuoteSqlIdentifier(sourceDb)}.{QuoteSqlIdentifier(table.Schema)}.{QuoteSqlIdentifier(table.Name)}";
            string dst = $"{QuoteSqlIdentifier(targetDb)}.{QuoteSqlIdentifier(map.TargetSchema)}.{QuoteSqlIdentifier(map.TargetTable)}";
            if (i > 0) sb.AppendLine("UNION ALL");
            sb.AppendLine($"SELECT '{table.FullName.Replace("'", "''")}' AS SourceTable, '{map.TargetTable}' AS TargetTable, (SELECT COUNT(*) FROM {src}) AS SourceRows, (SELECT COUNT(*) FROM {dst}) AS TargetRows");
        }
        sb.AppendLine(";");
        return sb.ToString();
    }

    private static DatabaseSchemaSnapshot BuildProjectedSnapshot(
        string targetDb,
        int targetCompat,
        List<TableSchema> orderedTables,
        Dictionary<string, TableMigrationMapping> tableLookup)
    {
        var projectedTables = new List<TableSchema>();
        foreach (TableSchema table in orderedTables)
        {
            TableMigrationMapping map = tableLookup[table.FullName];
            var cols = new List<ColumnSchema>();
            if (map.AddedSurrogateKey && map.SurrogateKeyColumn is not null)
            {
                cols.Add(new ColumnSchema(map.SurrogateKeyColumn, "int", IsNullable: false, IsIdentity: true));
            }
            foreach (ColumnMigrationMapping col in map.Columns)
            {
                string baseType = col.TargetType.Split('(')[0].ToLowerInvariant();
                cols.Add(new ColumnSchema(col.TargetColumn, baseType, IsNullable: col.IsNullable, IsIdentity: col.IsIdentity && !map.AddedSurrogateKey, IsComputed: col.IsComputed));
            }

            IReadOnlyList<string> pks = map.AddedSurrogateKey && map.SurrogateKeyColumn is not null
                ? [map.SurrogateKeyColumn]
                : map.NaturalKeyTargetColumns;

            // Foreign keys recreated with NO_ACTION
            var fks = table.ForeignKeys
                .Select(fk => fk with { DeleteAction = "NO_ACTION" })
                .ToList();

            projectedTables.Add(new TableSchema(map.TargetSchema, map.TargetTable, false, cols, pks, fks, table.ApproximateRowCount));
        }

        return new DatabaseSchemaSnapshot(targetDb, targetCompat, projectedTables);
    }

    private static List<TableSchema> TopologicalSortTables(List<TableSchema> tables)
    {
        var byKey = tables.ToDictionary(t => t.FullName, StringComparer.OrdinalIgnoreCase);
        var inDegree = tables.ToDictionary(t => t.FullName, _ => 0, StringComparer.OrdinalIgnoreCase);
        var children = tables.ToDictionary(t => t.FullName, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);

        foreach (TableSchema t in tables)
        {
            foreach (ForeignKeySchema fk in t.ForeignKeys)
            {
                string parent = $"{fk.ReferencedSchema}.{fk.ReferencedTable}";
                if (parent.Equals(t.FullName, StringComparison.OrdinalIgnoreCase) || !byKey.ContainsKey(parent))
                {
                    continue;
                }
                children[parent].Add(t.FullName);
                inDegree[t.FullName]++;
            }
        }

        var queue = new Queue<string>(inDegree.Where(kv => kv.Value == 0).Select(kv => kv.Key).OrderBy(k => k, StringComparer.OrdinalIgnoreCase));
        var ordered = new List<TableSchema>(tables.Count);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        while (queue.Count > 0)
        {
            string key = queue.Dequeue();
            if (!visited.Add(key)) continue;
            ordered.Add(byKey[key]);
            foreach (string child in children[key])
            {
                inDegree[child]--;
                if (inDegree[child] == 0)
                {
                    queue.Enqueue(child);
                }
            }
        }

        // Append any tables involved in FK cycles in deterministic order
        foreach (TableSchema t in tables.OrderBy(t => t.FullName, StringComparer.OrdinalIgnoreCase))
        {
            if (visited.Add(t.FullName))
            {
                ordered.Add(t);
            }
        }

        return ordered;
    }

    private static string MapModernSqlType(ColumnSchema col, out bool modernized)
    {
        modernized = false;
        string dt = col.DataType.Trim().ToLowerInvariant();
        switch (dt)
        {
            case "text":
                modernized = true;
                return "VARCHAR(MAX)";
            case "ntext":
                modernized = true;
                return "NVARCHAR(MAX)";
            case "image":
                modernized = true;
                return "VARBINARY(MAX)";
            case "sql_variant":
            case "hierarchyid":
            case "geometry":
            case "geography":
                modernized = true;
                return "NVARCHAR(MAX)";
            case "datetime":
                modernized = true;
                return "DATETIME2(3)";
            case "smalldatetime":
                modernized = true;
                return "DATETIME2(0)";
            case "money":
                modernized = true;
                return "DECIMAL(19,4)";
            case "smallmoney":
                modernized = true;
                return "DECIMAL(10,4)";
            case "timestamp":
                modernized = true;
                return "ROWVERSION";
            case "varchar" or "char" or "varbinary" or "binary":
                return col.MaxLength is null or < 0 ? $"{dt.ToUpperInvariant()}(MAX)" : $"{dt.ToUpperInvariant()}({Math.Max(1, col.MaxLength.Value)})";
            case "nvarchar" or "nchar":
                int nLen = col.MaxLength is null or < 0 ? -1 : (col.MaxLength.Value > 4000 ? col.MaxLength.Value / 2 : col.MaxLength.Value);
                return nLen < 0 ? $"{dt.ToUpperInvariant()}(MAX)" : $"{dt.ToUpperInvariant()}({Math.Max(1, nLen)})";
            case "decimal" or "numeric":
                int p = col.Precision is > 0 ? col.Precision.Value : 18;
                int s = col.Scale is >= 0 ? col.Scale.Value : 2;
                return $"{dt.ToUpperInvariant()}({p},{s})";
            case "datetime2" or "datetimeoffset" or "time":
                return col.Scale is >= 0 and <= 7 ? $"{dt.ToUpperInvariant()}({col.Scale.Value})" : dt.ToUpperInvariant();
            default:
                return dt.ToUpperInvariant();
        }
    }

    private static string FormatSourceSqlType(ColumnSchema col)
    {
        string dt = col.DataType.Trim().ToLowerInvariant();
        if (dt is "varchar" or "nvarchar" or "char" or "nchar" or "varbinary" or "binary")
        {
            string len = col.MaxLength is null or < 0 ? "MAX" : col.MaxLength.Value.ToString();
            return $"{dt}({len})";
        }
        if (dt is "decimal" or "numeric" && col.Precision is > 0)
        {
            return $"{dt}({col.Precision.Value},{col.Scale ?? 0})";
        }
        return dt;
    }

    private static bool LooksLikeMissingForeignKey(string columnName, HashSet<string> tableNames, string selfTableNormalized)
    {
        string norm = NormalizeIdentifier(columnName, string.Empty);
        if (norm.Length <= 2 || !norm.EndsWith("Id", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        string stem = norm[..^2];
        if (stem.Length == 0 || stem.Equals(selfTableNormalized, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return tableNames.Contains(stem) || tableNames.Contains(stem + "s") || tableNames.Contains(stem + "es");
    }

    private static string DeduplicateIdentifier(string candidate, HashSet<string> used)
    {
        if (used.Add(candidate))
        {
            return candidate;
        }

        for (int suffix = 2; suffix < 10_000; suffix++)
        {
            string next = $"{candidate}{suffix}";
            if (used.Add(next))
            {
                return next;
            }
        }

        throw new InvalidOperationException($"Unable to deduplicate identifier '{candidate}'.");
    }
}
