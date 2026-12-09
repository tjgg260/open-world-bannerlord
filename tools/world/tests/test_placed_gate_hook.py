"""The world-build wrapper runs the placed-layer gate after the builder and before any later step, and a FAIL stops the install (the
Relay 12-03). Static: reads tools/handoff/world_build_inslot.ps1, runs nothing.
    python -I tools/world/tests/test_placed_gate_hook.py"""
import os
import re
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
WRAPPER = os.path.join(HERE, '..', '..', 'handoff', 'world_build_inslot.ps1')


class HookTest(unittest.TestCase):
    def setUp(self):
        self.src = open(WRAPPER, encoding='utf-8').read()

    def test_the_gate_follows_the_builder_and_feeds_ok(self):
        b = self.src.index('$ok = Run-Guarded "$sp\\build_$Scene.log" $args_')
        g = self.src.index("'placed_gate.py'")
        self.assertGreater(g, b, 'the gate runs after the builder')
        self.assertIn('build_$Scene.log', self.src[g:g + 120])

    def test_exit_1_stops_it_and_exit_2_only_warns(self):
        g = self.src.index("'placed_gate.py'")
        block = self.src[g:g + 1500]
        self.assertIn('if ($pgExit -eq 1) { $ok = $false', block)
        self.assertIn('elseif ($pgExit -ne 0)', block)
        self.assertNotIn('$ok = $false', block.split('elseif ($pgExit -ne 0)')[1].split('\n')[0])

    def test_it_runs_before_every_later_step(self):
        g = self.src.index("'placed_gate.py'")
        for later in ("'stream_settlements.py'", "'settlement_spots.py'", "'written_check.py'"):
            self.assertLess(g, self.src.index(later), f'the gate runs before {later}')

    def test_a_failed_build_puts_the_previous_world_back(self):
        self.assertIn('if ($backedUp -and -not $ok -and -not $BuildOnly)', self.src)

    def test_only_when_the_script_is_there(self):
        self.assertRegex(self.src, re.escape('if ($ok -and (Test-Path "$wd\\placed_gate.py"))'))


if __name__ == '__main__':
    unittest.main()
