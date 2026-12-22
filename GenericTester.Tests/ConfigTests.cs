using System.Text.Json;
using GenericTester.Config;
using GenericTester.Testing;
using Instruments;
using Labels;

namespace GenericTester.Tests;

public sealed class ConfigTests : IDisposable
{
    readonly TestStation station = new(slots: 2);
    IStationConfig Config => station.Config;

    public void Dispose() => station.Dispose();

    SqliteStationConfig Restarted(int slots = 2, string pico = "") =>
        new(new StationSettings { DataDirectory = station.Folder, SlotCount = slots, Slot1PicoAddress = pico });

    [Fact]
    public void A_new_station_is_ready_to_test()
    {
        Assert.Equal(["FEM-5G2", "FEM-6G5"], Config.Products.Select(p => p.Name));
        Assert.Null(Config.Limits.Problem);
        Assert.All(Config.Slots, s => Assert.Equal((true, PrinterChoice.FileOnly), (s.Enabled, s.Printer)));
        Assert.Empty(Config.RealInstruments(1));
    }

    [Fact]
    public void Changes_survive_a_restart()
    {
        var supply = new InstrumentConfig(InstrumentDevices.PowerSupply, InstrumentDrivers.Ppk2, "COM3");
        var slot2 = new SlotConfig(2, false, new PrinterChoice("Label Printer", 1.5, -0.5));
        Config.Save(2, supply);
        Config.Save(slot2);
        Config.Save(Config.Limits with { MaxCurrentMa = 150 });

        var after = Restarted();
        Assert.Equal(supply, Assert.Single(after.RealInstruments(2)));
        Assert.Empty(after.RealInstruments(1));
        Assert.Equal(slot2, after.Slots[1]);
        Assert.Equal(150, after.Limits.MaxCurrentMa);
    }

    [Fact]
    public void Going_back_to_simulated_forgets_the_real_instrument()
    {
        Config.Save(1, new InstrumentConfig(InstrumentDevices.PowerSupply, InstrumentDrivers.Ppk2, "COM3"));
        Config.Save(1, new InstrumentConfig(InstrumentDevices.PowerSupply, InstrumentDrivers.Simulated, ""));
        Assert.Empty(Config.RealInstruments(1));
    }

    [Fact]
    public void The_pico_setting_only_applies_to_a_new_slot()
    {
        Assert.Empty(Restarted(pico: "pico:5555").RealInstruments(1));   // slot 1 already existed

        using var fresh = new TestStation();
        Directory.CreateDirectory(Path.Combine(fresh.Folder, "new"));
        var config = new SqliteStationConfig(new StationSettings { DataDirectory = Path.Combine(fresh.Folder, "new"), SlotCount = 2, Slot1PicoAddress = " pico:5555 " });
        Assert.Equal("pico:5555", Assert.Single(config.RealInstruments(1)).Address);
        Assert.Empty(config.RealInstruments(2));
    }

    [Fact]
    public void Limits_that_contradict_themselves_are_refused()
    {
        var before = Config.Limits;
        Assert.Throws<ArgumentException>(() => Config.Save(before with { MinCurrentMa = 300 }));
        Assert.Throws<ArgumentException>(() => Config.Save(before with { ReleasedFirmware = " " }));
        Assert.Equal(before, Config.Limits);
    }

    [Fact]
    public void Saved_text_is_data_not_SQL()
    {
        const string nasty = "x'; DROP TABLE slot; --";
        Config.Save(new SlotConfig(1, true, new PrinterChoice(nasty, 0, 0)));
        Assert.Equal(nasty, Config.Slots[0].Printer.Printer);
        Assert.Equal(2, Config.Slots.Count);
    }

    [Fact]
    public void The_JSON_copy_holds_the_whole_setup()
    {
        Config.Save(1, new InstrumentConfig(InstrumentDevices.FixtureIo, InstrumentDrivers.PicoW, "COM4"));
        using var copy = JsonDocument.Parse(Config.ToJson());
        Assert.Equal(2, copy.RootElement.GetProperty("products").GetArrayLength());
        Assert.Equal("COM4", copy.RootElement.GetProperty("slots")[0].GetProperty("instruments")[0].GetProperty("address").GetString());
    }

    [Fact]
    public void Every_failure_code_has_its_own_text()
    {
        var codes = typeof(FailureCodes).GetFields().Select(f => (string)f.GetRawConstantValue()!).ToList();
        Assert.Equal(codes.Count, codes.Select(FaultCatalog.Describe).Distinct().Count());
        Assert.DoesNotContain(FaultCatalog.Describe("no such code"), codes.Select(FaultCatalog.Describe));
    }
}
