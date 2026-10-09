"""Real OCCT STEP round-trip checks, independent of application UI."""
import json
import subprocess
import sys
import tempfile
import unittest
from pathlib import Path

from OCP.BRep import BRep_Builder
from OCP.BRepPrimAPI import BRepPrimAPI_MakeBox
from OCP.BRepPrimAPI import BRepPrimAPI_MakeCylinder
from OCP.BRepAlgoAPI import BRepAlgoAPI_Cut, BRepAlgoAPI_Common, BRepAlgoAPI_Fuse
from OCP.ShapeUpgrade import ShapeUpgrade_UnifySameDomain
from OCP.IFSelect import IFSelect_RetDone
from OCP.STEPCAFControl import STEPCAFControl_Writer
from OCP.TCollection import TCollection_ExtendedString
from OCP.TDataStd import TDataStd_Name
from OCP.TDF import TDF_LabelSequence
from OCP.TDocStd import TDocStd_Document
from OCP.TopLoc import TopLoc_Location
from OCP.TopoDS import TopoDS_Compound
from OCP.XCAFDoc import XCAFDoc_DocumentTool, XCAFDoc_ColorGen, XCAFDoc_ColorSurf
from OCP.Quantity import Quantity_Color, Quantity_TOC_RGB
from OCP.Interface import Interface_Static
from OCP.gp import gp_Trsf, gp_Vec, gp_Ax1, gp_Ax2, gp_Pnt, gp_Dir
import math

import step_splitter as worker


def location(x, y=0, z=0):
    transform = gp_Trsf()
    transform.SetTranslation(gp_Vec(x, y, z))
    return TopLoc_Location(transform)


def empty_compound():
    result = TopoDS_Compound()
    BRep_Builder().MakeCompound(result)
    return result


def make_fixture(path, write_unit='MM', rotate_second=False):
    doc = TDocStd_Document(TCollection_ExtendedString('BinXCAF'))
    XCAFDoc_DocumentTool.SetLengthUnit_s(doc, 0.001)
    tool = XCAFDoc_DocumentTool.ShapeTool_s(doc.Main())
    part = tool.AddShape(BRepPrimAPI_MakeBox(10, 20, 3).Shape(), False)
    other = tool.AddShape(BRepPrimAPI_MakeBox(4, 5, 6).Shape(), False)
    sub = tool.AddShape(empty_compound(), False)
    root = tool.AddShape(empty_compound(), False)
    for label, name in [(part, 'Пластина/02'), (other, 'Пластина:02'), (sub, 'Alamkoost'), (root, 'Peakoost')]:
        TDataStd_Name.Set_s(label, TCollection_ExtendedString(name, True))
    color_tool = XCAFDoc_DocumentTool.ColorTool_s(doc.Main())
    color_tool.SetColor(part, Quantity_Color(0.2, 0.4, 0.8, Quantity_TOC_RGB), XCAFDoc_ColorGen)
    first = tool.AddComponent(sub, part, location(0))
    TDataStd_Name.Set_s(first, TCollection_ExtendedString('Plaat vasakul'))
    tool.AddComponent(sub, part, location(25))
    tool.AddComponent(root, sub, location(100))
    second = location(0, 50)
    if rotate_second:
        rotation = gp_Trsf()
        rotation.SetRotation(gp_Ax1(gp_Pnt(0, 0, 0), gp_Dir(0, 0, 1)), math.pi / 2)
        second = second.Multiplied(TopLoc_Location(rotation))
    tool.AddComponent(root, sub, second)
    tool.AddComponent(root, other, location(80))
    tool.UpdateAssemblies()
    writer = STEPCAFControl_Writer()
    writer.SetNameMode(True)
    writer.SetColorMode(True)
    Interface_Static.SetCVal_s('write.step.unit', write_unit)
    assert writer.Transfer(doc)
    assert writer.Write(str(path)) == IFSelect_RetDone
    Interface_Static.SetCVal_s('write.step.unit', 'MM')


