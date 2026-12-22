"""Tests for the firmware's protocol code and the emulated board.  Run: python -m unittest -v"""
import unittest

from emulator import EmulatedPico
from fixture import Fixture


class FixtureProtocolTests(unittest.TestCase):
    def setUp(self):
        self.board = EmulatedPico(noise_millivolts=0)
        self.fixture = Fixture(self.board)

    def test_identifies_itself(self):
        self.assertEqual("OK GenericTester fixture,Pico W,fw 1.0,emulated", self.fixture.handle("ID?\r\n"))

    def test_switch_is_set_on_the_hardware_and_read_back(self):
        self.assertEqual("OK 0", self.fixture.handle("SW? 3"))
        self.assertEqual("OK", self.fixture.handle("SW 3 1"))
        self.assertTrue(self.board.switches[3])
        self.assertEqual("OK 1", self.fixture.handle("sw? 3"))
        self.assertEqual("OK", self.fixture.handle("SW 3 0"))
        self.assertFalse(self.board.switches[3])

    def test_all_switches_start_off(self):
        self.board.switches = [True] * 8
        Fixture(self.board)
        self.assertEqual([False] * 8, self.board.switches)

    def test_blank_line_gets_no_reply(self):
        self.assertIsNone(self.fixture.handle("\r\n"))

    def test_bad_commands_get_one_error_line_and_change_nothing(self):
        for line in ["HELLO", "SW 8 1", "SW 1 2", "SW 1", "SW -1 1", "SW? x", "ADC? 3", "ADC?", "ID? now", "EMU RAIL 1 99999"]:
            with self.subTest(line=line):
                self.assertTrue(self.fixture.handle(line).startswith("ERR "))
        self.assertEqual([False] * 8, self.board.switches)

    def test_input_0_reads_the_rail_whose_switch_is_on(self):
        self.assertEqual("OK 0", self.fixture.handle("ADC? 0"))
        self.fixture.handle("SW 1 1")
        self.assertAlmostEqual(1800, int(self.fixture.handle("ADC? 0")[3:]), delta=2)
        self.fixture.handle("SW 1 0")
        self.fixture.handle("SW 2 1")
        self.assertAlmostEqual(3300, int(self.fixture.handle("ADC? 0")[3:]), delta=2)
        self.assertEqual("OK 0", self.fixture.handle("ADC? 1"))

    def test_readings_are_whole_adc_steps(self):
        # 12 bits over 3.3 V behind a 2:1 divider = 1.611 mV of rail per step
        self.fixture.handle("SW 1 1")
        millivolts = int(self.fixture.handle("ADC? 0")[3:])
        self.assertIn(millivolts, {counts * 6600 // 4096 for counts in range(4096)})

    def test_station_can_set_what_a_rail_measures(self):
        self.assertEqual("OK", self.fixture.handle("EMU RAIL 1 1520"))
        self.fixture.handle("SW 1 1")
        self.assertAlmostEqual(1520, int(self.fixture.handle("ADC? 0")[3:]), delta=2)


if __name__ == "__main__":
    unittest.main()
