# GenericTester

A production test station for a made-up RF front-end module, in C#. It tests units in two slots, keeps
results in MariaDB and reports to a factory host over SECS/GEM. The unit and all the instruments can be
simulated, so the whole line runs on a laptop. A slot can also use a real Nordic PPK2 as its power supply.

![Station page: one unit passed, one failed on filter loss](docs/station.png)

## Why this exists, and who wrote what

I'm a test software engineer, and I built this to get hands-on with parts of factory software I hadn't
used before, mainly **SECS/GEM** and **MariaDB**.

**The first version was written with an AI assistant (Claude Code).** I chose what to build and directed
the work; the assistant wrote most of the code, including the SECS/GEM and MariaDB parts. The commits say
so too. I'm now working through it by hand: learning the structure, then writing the parts I most want to
know well myself.

| Part | Status |
|---|---|
| SECS-II encoder and decoder (`SecsGem/SecsItem.cs`) | Rewritten by hand |
| Packet checksum, CRC-16 (`Contracts/Packet.cs`) | Rewritten by hand |
| HSMS frame reader (`SecsGem/HsmsMessage.cs`) | Rewritten by hand |
| Slot state machine (`SecsGem/SlotStateMachine.cs`) | New, written by hand |
| MariaDB: next schema changes, queries and reports | Next, by hand |
| Everything else | AI-assisted first version |

"By hand" means I typed the code with Claude coaching me: explaining ideas, showing syntax and checking my
work. Claude wrote the tests, the decoder's three checks for damaged messages, and the lines that connect
the state machine to `SlotState.cs`. In the parts I rewrote, the earlier version stays as comments so you
can compare. This table changes as I do more.

Each part is tested in `GenericTester.Tests/`: the encoder and decoder in `SecsGemTests.cs`, the checksum in
`PacketTests.cs`, the frame reader in `FrameReaderTests.cs`, and the state machine in `SlotStateMachineTests.cs`.
Running them after each step showed what was still wrong. Run them all with `dotnet test`.

The product, its limits, the serial protocol and all the data are invented for this project. Slots, test
sequences and an MES are common to most manufacturing test systems, including ones I've worked on.

## What I learned writing these parts by hand

- **Encoder and decoder:** The bytes made sense once I saw them in binary and hex side by side. A list can
  hold more lists, so the method calls itself.
- **CRC checksum:** Order matters. You have to check the top bit *before* you shift, because the shift throws
  it away. Testing against a published value (`29B1`) showed me when I was wrong.
- **Frame reader:** One read from the network doesn't always give you the whole message. Read the length
  first, then keep reading until it's all there.
- **State machine:** The state and the event decide the next move together. I started with `if` statements,
  then switched to a table: seven allowed moves, and anything else is refused.
- **Logging:** I first logged each state as I left it, then realized the last one would never be recorded.
  Now I log the state I just moved into.

## What it does

Log in with any ID, choose a stage and product, and press Start on a slot. The slot runs the stage's plan
and stops at the first bad step:

- **PCBA** (bare board): instruments answer, supply current, 1.8 V and 3.3 V rails, firmware update, serial
  number from the MES, secret key, temperature sensor.
- **EOL** (finished unit): serial number, firmware version, a network analyzer sweep of the RF filter
  (loss, centre, bandwidth), then the configuration is locked.

Then it powers the unit down, sends the result to the MES over REST, reports the event to the factory host
(S6F11), saves a text report, and makes a label for a unit that passed EOL. You can give the simulated
unit a fault to see each failure.

The **Yield** page shows yield, a defect Pareto and recent results from the MES. **Setup** changes limits,
instruments and printers. **Bench** drives a slot's instruments by hand.

![Yield page](docs/yield.png)

## Run it

With Docker, which starts the station, MariaDB and an emulated Raspberry Pi Pico W:

```
docker compose up --build
```

Open http://localhost:8080.

With only the .NET 10 SDK, keeping results in memory instead of MariaDB:

