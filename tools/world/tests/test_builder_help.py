"""Every command-line help text of the builders must format: an unescaped percent sign crashes --help (and nothing else shows it:
--river-network-full's, 2026-11-22). Reads the sources, imports nothing. Run: python -I tools/world/tests/test_builder_help.py"""
import ast
import os
import unittest

HERE = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..')


class Anything(dict):
    def __missing__(self, key):
        return 'x'


class Help(unittest.TestCase):
    def test_help_texts_format(self):
        seen = 0
        for name in ('build_native_scene.py', 'water_field.py'):
            with open(os.path.join(HERE, name), encoding='utf-8') as fh:
                tree = ast.parse(fh.read())
            for call in ast.walk(tree):
                if not (isinstance(call, ast.Call) and getattr(call.func, 'attr', '') == 'add_argument'):
                    continue
                flag = getattr(call.args[0], 'value', '?') if call.args else '?'
                for kw in call.keywords:
                    if kw.arg == 'help' and isinstance(kw.value, ast.Constant) and isinstance(kw.value.value, str):
                        seen += 1
                        try:
                            kw.value.value % Anything()
                        except (TypeError, ValueError) as e:
                            self.fail(f'{name} {flag}: {e}')
        self.assertGreater(seen, 100)


if __name__ == '__main__':
    unittest.main()
