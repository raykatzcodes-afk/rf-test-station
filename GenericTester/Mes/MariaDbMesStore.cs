using GenericTester.Testing;
using Contracts;
using MySqlConnector;

namespace GenericTester.Mes;

/// <summary>
/// Test results in MariaDB. Schema changes are numbered SQL files in Mes/Migrations, applied in
/// order at start-up and recorded in schema_migrations so each runs once.
/// </summary>
public class MariaDbMesStore : IMesStore
{
    readonly string connectionString;

    public MariaDbMesStore(string connectionString)
    {
        this.connectionString = connectionString;
    }

    public string Kind => "MariaDB";

    MySqlConnection Open()
    {
        var connection = new MySqlConnection(connectionString);
        connection.Open();
        return connection;
    }

    /// <summary>Waits for the database to accept connections (it may still be starting), then applies new migrations.</summary>
    public void Migrate(string migrationsDirectory, TimeSpan waitForDatabase)
    {
        var giveUpAt = DateTime.UtcNow + waitForDatabase;
        MySqlConnection connection;
        while (true)
        {
            try
            {
                connection = Open();
                break;
            }
            catch (MySqlException) when (DateTime.UtcNow < giveUpAt)
            {
                Thread.Sleep(1000);
            }
        }

        using (connection)
        {
            Execute(connection, null, "CREATE TABLE IF NOT EXISTS schema_migrations (version VARCHAR(64) PRIMARY KEY, applied_at DATETIME NOT NULL)");
            // One station at a time may migrate; others wait here and then find nothing left to do.
            Execute(connection, null, "SELECT GET_LOCK('generictester_migrate', 60)");
            try
            {
                foreach (string file in Directory.GetFiles(migrationsDirectory, "*.sql").OrderBy(f => f, StringComparer.Ordinal))
                {
                    string version = Path.GetFileNameWithoutExtension(file);
                    using var check = new MySqlCommand("SELECT COUNT(*) FROM schema_migrations WHERE version = @version", connection);
                    check.Parameters.AddWithValue("@version", version);
                    if (Convert.ToInt64(check.ExecuteScalar()) > 0) continue;

                    // MariaDB commits each CREATE on its own, so a migration can't be rolled back as a whole;
                    // keep each file small and safe to finish by hand.
                    Execute(connection, null, File.ReadAllText(file));
                    Execute(connection, null, "INSERT INTO schema_migrations (version, applied_at) VALUES (@version, UTC_TIMESTAMP())", ("@version", version));
                }
            }
            finally
            {
                Execute(connection, null, "SELECT RELEASE_LOCK('generictester_migrate')");
            }

            foreach (var fault in FaultCatalog.Descriptions)
                Execute(connection, null,
                    "INSERT INTO fault_description (failure_code, description) VALUES (@code, @text) " +
                    "ON DUPLICATE KEY UPDATE description = VALUES(description)",
                    ("@code", fault.Key), ("@text", fault.Value));
        }
    }

    static void Execute(MySqlConnection connection, MySqlTransaction? transaction, string sql, params (string Name, object? Value)[] parameters)
    {
        using var command = new MySqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }

    public bool AddRun(RunReport r)
    {
        using var connection = Open();
        using var command = new MySqlCommand(
            "INSERT IGNORE INTO test_results (station_id, slot, stage, serial_number, work_order, product_code, operator, firmware_version, " +
            "passed, failure_code, cycle_time_ms, tested_at, center_frequency_mhz, insertion_loss_db, bandwidth_mhz) " +
            "VALUES (@station, @slot, @stage, @serial, @workOrder, @product, @operator, @firmware, " +
            "@passed, @failure, @cycle, @testedAt, @center, @loss, @bandwidth)", connection);
        command.Parameters.AddWithValue("@station", r.StationId);
        command.Parameters.AddWithValue("@slot", r.Slot);
        command.Parameters.AddWithValue("@stage", r.Stage);
        command.Parameters.AddWithValue("@serial", r.SerialNumber);
        command.Parameters.AddWithValue("@workOrder", r.WorkOrder);
        command.Parameters.AddWithValue("@product", r.ProductCode);
        command.Parameters.AddWithValue("@operator", r.Operator);
        command.Parameters.AddWithValue("@firmware", r.FirmwareVersion);
        command.Parameters.AddWithValue("@passed", r.Passed);
        command.Parameters.AddWithValue("@failure", r.FailureCode);
        command.Parameters.AddWithValue("@cycle", r.CycleTimeMs);
        command.Parameters.AddWithValue("@testedAt", r.TestedAtUtc);
        command.Parameters.AddWithValue("@center", (object?)r.CenterFrequencyMHz ?? DBNull.Value);
        command.Parameters.AddWithValue("@loss", (object?)r.InsertionLossDb ?? DBNull.Value);
        command.Parameters.AddWithValue("@bandwidth", (object?)r.BandwidthMHz ?? DBNull.Value);
        return command.ExecuteNonQuery() == 1;
    }

