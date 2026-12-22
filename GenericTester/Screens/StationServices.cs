using Contracts;
using GenericTester.Config;
using GenericTester.Testing;
using Instruments.Interfaces;
using Labels;
using SecsGem;

namespace GenericTester.Screens;

/// <summary>What every slot needs to run tests and pass on the results.</summary>
public sealed record StationServices(ISlotRack Rack, IStationConfig Config, IMesGateway Mes, LabelService Labels,
    ReportFiles Reports, GemEquipment Gem, RunTimings Timings);
