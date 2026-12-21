"""Synthetic native-pixel contour contract regressions."""
import hashlib, importlib.util, sys, tempfile, unittest
from dataclasses import replace
from pathlib import Path
from PIL import Image, ImageDraw
sys.path.insert(0, str(Path(__file__).resolve().parents[2]/'tools'/'drawing_import'))
from document_contracts import ResourcePolicy, Deadline, DocumentError


class ContourTests(unittest.TestCase):
    def setUp(self):
        self.assertIsNotNone(importlib.util.find_spec('document_contours'), 'seeded contour API is missing')
        import document_contours
        self.m = document_contours

    def trace(self, image, seed, policy=None, deadline=None, **options):
        return self.m.extract_seeded_contours(image, seed, options,
            policy or ResourcePolicy(), deadline or Deadline.after(30))

    def box(self, width=120, height=90, gray=0):
        image = Image.new('L', (width,height), 255)
        ImageDraw.Draw(image).rectangle((10,10,width-11,height-11), outline=gray)
        return image

    def test_frame_and_two_regions_offer_views_and_seed_selects_not_largest(self):
        image=Image.new('L',(300,200),255); d=ImageDraw.Draw(image)
        d.rectangle((2,2,297,197),outline=0)
        d.rectangle((20,30,80,90),outline=0)
        d.rectangle((120,30,260,160),outline=0)
        views=self.m.propose_detail_regions(image,[2,0,0,2,10,20],ResourcePolicy(),Deadline.after(30))
        self.assertEqual(len(views),2)
        self.assertTrue(all(v['work_area']['x1']-v['work_area']['x0']<500 for v in views))
        small=self.trace(image,(40,50))['contour_proposals'][0]['rings'][0]['points']
        large=self.trace(image,(150,50))['contour_proposals'][0]['rings'][0]['points']
        self.assertEqual((min(p['x'] for p in small),max(p['x'] for p in small)),(21,80))
        self.assertEqual((min(p['x'] for p in large),max(p['x'] for p in large)),(121,260))
        with self.assertRaisesRegex(DocumentError,'WORK_AREA_AMBIGUOUS'):
            self.trace(image,(10,10),whole_page=True)

    def test_auto_keeps_gray_border_higher_threshold_and_distinct_ring_sets(self):
        image=self.box(gray=180)
        ImageDraw.Draw(image).rectangle((40,30,50,40),outline=210)
        result=self.trace(image,(20,20))
        proposals=result['contour_proposals']
        self.assertEqual([p['threshold_used'] for p in proposals],[192,224])
        self.assertEqual([len(p['rings']) for p in proposals],[1,2])
        self.assertTrue(all(r['closed'] and r['role']=='unresolved' and r['points'][0]==r['points'][-1]
                            for p in proposals for r in p['rings']))
        self.assertTrue(any('160' in issue and 'SEED_REGION_OPEN' in issue for issue in result['issues']))

    def test_b8_and_actual_hole_all_remain_reviewable(self):
        image=self.box(240,160); d=ImageDraw.Draw(image)
        # Synthetic B and 8 made from connected strokes, independent of font installs.
        d.line((40,40,40,90),fill=0,width=2)
        d.rectangle((40,40,60,65),outline=0,width=2)
        d.rectangle((40,65,60,90),outline=0,width=2)
        d.ellipse((80,40,100,65),outline=0,width=2)
        d.ellipse((80,65,100,90),outline=0,width=2)
        d.ellipse((160,60,166,66),outline=0)
        rings=self.trace(image,(20,20))['contour_proposals'][0]['rings']
        self.assertEqual(len(rings),4)
        self.assertTrue(all(r['role']=='unresolved' for r in rings))
        self.assertTrue(all('HOLE_ROLE_SUGGESTED' in r['reasons'] for r in rings[1:]))

    def test_one_pixel_gap_is_not_closed(self):
        image=self.box(); image.putpixel((50,10),255)
        with self.assertRaisesRegex(DocumentError,'SEED_REGION_OPEN'):
            self.trace(image,(20,20))

    def test_native_large_image_retains_two_pixel_hole(self):
        image=self.box(3454,2480); ImageDraw.Draw(image).rectangle((1700,1200,1701,1201),fill=0)
        rings=self.trace(image,(100,100))['contour_proposals'][0]['rings']
        self.assertEqual(len(rings),2)
        hole=rings[1]['points']
        self.assertEqual((min(p['x'] for p in hole),max(p['x'] for p in hole)),(1700,1702))

    def test_seed_on_ink_or_missing_seed_needs_correction(self):
        for seed,code in [((10,10),'SEED_ON_STROKE'),(None,'SEED_REQUIRED')]:
            with self.subTest(seed=seed),self.assertRaisesRegex(DocumentError,code):
                self.trace(self.box(),seed)

    def test_manual_threshold_limits_and_native_simplification_cap(self):
        for threshold in (0,255):
            with self.assertRaisesRegex(DocumentError,'INVALID_THRESHOLD'):
                self.trace(self.box(),(20,20),threshold_mode='manual',threshold=threshold)
        with self.assertRaisesRegex(DocumentError,'SIMPLIFICATION_LIMIT'):
            self.trace(self.box(),(20,20),simplification_source_units=.51)
        with self.assertRaisesRegex(DocumentError,'SIMPLIFICATION_LIMIT'):
            self.trace(self.box(),(20,20),tile_to_source=[.1,0,0,.1,0,0],
                       native_to_source=[.1,0,0,.1,0,0],simplification_source_units=.1)
        result=self.trace(self.box(),(20,20),tile_to_source=[.1,0,0,.1,0,0],
                          native_to_source=[.1,0,0,.1,0,0],simplification_source_units=.025)
        self.assertAlmostEqual(result['contour_proposals'][0]['rings'][0]['points'][0]['x'],1.1)

    def test_limits_cancel_deadline_never_return_partial_geometry(self):
        for policy,code in [(replace(ResourcePolicy(),vector_segments=10),'VECTOR_SEGMENT_LIMIT'),
                            (replace(ResourcePolicy(),contours=0),'CONTOUR_LIMIT')]:
            with self.assertRaisesRegex(DocumentError,code):
                self.trace(self.box(),(20,20),policy=policy)
        for deadline,code in [(Deadline.after(30,lambda:True),'CANCELLED'),(Deadline.after(-1),'DEADLINE_EXCEEDED')]:
            with self.assertRaisesRegex(DocumentError,code):
                self.trace(self.box(),(20,20),deadline=deadline)

    def test_distinct_thresholds_share_total_contour_and_edge_budget(self):
        image=self.box(gray=180); ImageDraw.Draw(image).rectangle((40,30,50,40),outline=210)
        for policy,code in [(replace(ResourcePolicy(),contours=2),'CONTOUR_LIMIT'),
                            (replace(ResourcePolicy(),vector_segments=450),'VECTOR_SEGMENT_LIMIT')]:
            with self.subTest(code=code),self.assertRaisesRegex(DocumentError,code):
                self.trace(image,(20,20),policy=policy)

    def test_cancellation_mid_boundary_does_not_return_first_threshold(self):
        checks=0
        def cancelled():
            nonlocal checks
            checks+=1
            return checks>40
        with self.assertRaisesRegex(DocumentError,'CANCELLED'):
            self.trace(self.box(),(20,20),deadline=Deadline.after(30,cancelled))

    def test_inspect_and_analyze_wire_integration_uses_source_seed_and_native_roi(self):
        from document_source import inspect_document
        from document_analysis import analyze_document
        with tempfile.TemporaryDirectory() as folder:
            root=Path(folder); path=root/'source.png'; image=self.box(); image.save(path)
            req=dict(version=2,operation='document.inspect',request_id='r',source_id='s',input_path=str(path),page_number=1)
            page=inspect_document(req,root)
            self.assertEqual(len(page['view_proposals']),1)
            req.update(operation='document.analyze',part_id='p',revision=4,source_sha256=hashlib.sha256(path.read_bytes()).hexdigest(),
                work_area=dict(x0=5,y0=5,x1=115,y1=85),seed_point=dict(x=20,y=20),
                mode='trace',threshold_mode='auto',threshold=None,simplification_source_units=.25)
            result=analyze_document(req,root)
            self.assertEqual(result['part_id'],'p')
            self.assertEqual(result['tile']['native_width'],110)
            self.assertEqual(min(p['x'] for p in result['contour_proposals'][0]['rings'][0]['points']),11)
            self.assertNotIn('CONTOUR_ANALYSIS_NOT_IMPLEMENTED',result['issues'])
            for mode in ('manual','trace'):
                for threshold in (0,255):
                    with self.subTest(mode=mode,threshold=threshold),self.assertRaisesRegex(DocumentError,'INVALID_THRESHOLD'):
                        analyze_document(dict(req,mode=mode,threshold_mode='manual',threshold=threshold),root)


if __name__=='__main__': unittest.main()
