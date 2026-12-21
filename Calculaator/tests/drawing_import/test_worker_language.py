"""2.7.28 (Jüri L: "las jääb inglise keelde"): the language of the texts of tools/drawing_import/worker.py.

The worker is Estonian by default (a request without the key 'language' - byte for byte the texts of 2.7.27) and English when the request says
"language": "en" (the cleaner passes it in the English interface). Without ezdxf: the DXF path runs on a tiny stand-in of the library, so this test needs only
what the worker itself imports at the top (numpy, Pillow) and scipy for the raster paths; with any of them missing the test exits with 77 (skipped).
Run: python -I tests/drawing_import/test_worker_language.py   (CALCULAATOR_WORKER_PY = another worker.py to test, the Ui.Smoke section uses the one next to the program)
"""
import ast, json, os, re, subprocess, sys, tempfile, types, unittest
from pathlib import Path

WORKER = Path(os.environ.get('CALCULAATOR_WORKER_PY') or Path(__file__).resolve().parents[2] / 'tools' / 'drawing_import' / 'worker.py')
sys.path.insert(0, str(WORKER.parent))
try:
    from PIL import Image, ImageDraw
    import scipy  # noqa: F401  (the raster paths)
    import worker
except ImportError as exc:      # no import engine on this machine: nothing to test
    print('SKIP: ' + str(exc))
    sys.exit(77)

ESTONIAN_LETTERS = re.compile('[õäöüÕÄÖÜšž]')
ESTONIAN_WORDS = re.compile(r'\b(ei|ja|või|kontuur\w*|joonis\w*|kiht\w*|vali|kontrolli|sisesta|kinnita|mõõt\w*|leitud|puuduvad|detail\w*)\b', re.I)


def literal_text(node):
    """The constant text of a string node (a JoinedStr: its constant parts only)."""
    if isinstance(node, ast.Constant) and isinstance(node.value, str):
        return node.value
    if isinstance(node, ast.JoinedStr):
        return ''.join(v.value for v in node.values if isinstance(v, ast.Constant))
    if isinstance(node, ast.BinOp) and isinstance(node.op, ast.Add):             # 'a' + (f'b' if x else '') + 'c': every literal part counts
        left, right = literal_text(node.left), literal_text(node.right)
        return None if left is None or right is None else left + right
    if isinstance(node, ast.IfExp):
        body, other = literal_text(node.body), literal_text(node.orelse)
        return None if body is None or other is None else body + other
    return None


def is_T(node):
    return isinstance(node, ast.Call) and isinstance(node.func, ast.Name) and node.func.id == 'T'


class FakeEntity:
    def __init__(self, a, b): self.points = (a, b); self.dxf = types.SimpleNamespace(get=lambda key, default=None: default)
    def dxftype(self): return 'LINE'


def install_fake_ezdxf(units, lines):
    """A stand-in of ezdxf for the DXF path of the worker: a model space of LINE entities, nothing else (no preview renderer: the worker then warns)."""
    point = lambda xy: types.SimpleNamespace(x=xy[0], y=xy[1], z=0.0)
    ezdxf = types.ModuleType('ezdxf'); path = types.ModuleType('ezdxf.path'); unitsmod = types.ModuleType('ezdxf.units')
    doc = types.SimpleNamespace(header={'$INSUNITS': units}, layers=[], modelspace=lambda: [FakeEntity(a, b) for a, b in lines])
    ezdxf.readfile = lambda p: doc
    path.make_path = lambda entity: types.SimpleNamespace(flattening=lambda distance, segments: [point(entity.points[0]), point(entity.points[1])])
    unitsmod.conversion_factor = lambda a, b: 1.0
    ezdxf.path = path; ezdxf.units = unitsmod
    for name, module in (('ezdxf', ezdxf), ('ezdxf.path', path), ('ezdxf.units', unitsmod)):
        sys.modules[name] = module
    for name in ('ezdxf.addons', 'ezdxf.addons.drawing'):
        sys.modules.pop(name, None)


