"""R-156 4b's place in the build (12-02, p17 21:05): on a fresh scene build_native_scene ran watch_sight at the terrain step, before it had
written native_settlements_<scene>.tsv, and the build died (FileNotFoundError at watch_sight.py:48). The step now runs after the window
tables; called before the settlements table exists it stops with a clear message, and a plan-only run skips it.
    python -I tools/world/tests/test_watch_sight_order.py"""
import ast
import os
import sys
import tempfile
import types
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
WORLD = os.path.join(HERE, '..')
sys.path.insert(0, WORLD)
import build_native_scene as bns  # noqa: E402


def args(**kw):
    a = dict(watch_sight=True, wilderness=True, scene_name='fresh')
    a.update(kw)
    return types.SimpleNamespace(**a)


class StepTest(unittest.TestCase):
    def setUp(self):
        self.td = tempfile.TemporaryDirectory()
        self.M = self.td.name
        self.ran = []
        import watch_sight
        self._run = watch_sight.run
        watch_sight.run = lambda M, scene, ground=None: self.ran.append(scene)

    def tearDown(self):
        import watch_sight
        watch_sight.run = self._run
        self.td.cleanup()

    def test_a_fresh_scene_without_its_settlements_table_stops_the_build(self):
        with self.assertRaises(SystemExit) as e:
            bns.watch_sight_step(args(), self.M, None, 12.5, 11396.0, 16280.0)
        self.assertIn('not written yet', str(e.exception))
        self.assertEqual(self.ran, [])

    def test_a_plan_only_run_skips_it_then(self):
        self.assertFalse(bns.watch_sight_step(args(), self.M, None, 12.5, 11396.0, 16280.0, plan_only=True))
        self.assertEqual(self.ran, [])

    def test_with_the_table_written_it_runs(self):
        open(os.path.join(self.M, 'native_settlements_fresh.tsv'), 'w').close()
        self.assertTrue(bns.watch_sight_step(args(), self.M, None, 12.5, 11396.0, 16280.0))
        self.assertEqual(self.ran, ['fresh'])

    def test_off_or_not_a_window_does_nothing(self):
        self.assertFalse(bns.watch_sight_step(args(watch_sight=False), self.M, None, 12.5, 11396.0, 16280.0))
        self.assertFalse(bns.watch_sight_step(args(), self.M, None, 12.5, 0.0, 0.0))
        self.assertEqual(self.ran, [])


class OrderTest(unittest.TestCase):
    """main(): the build's own call comes after the last write of the settlements table and after window_tables.finish."""

    def test_the_build_calls_it_after_the_settlements_table_and_the_window_tables(self):
        src = open(os.path.join(WORLD, 'build_native_scene.py'), encoding='utf-8').read()
        main = next(n for n in ast.parse(src).body if isinstance(n, ast.FunctionDef) and n.name == 'main')
        calls = {}
        for n in ast.walk(main):
            if isinstance(n, ast.Call):
                f = n.func
                name = f.attr if isinstance(f, ast.Attribute) else getattr(f, 'id', '')
                plan = any(k.arg == 'plan_only' for k in n.keywords)
                calls.setdefault((name, plan), []).append(n.lineno)
        full = calls.get(('watch_sight_step', False), [])
        self.assertEqual(len(full), 1, f'one build call of watch_sight_step, found {full}')
        self.assertGreater(full[0], max(calls[('write_settlement_props', False)]))
        self.assertGreater(full[0], max(calls[('finish', False)]))
        self.assertNotIn(('run', False), [(k, p) for (k, p), v in calls.items() if k == 'run' and any(
            src.splitlines()[x - 1].strip().startswith('watch_sight.run') for x in v)], 'main() calls watch_sight.run itself')


if __name__ == '__main__':
    unittest.main()
