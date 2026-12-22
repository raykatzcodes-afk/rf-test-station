using System.Text.Json;
using Instruments;
using Labels;
using Microsoft.Data.Sqlite;

namespace GenericTester.Config;

/// <summary>
/// Station setup in a SQLite file. Nothing is cached: a change on the Setup page counts from the next
/// run. Each call uses its own pooled connection, so slots can read at the same time.
/// </summary>
public sealed class SqliteStationConfig : IStationConfig
{
    static readonly JsonSerializerOptions Indented = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    readonly string source;

    public SqliteStationConfig(StationSettings settings)
    {
        Directory.CreateDirectory(settings.DataDirectory);
        source = new SqliteConnectionStringBuilder { DataSource = Path.Combine(settings.DataDirectory, "station.db"), ForeignKeys = true }.ToString();

        Write(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Config", "schema.sql")));
        for (int number = 1; number <= settings.SlotCount; number++)
        {
            bool isNew = Write("INSERT OR IGNORE INTO slot (number) VALUES ($number)", ("$number", number)) > 0;
            // Only for a brand-new station: afterwards the Setup page decides, and a restart must not undo it.
            if (isNew && number == 1 && !string.IsNullOrWhiteSpace(settings.Slot1PicoAddress))
                Save(1, new InstrumentConfig(InstrumentDevices.FixtureIo, InstrumentDrivers.PicoW, settings.Slot1PicoAddress.Trim()));
        }
    }

    public StationIdentity Identity =>
        Read("SELECT id, line, description FROM station LIMIT 1", r => new StationIdentity(r.GetString(0), r.GetString(1), r.GetString(2))).Single();

    public IReadOnlyList<Product> Products =>
        Read("SELECT name, code, description, center_mhz, center_tolerance, min_bandwidth_mhz, max_loss_db FROM product ORDER BY name",
            r => new Product(r.GetString(0), r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6)));

    public IReadOnlyList<SlotConfig> Slots =>
        Read("SELECT number, enabled, printer, offset_x_mm, offset_y_mm FROM slot ORDER BY number",
            r => new SlotConfig(r.GetInt32(0), r.GetBoolean(1), new PrinterChoice(r.GetString(2), r.GetDouble(3), r.GetDouble(4))));

    public UnitLimits Limits =>
        Read("""
            SELECT released_firmware, flash_timeout_ms, boot_wait_ms, min_current_ma, max_current_ma, min_temperature_c, max_temperature_c
            FROM unit_limits
            """,
            r => new UnitLimits(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetDouble(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6))).Single();

    public IReadOnlyList<InstrumentConfig> RealInstruments(int slot) =>
        Read("SELECT device, driver, address FROM slot_instrument WHERE slot = $slot ORDER BY device",
            r => new InstrumentConfig(r.GetString(0), r.GetString(1), r.GetString(2)), ("$slot", slot));

    public void Save(UnitLimits limits)
    {
        if (limits.Problem is { } problem) throw new ArgumentException(problem, nameof(limits));
        Write("""
            UPDATE unit_limits SET
                released_firmware = $firmware, flash_timeout_ms = $flash, boot_wait_ms = $boot,
                min_current_ma = $minCurrent, max_current_ma = $maxCurrent,
                min_temperature_c = $minTemperature, max_temperature_c = $maxTemperature
            """,
            ("$firmware", limits.ReleasedFirmware.Trim()), ("$flash", limits.FlashTimeoutMs), ("$boot", limits.BootWaitMs),
            ("$minCurrent", limits.MinCurrentMa), ("$maxCurrent", limits.MaxCurrentMa),
            ("$minTemperature", limits.MinTemperatureC), ("$maxTemperature", limits.MaxTemperatureC));
    }

    public void Save(SlotConfig slot) =>
        Write("UPDATE slot SET enabled = $enabled, printer = $printer, offset_x_mm = $x, offset_y_mm = $y WHERE number = $number",
            ("$number", slot.Number), ("$enabled", slot.Enabled), ("$printer", slot.Printer.Printer),
            ("$x", slot.Printer.OffsetXMm), ("$y", slot.Printer.OffsetYMm));

    public void Save(int slot, InstrumentConfig instrument)
    {
        if (instrument.Driver == InstrumentDrivers.Simulated)
            Write("DELETE FROM slot_instrument WHERE slot = $slot AND device = $device", ("$slot", slot), ("$device", instrument.Device));
        else
            Write("INSERT OR REPLACE INTO slot_instrument (slot, device, driver, address) VALUES ($slot, $device, $driver, $address)",
                ("$slot", slot), ("$device", instrument.Device), ("$driver", instrument.Driver), ("$address", instrument.Address));
    }

    public string ToJson() => JsonSerializer.Serialize(new
    {
        Station = Identity,
        Limits,
        Products,
        Slots = Slots.Select(s => new { s.Number, s.Enabled, s.Printer, Instruments = RealInstruments(s.Number) }),
    }, Indented);

    SqliteCommand Command(SqliteConnection connection, string sql, (string Name, object Value)[] values)
    {
        connection.Open();
        var command = connection.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return command;
    }

    int Write(string sql, params (string Name, object Value)[] values)
    {
        using var connection = new SqliteConnection(source);
        using var command = Command(connection, sql, values);
        return command.ExecuteNonQuery();
    }

    List<T> Read<T>(string sql, Func<SqliteDataReader, T> row, params (string Name, object Value)[] values)
    {
        using var connection = new SqliteConnection(source);
        using var command = Command(connection, sql, values);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(row(reader));
        return rows;
    }
}
