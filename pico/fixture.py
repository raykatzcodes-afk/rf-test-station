"""Fixture controller protocol: the part of the firmware that is the same on a real Pico W and in the emulator.

The station sends one command per line; every command gets exactly one reply line.

    ID?            -> OK GenericTester fixture,Pico W,fw 1.0,<hardware name>
    SW <n> <0|1>   -> OK                 switch line n off or on (n = 0..7)
    SW? <n>        -> OK <0|1>           the state last commanded
    ADC? <ch>      -> OK <millivolts>    voltage at analog input ch (ch = 0..2)
    anything else  -> ERR <reason>

Runs on MicroPython and on desktop Python, so it uses nothing outside the core language.
"""

VERSION = "1.0"
SWITCH_COUNT = 8
ADC_CHANNELS = 3


class Fixture:
    def __init__(self, hardware):
        # hardware provides: name, set_switch(n, on), read_millivolts(channel), extra(parts)
        self.hardware = hardware
        self.switches = [False] * SWITCH_COUNT
        for n in range(SWITCH_COUNT):
            hardware.set_switch(n, False)  # a fixture starts with everything disconnected

    def handle(self, line):
        """Returns the reply for one received line, or None for a blank line."""
        parts = line.strip().split()
        if not parts:
            return None
        command = parts[0].upper()
        try:
            if command == "ID?" and len(parts) == 1:
                return "OK GenericTester fixture,Pico W,fw " + VERSION + "," + self.hardware.name
            if command == "SW" and len(parts) == 3:
                n = self._index(parts[1], SWITCH_COUNT)
                if parts[2] not in ("0", "1"):
                    return "ERR state must be 0 or 1"
                self.switches[n] = parts[2] == "1"
                self.hardware.set_switch(n, self.switches[n])
                return "OK"
            if command == "SW?" and len(parts) == 2:
                return "OK " + ("1" if self.switches[self._index(parts[1], SWITCH_COUNT)] else "0")
            if command == "ADC?" and len(parts) == 2:
                return "OK " + str(int(self.hardware.read_millivolts(self._index(parts[1], ADC_CHANNELS))))
            reply = self.hardware.extra(parts)
            return reply if reply is not None else "ERR unknown command"
        except ValueError as error:
            return "ERR " + str(error)

    @staticmethod
    def _index(text, count):
        if not text.isdigit() or int(text) >= count:
            raise ValueError("index must be 0 to " + str(count - 1))
        return int(text)