```
dotnet run --project GenericTester
```

Open http://localhost:5080.

Run the tests:

```
dotnet test
```

Run a slot without the screen, as the CI smoke test does:

```
curl -X POST "http://localhost:8080/api/station/slots/1/run?stage=EOL&fault=FilterDetuned"
```

## Where to look

| If you're interested in | Start with |
|---|---|
| How a test runs | `GenericTester/Testing/TestPlans.cs`, then `TestRunner.cs` |
| SECS/GEM | `SecsGem/`: message items (SEMI E5), HSMS framing (E37), the station's side and a small host |
| MariaDB | `GenericTester/Mes/MariaDbMesStore.cs` and `Mes/Migrations/` |
| Real instruments | `Instruments/Drivers/`: PPK2 and Pico W |
| Talking to the unit | `GenericTester/Testing/UnitPort.cs`, `Contracts/Packet.cs` |
| Tests | `GenericTester.Tests/PlanTests.cs` |

```
Contracts/            Shared types: packets, opcodes, the run report, the MES interface
Instruments/          Instrument interfaces, real drivers, simulated unit and instruments
SecsGem/              SECS-II, HSMS, station and host
MesClient/            The MES over REST
Labels/               Label design (JSON) to SVG and Windows printers
GenericTester/        The app
  Testing/            Plans, runner, unit port, failure codes
  Config/             The station's own setup, in SQLite
  Screens/            Blazor pages and the state behind them
  Mes/                A stand-in MES: REST endpoints, MariaDB and in-memory stores
GenericTester.Tests/  xUnit tests
pico/                 Pico W firmware (MicroPython), an emulator and their tests
```

## How a run works

A plan is a list of named steps. Each step is an async function that gets a `RunContext` (instruments,
limits, MES, readings so far) and returns a `StepResult`: ok, skipped, logged only, or bad with a failure
code. `TestRunner` goes through the list, and always powers the nest down at the end, whether the run
passed, failed, was cancelled or threw.

`SlotState` starts the runner, shows progress, and passes the result on. Each slot has its own instruments,
so slots test at the same time.

Some decisions worth asking about:

- **Limits are read once, before the run.** A product with no limits can't be tested, because otherwise
  everything would pass.
- **A station fault isn't a unit failure.** Missing limits end in `Faulted` and never reach the MES.
- **Resending a result is safe.** Station, slot and start time are a unique key, and MariaDB ignores a repeat.
- **Device packets carry a CRC-16.** A plain sum misses swapped characters; there is a test for that.
- **The secret key is never logged.** The station compares SHA-256 hashes, and the traffic view hides the key.
- **Blocking drivers get their own thread,** so a slow instrument can't hold up the web pages or other slots.

## Real instruments

Run the app on Windows, because a container can't reach USB. On **Setup**, choose a driver and a port for
the slot:

- **PowerSupply → PPK2** and its COM port.
- **FixtureIo → PicoW** and its COM port, or `host:port` for the emulator (`python pico/emulator.py`, then
  `localhost:5555`). For a real board, install MicroPython and copy `pico/fixture.py` and `pico/main.py` to it.

The unit is still simulated, so a real instrument measures whatever is on the bench. Those readings are
logged but don't pass or fail the unit.

Three things only the real PPK2 showed, noted in its driver: commands sent back to back are dropped, the
default 4 kB serial buffer stalls its 400 kB/s sample stream, and so does purging the COM buffer.

![Bench page with simulated instruments and an emulated Pico W](docs/bench.png)

## Limits

- The Pico W firmware has only run in the emulator, never on a real board.
- The programmer, network analyzer and unit have no real drivers.
- The stand-in MES runs inside the station's process, though the station reaches it only over HTTP and HSMS.
- The SECS/GEM host accepts events and alarms. It sends no remote commands (S2F41) or report definitions
  (S2F33/35/37).
- There is no authentication, so Docker Compose only opens the port to this computer.
