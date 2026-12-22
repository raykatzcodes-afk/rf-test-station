"""Fixture controller firmware for a real Raspberry Pi Pico W (MicroPython).

Copy fixture.py and this file to the board. It then answers the station on its USB serial port.

Wiring:
    Switch lines 0..7  -> GP2..GP9   (3.3 V logic; drive relays or analog switches through a driver)
    Analog inputs 0..2 -> GP26..GP28 (ADC0..ADC2)

The Pico's ADC reads 0 to 3.3 V. Each input is expected to sit behind a 2:1 divider (two equal
resistors), so the fixture can measure rails up to 6.6 V; DIVIDER turns the pin voltage back into
the rail voltage. Set it to 1 if an input is wired straight to the pin.
"""
import sys

from machine import ADC, Pin

from fixture import ADC_CHANNELS, SWITCH_COUNT, Fixture

DIVIDER = 2
SAMPLES = 16


class PicoHardware:
    name = "rp2040"

    def __init__(self):
        self.pins = [Pin(2 + n, Pin.OUT, value=0) for n in range(SWITCH_COUNT)]
        self.adcs = [ADC(26 + channel) for channel in range(ADC_CHANNELS)]

    def set_switch(self, n, on):
        self.pins[n].value(1 if on else 0)

    def read_millivolts(self, channel):
        # read_u16 scales the 12-bit reading to 0..65535; averaging takes out most of the ADC's noise
        total = 0
        for _ in range(SAMPLES):
            total += self.adcs[channel].read_u16()
        return (total // SAMPLES) * 3300 * DIVIDER // 65535

    def extra(self, parts):
        return None


fixture = Fixture(PicoHardware())
while True:
    reply = fixture.handle(sys.stdin.readline())
    if reply is not None:
        print(reply)