class WorkerLanguageTests(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory(); self.root = Path(self.tmp.name)
        self._modules = {k: sys.modules.get(k) for k in ('ezdxf', 'ezdxf.path', 'ezdxf.units')}

    def tearDown(self):
        for key, module in self._modules.items():
            if module is None: sys.modules.pop(key, None)
            else: sys.modules[key] = module
        worker.LANG = 'et'
        self.tmp.cleanup()

    def run_worker(self, path, language=None, **opts):
        req = {'input': str(path), 'tolerance': .02, 'join_tolerance': .05}
        if language: req['language'] = language
        req.update(opts)
        return worker.process(req, self.root / 'out')

    def error(self, path, language=None, **opts):
        with self.assertRaises(ValueError) as caught:
            self.run_worker(path, language, **opts)
        return str(caught.exception)

    def png(self, name, black=True):
        image = Image.new('RGB', (240, 160), 'white')
        if black: ImageDraw.Draw(image).rectangle((20, 20, 219, 139), fill='black')
        path = self.root / name; image.save(path); return path

    def dxf(self, name, lines):
        path = self.root / name; path.write_text('0\nEOF\n'); return path

    # ── static: every text of the worker has an English twin, the Estonian one is a literal and the English one has no Estonian ──
    def test_every_message_is_bilingual(self):
        tree = ast.parse(WORKER.read_text(encoding='utf-8'))
        twins = [n for n in ast.walk(tree) if is_T(n)]
        self.assertGreaterEqual(len(twins), 35, 'the worker has about 40 texts')
        for call in twins:
            self.assertEqual(len(call.args), 2, f'line {call.lineno}: T(estonian, english)')
            et, en = literal_text(call.args[0]), literal_text(call.args[1])
            self.assertTrue(et and en, f'line {call.lineno}: both texts are literals')
            self.assertIsNone(ESTONIAN_LETTERS.search(en), f'line {call.lineno}: Estonian letters in the English text: {en}')
            self.assertIsNone(ESTONIAN_WORDS.search(en), f'line {call.lineno}: an Estonian word in the English text: {en}')
        # nothing that reaches the operator is written without T: every ValueError and every warning goes through it
        for node in ast.walk(tree):
            if isinstance(node, ast.Raise) and isinstance(node.exc, ast.Call) and getattr(node.exc.func, 'id', '') == 'ValueError':
                self.assertTrue(is_T(node.exc.args[0]), f'line {node.lineno}: a ValueError text without T')
            if isinstance(node, ast.Call) and isinstance(node.func, ast.Attribute) and node.func.attr == 'append' \
                    and ast.unparse(node.func.value) == "stats['warnings']":
                self.assertTrue(is_T(node.args[0]), f'line {node.lineno}: a warning without T')

    # ── errors ──
    def test_errors_are_estonian_by_default_and_english_on_request(self):
        missing = self.root / 'missing.png'
        self.assertEqual(self.error(missing), 'Sisendfaili ei leitud.')
        self.assertEqual(self.error(missing, 'et'), 'Sisendfaili ei leitud.')
        self.assertEqual(self.error(missing, 'en'), 'Input file not found.')
        image = self.png('p.png')
        self.assertEqual(self.error(image, tolerance=0), 'Tolerants peab olema 0,0001–10.')
        self.assertEqual(self.error(image, 'en', tolerance=0), 'The tolerance must be 0.0001–10.')
        odd = self.root / 'x.xyz'; odd.write_text('x')
        self.assertTrue(self.error(odd).startswith('Toetatud: DXF'))
        self.assertEqual(self.error(odd, 'en'), 'Supported: DXF, PDF, SVG, PNG, JPG, BMP, TIFF, WebP.')
        self.assertEqual(self.error(image, crop=[50, 0, 10, 100]), 'Kärpeala: vasak/ülal/parem/all protsentides 0–100.')
        self.assertEqual(self.error(image, 'en', crop=[50, 0, 10, 100]), 'Crop area: left/top/right/bottom in percent 0–100.')
        blank = self.png('blank.png', black=False)
        self.assertEqual(self.error(blank), 'Sobivaid suletud kontuure ei leitud. Kontrolli kihte, kärpeala ja režiimi.')
        self.assertEqual(self.error(blank, 'en'), 'No suitable closed contours were found. Check the layers, the crop area and the mode.')
        self.assertTrue(self.error(blank, raster_mode='line').startswith('Suletud joonise sisepinda ei leitud.'))
        self.assertTrue(self.error(blank, 'en', raster_mode='line').startswith('No inner area of a closed drawing was found.'))

    def test_warnings_follow_the_language_of_each_request(self):
        image = self.png('p.png')
        estonian = self.run_worker(image)['stats']['warnings']
        english = self.run_worker(image, 'en')['stats']['warnings']
        again = self.run_worker(image)['stats']['warnings']          # the language is per request, not sticky
        self.assertEqual(estonian[0], 'Pildikontuur on läviväärtusega tuvastatud lähendus. Määra tegelik laius ja kontrolli auke.')
        self.assertEqual(english[0], 'The image contour is an approximation detected with a threshold. Set the real width and check the holes.')
        self.assertEqual(again, estonian)

    # ── the DXF path (what a DWG becomes): on the stand-in of ezdxf ──
    def test_dxf_texts(self):
        square = [((0, 0), (40, 0)), ((40, 0), (40, 20)), ((40, 20), (0, 20)), ((0, 20), (0, 0))]
        install_fake_ezdxf(0, square)
        path = self.dxf('d.dxf', square)
        estonian = self.run_worker(path)['stats']['warnings']
        english = self.run_worker(path, 'en')['stats']['warnings']
        self.assertEqual(estonian, ['DXF on ühikuta: mõõtkava tuleb kinnitada teadaoleva mõõdu järgi.',
                                    'DXF originaali pildieelvaadet ei saanud luua; kontuurid on allpool kontrollitavad.'])
        self.assertEqual(english, ['The DXF has no unit: confirm the scale against a known dimension.',
                                   'The image preview of the original DXF could not be created; the contours can be checked below.'])
        open_lines = [((0, 0), (40, 0)), ((40, 0), (40, 20))]
        install_fake_ezdxf(4, open_lines)
        refused_et, refused_en = self.error(path), self.error(path, 'en')
        self.assertEqual(refused_et, 'DXF-is ei leitud suletud lõikekontuure. Välja jäetud kihid: puuduvad. Vali vajadusel lõikekiht käsitsi või suurenda otspunktide ühendust (mm).')
        self.assertEqual(refused_en, 'No closed cutting contours were found in the DXF. Excluded layers: none. If needed choose the cutting layer by hand or increase the endpoint join (mm).')

    # ── the command line: what the cleaner starts ──
    def test_command_line_error_in_both_languages(self):
        request, response = self.root / 'request.json', self.root / 'response.json'
        for body, expected in (({'input': str(self.root / 'missing.png')}, 'Sisendfaili ei leitud.'),
                               ({'input': str(self.root / 'missing.png'), 'language': 'en'}, 'Input file not found.')):
            request.write_text(json.dumps(body), encoding='utf-8')
            result = subprocess.run([sys.executable, '-I', str(WORKER), str(request), str(response)], capture_output=True)
            self.assertNotEqual(result.returncode, 0)
            self.assertEqual(json.loads(response.read_text(encoding='utf-8'))['error'], expected)


if __name__ == '__main__':
    unittest.main()