    public string NextSerialNumber(string productCode)
    {
        // LAST_INSERT_ID(expr) remembers the new value for this connection, so the increment and the
        // read are one atomic statement: two stations can never be given the same number.
        using var connection = Open();
        Execute(connection, null,
            "INSERT INTO serial_counter (product_code, last_number) VALUES (@product, LAST_INSERT_ID(1)) " +
            "ON DUPLICATE KEY UPDATE last_number = LAST_INSERT_ID(last_number + 1)",
            ("@product", productCode));
        using var read = new MySqlCommand("SELECT LAST_INSERT_ID()", connection);
        return SerialNumbers.Format(Convert.ToInt64(read.ExecuteScalar()));
    }

    public IReadOnlyList<YieldRow> GetYield()
    {
        var rows = new List<YieldRow>();
        using var connection = Open();
        using var command = new MySqlCommand(
            "SELECT station_id, stage, day, tested, passed, yield_pct, avg_cycle_s FROM v_station_yield ORDER BY day DESC, stage LIMIT 60", connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add(new YieldRow(reader.GetString(0), reader.GetString(1), reader.GetDateTime(2), Convert.ToInt32(reader.GetValue(3)),
                Convert.ToInt32(reader.GetValue(4)), Convert.ToDouble(reader.GetValue(5)), Convert.ToDouble(reader.GetValue(6))));
        return rows;
    }

    public IReadOnlyList<ParetoRow> GetPareto()
    {
        var rows = new List<ParetoRow>();
        using var connection = Open();
        using var command = new MySqlCommand(
            "SELECT stage, failure_code, description, fails FROM v_defect_pareto ORDER BY fails DESC, failure_code LIMIT 20", connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add(new ParetoRow(reader.GetString(0), reader.GetString(1), reader.GetString(2), Convert.ToInt32(reader.GetValue(3))));
        return rows;
    }

    public IReadOnlyList<RunReport> GetRecent(int count)
    {
        var rows = new List<RunReport>();
        using var connection = Open();
        using var command = new MySqlCommand(
            "SELECT station_id, slot, stage, serial_number, work_order, product_code, operator, firmware_version, passed, failure_code, " +
            "cycle_time_ms, tested_at, center_frequency_mhz, insertion_loss_db, bandwidth_mhz " +
            "FROM test_results ORDER BY tested_at DESC LIMIT @count", connection);
        command.Parameters.AddWithValue("@count", count);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add(new RunReport
            {
                StationId = reader.GetString(0),
                Slot = reader.GetInt32(1),
                Stage = reader.GetString(2),
                SerialNumber = reader.GetString(3),
                WorkOrder = reader.GetString(4),
                ProductCode = reader.GetString(5),
                Operator = reader.GetString(6),
                FirmwareVersion = reader.GetString(7),
                Passed = reader.GetBoolean(8),
                FailureCode = reader.GetString(9),
                CycleTimeMs = reader.GetInt32(10),
                TestedAtUtc = DateTime.SpecifyKind(reader.GetDateTime(11), DateTimeKind.Utc),
                CenterFrequencyMHz = reader.IsDBNull(12) ? null : reader.GetDouble(12),
                InsertionLossDb = reader.IsDBNull(13) ? null : reader.GetDouble(13),
                BandwidthMHz = reader.IsDBNull(14) ? null : reader.GetDouble(14),
            });
        return rows;
    }
}
