using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using RAG.Models;
using RAG.Models.Mongo;

namespace RAG.Services;

public class SqlSchemaIngestionService : ISqlSchemaIngestionService
{
    private static readonly HashSet<string> SensitiveColumnNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "PasswordHash",
        "PasswordSalt"
    };

    private readonly IConfiguration _configuration;
    private readonly IOptions<RagOptions> _options;
    private readonly IConversationRepository _conversations;
    private readonly IChunkIndexService _chunkIndex;
    private readonly ILogger<SqlSchemaIngestionService> _logger;

    public SqlSchemaIngestionService(
        IConfiguration configuration,
        IOptions<RagOptions> options,
        IConversationRepository conversations,
        IChunkIndexService chunkIndex,
        ILogger<SqlSchemaIngestionService> logger)
    {
        _configuration = configuration;
        _options = options;
        _conversations = conversations;
        _chunkIndex = chunkIndex;
        _logger = logger;
    }

    public async Task<string> IngestSchemaAsync(CancellationToken cancellationToken = default)
    {
        var connStr = _configuration.GetConnectionString("EducationalSql");
        if (string.IsNullOrWhiteSpace(connStr))
            throw new InvalidOperationException(
                "SQL Server connection string is not configured. Set ConnectionStrings:EducationalSql in appsettings.Secrets.json (read-only login recommended).");

        var opt = _options.Value;
        var maxTables = Math.Max(1, opt.SqlSchemaMaxTables);

        await using var connection = new SqlConnection(connStr);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

        var builder = new SqlConnectionStringBuilder(connStr);
        var catalog = string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "database" : builder.InitialCatalog;
        var displayTitle = $"Educational DB — {catalog}";

        var tables = await LoadTablesAsync(connection, maxTables, cancellationToken).ConfigureAwait(false);
        if (tables.Count == 0)
            throw new InvalidOperationException("No user tables were found in INFORMATION_SCHEMA.TABLES (BASE TABLE).");

        var sb = new StringBuilder();
        sb.AppendLine("# SQL Server schema (educational database)");
        sb.AppendLine();
        sb.AppendLine($"Catalog: **{catalog}**");
        sb.AppendLine();
        sb.AppendLine("The following sections describe tables, columns, primary keys, foreign keys, and **sampled row data** (truncated; not the full database). Use this for questions about structure, relationships, and specific records visible in the samples.");
        sb.AppendLine();

        foreach (var (schema, table) in tables)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sb.AppendLine($"## [{schema}].[{table}]");
            sb.AppendLine();
            await AppendColumnsAsync(connection, schema, table, sb, cancellationToken).ConfigureAwait(false);
            await AppendPrimaryKeyAsync(connection, schema, table, sb, cancellationToken).ConfigureAwait(false);
            await AppendForeignKeysAsync(connection, schema, table, sb, cancellationToken).ConfigureAwait(false);
            if (opt.SqlDataIncludeRowSamples)
                await AppendRowSamplesAsync(connection, schema, table, opt, sb, cancellationToken).ConfigureAwait(false);
            sb.AppendLine();
        }

        var schemaText = sb.ToString();
        if (string.IsNullOrWhiteSpace(schemaText))
            throw new InvalidOperationException("Schema text was empty after introspection.");

        var chunkTexts = RagTextChunking.ChunkPlainText(schemaText, opt);
        if (chunkTexts.Count == 0)
            throw new InvalidOperationException("Chunking produced no segments from schema text.");

        var now = DateTime.UtcNow;
        var conversation = new ConversationEntity
        {
            SourceKind = ConversationSourceKind.SqlDatabase,
            SourceFileName = displayTitle,
            SqlCatalogName = catalog,
            CreatedAt = now,
            LastActivityAt = now
        };

        await _conversations.InsertAsync(conversation, cancellationToken).ConfigureAwait(false);

        _logger.LogInformation(
            "Indexed SQL schema/data for catalog {Catalog} into conversation {Id} ({ChunkCount} chunks, {TableCount} tables, row samples: {RowSamples}).",
            catalog,
            conversation.Id,
            chunkTexts.Count,
            tables.Count,
            opt.SqlDataIncludeRowSamples);

        await _chunkIndex.IndexChunksAsync(conversation.Id, chunkTexts, displayTitle, cancellationToken).ConfigureAwait(false);

        return conversation.Id;
    }

    private static async Task<List<(string Schema, string Table)>> LoadTablesAsync(
        SqlConnection connection,
        int maxTables,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT TABLE_SCHEMA, TABLE_NAME
            FROM INFORMATION_SCHEMA.TABLES
            WHERE TABLE_TYPE = 'BASE TABLE'
            ORDER BY TABLE_SCHEMA, TABLE_NAME
            """;

        var list = new List<(string, string)>();
        await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            if (list.Count >= maxTables)
                break;
            var schema = reader.GetString(0);
            var table = reader.GetString(1);
            list.Add((schema, table));
        }

        return list;
    }

    private static async Task AppendColumnsAsync(
        SqlConnection connection,
        string schema,
        string table,
        StringBuilder sb,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT COLUMN_NAME, DATA_TYPE, CHARACTER_MAXIMUM_LENGTH, NUMERIC_PRECISION, NUMERIC_SCALE, IS_NULLABLE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION
            """;

        await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        cmd.Parameters.AddWithValue("@schema", schema);
        cmd.Parameters.AddWithValue("@table", table);

        sb.AppendLine("| Column | Type | Nullable |");
        sb.AppendLine("| --- | --- | --- |");

        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var col = reader.GetString(0);
            var dataType = reader.GetString(1);
            var charLen = reader.IsDBNull(2) ? (int?)null : Convert.ToInt32(reader.GetValue(2), System.Globalization.CultureInfo.InvariantCulture);
            int? numPrec = reader.IsDBNull(3) ? null : Convert.ToInt32(reader.GetValue(3), System.Globalization.CultureInfo.InvariantCulture);
            int? numScale = reader.IsDBNull(4) ? null : Convert.ToInt32(reader.GetValue(4), System.Globalization.CultureInfo.InvariantCulture);
            var nullable = reader.GetString(5);

            var typeDisplay = FormatDataType(dataType, charLen, numPrec, numScale);
            sb.AppendLine($"| {col} | {typeDisplay} | {nullable} |");
        }

        sb.AppendLine();
    }

    private static string FormatDataType(string dataType, int? charLen, int? numPrec, int? numScale)
    {
        return dataType.ToUpperInvariant() switch
        {
            "NVARCHAR" or "VARCHAR" or "NCHAR" or "CHAR" when charLen.HasValue && charLen >= 0
                => $"{dataType}({(charLen == -1 ? "max" : charLen.ToString())})",
            "DECIMAL" or "NUMERIC" when numPrec.HasValue && numScale.HasValue
                => $"{dataType}({numPrec},{numScale})",
            _ => dataType
        };
    }

    private static async Task AppendPrimaryKeyAsync(
        SqlConnection connection,
        string schema,
        string table,
        StringBuilder sb,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT kcu.COLUMN_NAME
            FROM INFORMATION_SCHEMA.TABLE_CONSTRAINTS AS tc
            INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS kcu
                ON tc.CONSTRAINT_SCHEMA = kcu.CONSTRAINT_SCHEMA
                AND tc.CONSTRAINT_NAME = kcu.CONSTRAINT_NAME
            WHERE tc.TABLE_SCHEMA = @schema AND tc.TABLE_NAME = @table AND tc.CONSTRAINT_TYPE = 'PRIMARY KEY'
            ORDER BY kcu.ORDINAL_POSITION
            """;

        await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        cmd.Parameters.AddWithValue("@schema", schema);
        cmd.Parameters.AddWithValue("@table", table);

        var cols = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            cols.Add(reader.GetString(0));

        if (cols.Count > 0)
            sb.AppendLine($"**Primary key:** {string.Join(", ", cols)}");
        else
            sb.AppendLine("**Primary key:** (none detected)");

        sb.AppendLine();
    }

    private static async Task AppendForeignKeysAsync(
        SqlConnection connection,
        string schema,
        string table,
        StringBuilder sb,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT
                fk.COLUMN_NAME,
                pk.TABLE_SCHEMA AS REF_SCHEMA,
                pk.TABLE_NAME AS REF_TABLE,
                pk.COLUMN_NAME AS REF_COLUMN
            FROM INFORMATION_SCHEMA.REFERENTIAL_CONSTRAINTS AS rc
            INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS fk
                ON fk.CONSTRAINT_SCHEMA = rc.CONSTRAINT_SCHEMA
                AND fk.CONSTRAINT_NAME = rc.CONSTRAINT_NAME
            INNER JOIN INFORMATION_SCHEMA.KEY_COLUMN_USAGE AS pk
                ON pk.CONSTRAINT_SCHEMA = rc.UNIQUE_CONSTRAINT_SCHEMA
                AND pk.CONSTRAINT_NAME = rc.UNIQUE_CONSTRAINT_NAME
                AND fk.ORDINAL_POSITION = pk.ORDINAL_POSITION
            WHERE fk.TABLE_SCHEMA = @schema AND fk.TABLE_NAME = @table
            ORDER BY fk.COLUMN_NAME
            """;

        await using var cmd = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        cmd.Parameters.AddWithValue("@schema", schema);
        cmd.Parameters.AddWithValue("@table", table);

        var lines = new List<string>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var col = reader.GetString(0);
            var refSchema = reader.GetString(1);
            var refTable = reader.GetString(2);
            var refCol = reader.GetString(3);
            lines.Add($"- `{col}` → [{refSchema}].[{refTable}].`{refCol}`");
        }

        if (lines.Count > 0)
        {
            sb.AppendLine("**Foreign keys:**");
            foreach (var line in lines)
                sb.AppendLine(line);
        }
        else
            sb.AppendLine("**Foreign keys:** (none detected)");

        sb.AppendLine();
    }

    private static bool IsDataSampleExcludedTable(string tableName, RagOptions opt)
    {
        foreach (var ex in opt.SqlDataExcludedTables ?? [])
        {
            if (string.IsNullOrWhiteSpace(ex))
                continue;
            if (string.Equals(ex.Trim(), tableName, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    private static bool ExcludeColumnFromDataSamples(string columnName, string dataType)
    {
        if (SensitiveColumnNames.Contains(columnName))
            return true;

        var u = dataType.ToUpperInvariant();
        return u is "VARBINARY" or "BINARY" or "IMAGE" or "GEOGRAPHY" or "GEOMETRY"
            or "ROWVERSION" or "TIMESTAMP" or "HIERARCHYID" or "SQL_VARIANT";
    }

    private static string QuoteSqlIdentifier(string name) =>
        "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private async Task AppendRowSamplesAsync(
        SqlConnection connection,
        string schema,
        string table,
        RagOptions opt,
        StringBuilder sb,
        CancellationToken cancellationToken)
    {
        if (IsDataSampleExcludedTable(table, opt))
        {
            sb.AppendLine("**Sample rows:** (skipped — table is in SqlDataExcludedTables)");
            sb.AppendLine();
            return;
        }

        var maxRows = Math.Clamp(opt.SqlDataMaxRowsPerTable, 1, 10_000);
        var maxCell = Math.Clamp(opt.SqlDataMaxCellChars, 32, 8000);

        const string colSql = """
            SELECT COLUMN_NAME, DATA_TYPE
            FROM INFORMATION_SCHEMA.COLUMNS
            WHERE TABLE_SCHEMA = @schema AND TABLE_NAME = @table
            ORDER BY ORDINAL_POSITION
            """;

        var eligibleCols = new List<string>();
        await using (var cmd = new SqlCommand(colSql, connection) { CommandTimeout = 120 })
        {
            cmd.Parameters.AddWithValue("@schema", schema);
            cmd.Parameters.AddWithValue("@table", table);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                var colName = reader.GetString(0);
                var dataType = reader.GetString(1);
                if (!ExcludeColumnFromDataSamples(colName, dataType))
                    eligibleCols.Add(colName);
            }
        }

        if (eligibleCols.Count == 0)
        {
            sb.AppendLine("**Sample rows:** (no columns eligible after excluding secrets/binary types)");
            sb.AppendLine();
            return;
        }

        var selectList = string.Join(", ", eligibleCols.Select(QuoteSqlIdentifier));
        var from = $"{QuoteSqlIdentifier(schema)}.{QuoteSqlIdentifier(table)}";
        var dataQuery = $"SELECT TOP (@top) {selectList} FROM {from}";

        sb.AppendLine($"**Sample rows** (up to {maxRows} rows; cells truncated to ~{maxCell} chars):");
        sb.AppendLine();

        try
        {
            await using var cmd = new SqlCommand(dataQuery, connection) { CommandTimeout = 300 };
            cmd.Parameters.Add("@top", System.Data.SqlDbType.Int).Value = maxRows;
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
            var rowCount = 0;
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            {
                rowCount++;
                var parts = new List<string>(eligibleCols.Count);
                for (var i = 0; i < eligibleCols.Count; i++)
                {
                    var raw = reader.IsDBNull(i) ? null : reader.GetValue(i);
                    parts.Add($"`{eligibleCols[i]}`={FormatCellValue(raw, maxCell)}");
                }

                sb.AppendLine("- " + string.Join(", ", parts));
            }

            if (rowCount == 0)
                sb.AppendLine("_No rows returned._");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not read sample rows for [{Schema}].[{Table}].", schema, table);
            sb.AppendLine($"_Could not read rows: {ex.Message}_");
        }

        sb.AppendLine();
    }

    private static string FormatCellValue(object? value, int maxCell)
    {
        if (value is null or DBNull)
            return "NULL";

        string s;
        switch (value)
        {
            case bool b:
                s = b ? "true" : "false";
                break;
            case DateTime dt:
                s = dt.ToString("O", CultureInfo.InvariantCulture);
                break;
            case DateTimeOffset dto:
                s = dto.ToString("O", CultureInfo.InvariantCulture);
                break;
            case byte or short or int or long or decimal or double or float:
                s = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
                break;
            case Guid g:
                s = g.ToString("D", CultureInfo.InvariantCulture);
                break;
            default:
                s = value.ToString() ?? "";
                break;
        }

        s = s.ReplaceLineEndings(" ").Trim();
        if (s.Length > maxCell)
            s = s[..maxCell] + "…";
        return s;
    }
}