def write_shapes(path, shapes, wrapped=False):
    doc = TDocStd_Document(TCollection_ExtendedString('BinXCAF'))
    XCAFDoc_DocumentTool.SetLengthUnit_s(doc, 0.001)
    tool = XCAFDoc_DocumentTool.ShapeTool_s(doc.Main())
    for shape, name in shapes:
        label = tool.AddShape(shape, False)
        TDataStd_Name.Set_s(label, TCollection_ExtendedString(name, True))
        if wrapped:
            parent = tool.AddShape(empty_compound(), False)
            TDataStd_Name.Set_s(parent, TCollection_ExtendedString('Ekspordi ümbris', True))
            tool.AddComponent(parent, label, location(0))
    tool.UpdateAssemblies()
    writer = STEPCAFControl_Writer()
    writer.SetNameMode(True)
    Interface_Static.SetCVal_s('write.step.unit', 'MM')
    assert writer.Transfer(doc)
    assert writer.Write(str(path)) == IFSelect_RetDone


def bent_sheet():
    # Two 30 mm straight flanges and a real cylindrical 90 degree bend,
    # inside radius 3, outside radius 5, thickness 2, width 40 mm.
    axis = gp_Ax2(gp_Pnt(30, 0, 5), gp_Dir(0, 1, 0))
    outer = BRepPrimAPI_MakeCylinder(axis, 5, 40).Shape()
    inner = BRepPrimAPI_MakeCylinder(axis, 3, 40).Shape()
    quarter = BRepPrimAPI_MakeBox(gp_Pnt(30, 0, 0), 5, 40, 5).Shape()
    bend = BRepAlgoAPI_Common(BRepAlgoAPI_Cut(outer, inner).Shape(), quarter).Shape()
    left = BRepPrimAPI_MakeBox(30, 40, 2).Shape()
    right = BRepPrimAPI_MakeBox(gp_Pnt(33, 0, 5), 2, 40, 30).Shape()
    shape = BRepAlgoAPI_Fuse(BRepAlgoAPI_Fuse(left, bend).Shape(), right).Shape()
    unify = ShapeUpgrade_UnifySameDomain(shape, True, True, True)
    unify.Build()
    return unify.Shape()


class StepTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.base = Path(self.directory.name)
        self.source = self.base / 'коост.step'
        make_fixture(self.source)

    def tearDown(self):
        self.directory.cleanup()

    def test_nested_occurrences_names_transforms_and_geometry(self):
        output = self.base / 'output'
        result = worker.split_step(self.source, output, include_quantity=True, include_assemblies=True)
        self.assertEqual((result['parts'], result['assemblies'], result['occurrences']), (2, 2, 8))
        manifest = json.loads((output / 'step-manifest.json').read_text(encoding='utf-8'))
        by_name = {d['name']: d for d in manifest['definitions']}
        self.assertEqual(by_name['Пластина/02']['quantity'], 4)
        self.assertEqual(by_name['Alamkoost']['quantity'], 2)
        self.assertEqual(by_name['Peakoost']['quantity'], 1)
        self.assertEqual(by_name['Пластина:02']['quantity'], 1)
        plate = by_name['Пластина/02']
        self.assertTrue(plate['file'].endswith('_4TK.step'))
        self.assertEqual(len({Path(f).name.casefold() for f in result['files']}), 4)
        plate_occ = [o for o in manifest['occurrences'] if o['definition'] == plate['id']]
        positions = {(o['world_transform'][0][3], o['world_transform'][1][3]) for o in plate_occ}
        self.assertEqual(positions, {(100, 0), (125, 0), (0, 50), (25, 50)})
        for item in manifest['definitions']:
            doc, tool = worker.read_document(output / item['file'])
            roots = TDF_LabelSequence()
            tool.GetFreeShapes(roots)
            self.assertEqual(roots.Length(), 1)
            self.assertEqual(worker.label_name(roots.Value(1)), item['name'])
            if item['name'] == 'Пластина/02':
                restored_color = Quantity_Color()
                colors = XCAFDoc_DocumentTool.ColorTool_s(doc.Main())
                self.assertTrue(colors.GetColor(tool.GetShape_s(roots.Value(1)), XCAFDoc_ColorSurf, restored_color))
                self.assertAlmostEqual(restored_color.Red(), 0.2, places=6)
                self.assertAlmostEqual(restored_color.Blue(), 0.8, places=6)
            solids, faces, volume = worker.shape_signature(tool.GetShape_s(roots.Value(1)))
            expected = {'Пластина/02': (1, 600), 'Пластина:02': (1, 120), 'Alamkoost': (2, 1200), 'Peakoost': (5, 2520)}[item['name']]
            self.assertEqual(solids, expected[0])
            self.assertAlmostEqual(volume, expected[1], places=6)
        self.assertEqual(len((output / 'step-manifest.csv').read_text(encoding='utf-8-sig').splitlines()), 5)

    def test_collision_no_overwrite_and_quantity_optional(self):
        output = self.base / 'noqty'
        result = worker.split_step(self.source, output, prefix='EM_')
        files = [Path(name) for name in result['files']]
        self.assertTrue(all(name.name.startswith('EM_') for name in files))
        self.assertTrue(all('TK' not in name.name for name in files))
        self.assertTrue(any('_joonis2.step' in name.name for name in files))
        before = {p: p.read_bytes() for p in output.rglob('*') if p.is_file()}
        with self.assertRaises(FileExistsError):
            worker.split_step(self.source, output, prefix='EM_')
        self.assertEqual(before, {p: p.read_bytes() for p in output.rglob('*') if p.is_file()})

    def test_invalid_file_leaves_no_exports(self):
        invalid = self.base / 'invalid.step'
        invalid.write_text('not a STEP file')
        with self.assertRaises(ValueError):
            worker.split_step(invalid, self.base / 'invalid-out')
        self.assertFalse((self.base / 'invalid-out').exists())

    def test_cli_stdout_is_single_json(self):
        completed = subprocess.run([sys.executable, str(Path(worker.__file__)), '--input', str(self.source), '--output', str(self.base / 'cli-out')], text=True, encoding='utf-8', capture_output=True)
        self.assertEqual(completed.returncode, 0, completed.stderr)
        self.assertTrue(json.loads(completed.stdout)['ok'])
        self.assertTrue(completed.stderr)

    def test_source_unit_conversion(self):
        inch_source = self.base / 'inch.step'
        make_fixture(inch_source, write_unit='INCH')
        self.assertIn("CONVERSION_BASED_UNIT('INCH'", inch_source.read_text())
        result = worker.split_step(inch_source, self.base / 'inch-out')
        for path in result['files']:
            doc, tool = worker.read_document(Path(path))
            roots = TDF_LabelSequence()
            tool.GetFreeShapes(roots)
            name = worker.label_name(roots.Value(1))
            self.assertAlmostEqual(worker.shape_signature(tool.GetShape_s(roots.Value(1)))[2], (600 if '/' in name else 120) * 25.4 ** 3, places=5)

    def test_nested_rotations(self):
        rotated = self.base / 'rotated.step'
        make_fixture(rotated, rotate_second=True)
        result = worker.split_step(rotated, self.base / 'rotated-out', include_assemblies=True)
        data = json.loads(Path(result['manifest']).read_text(encoding='utf-8'))
        plate_id = next(d['id'] for d in data['definitions'] if d['name'] == 'Пластина/02')
        occurrences = [o for o in data['occurrences'] if o['definition'] == plate_id]
        positions = {(round(o['world_transform'][0][3], 6), round(o['world_transform'][1][3], 6)) for o in occurrences}
        self.assertEqual(positions, {(100, 0), (125, 0), (0, 50), (0, 75)})
        rotated_plates = [o for o in occurrences if round(o['world_transform'][0][3], 6) == 0]
        self.assertTrue(all(abs(o['world_transform'][0][1] + 1) < 1e-8 for o in rotated_plates))

    def test_windows_names(self):
        for value in ['CON', 'nul.txt', 'COM1', 'LPT9', 'a<>b', 'name. ']:
            name = worker.safe_name(value)
            self.assertFalse(name.endswith((' ', '.')))
            self.assertNotIn('<', name)
        self.assertEqual(worker.safe_name('CON'), '_CON')

    def test_inspect_nested_assembly_quantities_is_read_only(self):
        before = self.source.read_bytes()
        files_before = set(self.base.iterdir())
        result = worker.inspect_step(self.source)
        self.assertEqual(result['model_kind'], 'assembly')
        self.assertEqual(result['suggested_workflow'], 'split_assembly')
        self.assertEqual((result['part_definitions'], result['part_occurrences'], result['solid_occurrences']), (2, 5, 5))
        by_name = {item['name']: item for item in result['definitions']}
        self.assertEqual(by_name['Пластина/02']['quantity'], 4)
        self.assertEqual(by_name['Пластина/02']['original_name'], 'Пластина/02')
        self.assertEqual(by_name['Alamkoost']['quantity'], 2)
        self.assertEqual(self.source.read_bytes(), before)
        self.assertEqual(set(self.base.iterdir()), files_before)

    def test_inspect_flat_part_and_single_child_wrapper(self):
        for wrapped in (False, True):
            source = self.base / f'flat-{wrapped}.step'
            write_shapes(source, [(BRepPrimAPI_MakeBox(100, 40, 2).Shape(), 'Plaat õä')], wrapped)
            result = worker.inspect_step(source)
            self.assertEqual(result['model_kind'], 'single_part')
            self.assertEqual(result['suggested_workflow'], 'sheet_metal_review')
            part = next(item for item in result['definitions'] if item['kind'] == 'part')
            self.assertEqual(part['name'], 'Plaat õä')
            self.assertEqual(part['sheet_metal']['thickness_candidates_mm'], [2.0])
            self.assertTrue(part['sheet_metal']['requires_unfold_check'])
            self.assertEqual(result['part_occurrences'], 1)

    def test_inspect_bent_single_part_keeps_cylinders_as_hints(self):
        source = self.base / 'bent.step'
        write_shapes(source, [(bent_sheet(), 'Painutatud plaat')])
        result = worker.inspect_step(source)
        self.assertEqual(result['model_kind'], 'single_part')
        part = next(item for item in result['definitions'] if item['kind'] == 'part')
        self.assertEqual(part['solid_count'], 1)
        self.assertTrue(part['sheet_metal']['candidate'])
        self.assertIn(2.0, part['sheet_metal']['thickness_candidates_mm'])
        self.assertEqual(part['sheet_metal']['cylindrical_faces'], 2)
        self.assertNotIn('bend_count', part['sheet_metal'])
        self.assertTrue(part['sheet_metal']['requires_unfold_check'])

    def test_inspect_block_not_identified_from_planar_faces_alone(self):
        source = self.base / 'block.step'
        write_shapes(source, [(BRepPrimAPI_MakeBox(40, 40, 40).Shape(), 'Kuubik')])
        result = worker.inspect_step(source)
        self.assertEqual(result['model_kind'], 'single_part')
        self.assertEqual(result['suggested_workflow'], 'planar_face')
        self.assertFalse(result['definitions'][0]['sheet_metal']['candidate'])

    def test_inspect_multiple_independent_roots(self):
        source = self.base / 'separate.step'
        write_shapes(source, [(BRepPrimAPI_MakeBox(40, 40, 40).Shape(), 'Üks'),
                              (BRepPrimAPI_MakeBox(20, 20, 20).Shape(), 'Teine')])
        result = worker.inspect_step(source)
        self.assertEqual(result['model_kind'], 'multiple_parts')
        self.assertEqual(result['suggested_workflow'], 'select_body')
        self.assertEqual(result['part_occurrences'], 2)

    def test_inspect_cli_needs_no_output_and_json_stdout(self):
        completed = subprocess.run([sys.executable, str(Path(worker.__file__)), '--mode', 'inspect',
                                    '--input', str(self.source)], text=True, encoding='utf-8', capture_output=True)
        self.assertEqual(completed.returncode, 0, completed.stderr)
        self.assertEqual(json.loads(completed.stdout)['model_kind'], 'assembly')


if __name__ == '__main__':
    unittest.main()
