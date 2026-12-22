"""An emulated Pico W fixture controller: the same protocol code as the firmware, with pins held in
memory, served over TCP so the station can reach it in a container.

    python emulator.py [port]        (default 5555)

Analog input 0 sees a "rail" when that rail's switch line is on, as it would through the
fixture's switches: line 1 -> 1.8 V rail, line 2 -> 3.3 V rail. Readings go through the same
12-bit ADC and 2:1 divider as on the real board, with a little noise.

One command exists only here, so the station can wire a simulated device to the emulated inputs:

    EMU RAIL <switch> <millivolts>   -> OK     the voltage input 0 sees when that switch is on
"""
import random
import socketserver
import sys
import threading

from fixture import SWITCH_COUNT, Fixture

DIVIDER = 2
ADC_STEPS = 4096
FULL_SCALE_MILLIVOLTS = 3300


class EmulatedPico:
    name = "emulated"

    def __init__(self, noise_millivolts=2, seed=None):
        self.switches = [False] * SWITCH_COUNT
        self.rails = {1: 1800, 2: 3300}
        self.noise = noise_millivolts
        self.random = random.Random(seed)

    def set_switch(self, n, on):
        self.switches[n] = on

    def read_millivolts(self, channel):
        rail = 0
        if channel == 0:
            for switch in sorted(self.rails):
                if self.switches[switch]:
                    rail = self.rails[switch]
                    break
        # what the pin sees after the divider, then what a 12-bit converter makes of it
        at_pin = rail / DIVIDER + self.random.uniform(-self.noise, self.noise)
        counts = max(0, min(ADC_STEPS - 1, round(at_pin * ADC_STEPS / FULL_SCALE_MILLIVOLTS)))
        return counts * FULL_SCALE_MILLIVOLTS * DIVIDER // ADC_STEPS

    def extra(self, parts):
        if len(parts) == 4 and parts[0].upper() == "EMU" and parts[1].upper() == "RAIL":
            if not (parts[2].isdigit() and int(parts[2]) < SWITCH_COUNT and parts[3].isdigit() and int(parts[3]) <= 6600):
                return "ERR usage: EMU RAIL <switch 0-7> <millivolts 0-6600>"
            self.rails[int(parts[2])] = int(parts[3])
            return "OK"
        return None


def serve(port):
    fixture = Fixture(EmulatedPico())
    lock = threading.Lock()  # one board: commands from any connection are handled one at a time

    class Handler(socketserver.StreamRequestHandler):
        def handle(self):
            for raw in self.rfile:
                if len(raw) > 200:
                    reply = "ERR line too long"
                else:
                    with lock:
                        reply = fixture.handle(raw.decode("ascii", "replace"))
                if reply is not None:
                    self.wfile.write((reply + "\r\n").encode("ascii"))

    class Server(socketserver.ThreadingTCPServer):
        allow_reuse_address = True
        daemon_threads = True

    with Server(("0.0.0.0", port), Handler) as server:
        print("Emulated Pico W fixture controller listening on port", port, flush=True)
        server.serve_forever()


if __name__ == "__main__":
    serve(int(sys.argv[1]) if len(sys.argv) > 1 else 5555)
